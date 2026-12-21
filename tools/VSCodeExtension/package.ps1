[CmdletBinding()]
param(
    [string]$VulkanNative = "",
    [string]$OutDir = "artifacts/vscode",
    [string]$NativeDir = "artifacts/native",
    [string]$VersionSuffix = "",
    [switch]$Sign,
    [switch]$AllowUntrustedRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Resolve-RepoPath([string]$Root, [string]$PathValue) {
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $Root $PathValue))
}

function Require-File([string]$Path, [string]$Description) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Missing required $Description`: $Path"
    }
}

function Require-Directory([string]$Path, [string]$Description) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw "Missing required $Description`: $Path"
    }
}

function Write-Utf8NoBom([string]$Path, [string]$Content) {
    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    [System.IO.File]::WriteAllText($Path, $Content, $utf8NoBom)
}

function Invoke-Checked([string]$FilePath, [string[]]$Arguments, [string]$WorkingDirectory, [string]$Label) {
    Push-Location $WorkingDirectory
    try {
        & $FilePath @Arguments | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "$Label failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

function Copy-FileOnce([string]$Source, [string]$Destination, [hashtable]$Copied) {
    $key = $Destination.ToLowerInvariant()
    if ($Copied.ContainsKey($key)) {
        if ($Copied[$key] -ine $Source) {
            throw "Conflicting source files for '$Destination': '$($Copied[$key])' vs '$Source'."
        }
        return
    }
    Require-File $Source "input file"
    $parent = Split-Path -Parent $Destination
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
    $Copied[$key] = $Source
}

function Copy-DirectoryRecursive([string]$SourceDir, [string]$DestDir) {
    Require-Directory $SourceDir "source directory"
    New-Item -ItemType Directory -Path $DestDir -Force | Out-Null
    $srcFull = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd('\', '/')
    foreach ($item in Get-ChildItem -LiteralPath $srcFull -Recurse -File) {
        $rel = $item.FullName.Substring($srcFull.Length).TrimStart('\', '/')
        $target = Join-Path $DestDir $rel
        $targetParent = Split-Path -Parent $target
        if ($targetParent -and -not (Test-Path -LiteralPath $targetParent)) {
            New-Item -ItemType Directory -Path $targetParent -Force | Out-Null
        }
        Copy-Item -LiteralPath $item.FullName -Destination $target -Force
    }
}

function Get-DotNetRoot() {
    if ($env:DOTNET_ROOT -and (Test-Path -LiteralPath $env:DOTNET_ROOT -PathType Container)) {
        return [System.IO.Path]::GetFullPath($env:DOTNET_ROOT)
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) {
        $dir = Split-Path -Parent $cmd.Source
        if (Test-Path -LiteralPath (Join-Path $dir "packs") -PathType Container) {
            return [System.IO.Path]::GetFullPath($dir)
        }
    }
    return $null
}

function Get-NuGetPackagesRoot() {
    if ($env:NUGET_PACKAGES) {
        return [System.IO.Path]::GetFullPath($env:NUGET_PACKAGES)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $env:USERPROFILE ".nuget\packages"))
}

function Get-CliRuntimeVersion([string]$RuntimeConfigPath) {
    Require-File $RuntimeConfigPath "published CLI runtimeconfig.json"
    $cfg = Get-Content -LiteralPath $RuntimeConfigPath -Raw | ConvertFrom-Json
    $ro = $cfg.runtimeOptions
    if ($ro.PSObject.Properties.Name -contains "includedFrameworks" -and $ro.includedFrameworks) {
        foreach ($fw in $ro.includedFrameworks) {
            if ($fw.name -eq "Microsoft.NETCore.App" -and $fw.version) {
                return [string]$fw.version
            }
        }
    }
    if ($ro.PSObject.Properties.Name -contains "framework" -and $ro.framework -and $ro.framework.version) {
        return [string]$ro.framework.version
    }
    throw "Could not determine Microsoft.NETCore.App version from $RuntimeConfigPath."
}

function Find-PackVersionDir([string[]]$CandidatePackageDirs, [string]$Version, [string]$MarkerRelativePath, [string]$Description) {
    foreach ($pkgDir in $CandidatePackageDirs) {
        if (-not $pkgDir -or -not (Test-Path -LiteralPath $pkgDir -PathType Container)) {
            continue
        }
        $exact = Join-Path $pkgDir $Version
        if (Test-Path -LiteralPath (Join-Path $exact $MarkerRelativePath)) {
            return $exact
        }
    }
    $searched = ($CandidatePackageDirs | Where-Object { $_ }) -join "; "
    throw "Missing $Description version $Version. Searched: $searched"
}

function Copy-RuntimePack([string]$SourcePackDir, [string]$DestPackDir) {
    Require-File (Join-Path $SourcePackDir "data\RuntimeList.xml") "RuntimeList.xml"
    New-Item -ItemType Directory -Path $DestPackDir -Force | Out-Null
    Copy-DirectoryRecursive (Join-Path $SourcePackDir "data") (Join-Path $DestPackDir "data")
    Copy-DirectoryRecursive (Join-Path $SourcePackDir "runtimes") (Join-Path $DestPackDir "runtimes")
    foreach ($metaFile in @("LICENSE.TXT", "Microsoft.NETCore.App.versions.txt", "THIRD-PARTY-NOTICES.TXT")) {
        $src = Join-Path $SourcePackDir $metaFile
        if (Test-Path -LiteralPath $src -PathType Leaf) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $DestPackDir $metaFile) -Force
        }
    }
}

function Copy-HostPack([string]$SourcePackDir, [string]$Rid, [string]$DestPackDir) {
    $srcNative = Join-Path $SourcePackDir "runtimes\$Rid\native"
    $destNative = Join-Path $DestPackDir "runtimes\$Rid\native"
    New-Item -ItemType Directory -Path $destNative -Force | Out-Null
    foreach ($exe in @("apphost.exe", "singlefilehost.exe")) {
        $src = Join-Path $srcNative $exe
        Require-File $src "host pack binary ($Rid/$exe)"
        Copy-Item -LiteralPath $src -Destination (Join-Path $destNative $exe) -Force
    }
}

function Copy-Crossgen2Pack([string]$SourcePackDir, [string]$DestPackDir) {
    $srcTools = Join-Path $SourcePackDir "tools"
    $destTools = Join-Path $DestPackDir "tools"
    New-Item -ItemType Directory -Path $destTools -Force | Out-Null
    $required = @(
        "crossgen2.exe",
        "jitinterface_x64.dll",
        "Microsoft.DiaSymReader.Native.amd64.dll",
        "clrjit_win_x64_x64.dll",
        "clrjit_win_x86_x64.dll"
    )
    foreach ($file in $required) {
        $src = Join-Path $srcTools $file
        Require-File $src "crossgen2 tool ($file)"
        Copy-Item -LiteralPath $src -Destination (Join-Path $destTools $file) -Force
    }
}

function Rewrite-AndCopyCatalog(
    [string]$SourceCatalogDir,
    [string]$GeneratorBinDir,
    [string]$DestRuntimeDir,
    [string[]]$Targets
) {
    New-Item -ItemType Directory -Path $DestRuntimeDir -Force | Out-Null
    $copied = @{}

    foreach ($target in $Targets) {
        foreach ($suffix in @("", ".scpcb")) {
            $fileName = "$target$suffix.json"
            $sourceJson = Join-Path $SourceCatalogDir $fileName
            Require-File $sourceJson "generated runtime catalog ($fileName)"

            $catalog = Get-Content -LiteralPath $sourceJson -Raw | ConvertFrom-Json
            foreach ($fn in $catalog.functions) {
                $rawAsm = [string]$fn.assembly
                $absAsm = Resolve-RepoPath $SourceCatalogDir $rawAsm
                $asmName = [System.IO.Path]::GetFileName($absAsm)
                Copy-FileOnce $absAsm (Join-Path $DestRuntimeDir $asmName) $copied
                $fn.assembly = $asmName
            }

            $newNatives = New-Object System.Collections.Generic.List[string]
            foreach ($rawNative in $catalog.nativeLibraries) {
                $absNative = Resolve-RepoPath $SourceCatalogDir ([string]$rawNative)
                $nativeName = [System.IO.Path]::GetFileName($absNative)
                if ($target -eq "Win32") {
                    $relNative = "x86/$nativeName"
                    $destNative = Join-Path (Join-Path $DestRuntimeDir "x86") $nativeName
                }
                else {
                    $relNative = $nativeName
                    $destNative = Join-Path $DestRuntimeDir $nativeName
                }
                Copy-FileOnce $absNative $destNative $copied
                $newNatives.Add($relNative)
            }
            $catalog.nativeLibraries = $newNatives.ToArray()

            $destJson = Join-Path $DestRuntimeDir $fileName
            $jsonText = ($catalog | ConvertTo-Json -Depth 16) + "`n"
            Write-Utf8NoBom $destJson $jsonText
        }
    }

    # Include transitive managed runtime assemblies emitted alongside the catalog generator.
    foreach ($dll in Get-ChildItem -LiteralPath $GeneratorBinDir -Filter "*.dll" -File) {
        if ($dll.Name -eq "GenerateWindowsRuntimeCatalog.dll") {
            continue
        }
        $destDll = Join-Path $DestRuntimeDir $dll.Name
        if (-not $copied.ContainsKey($destDll.ToLowerInvariant())) {
            Copy-FileOnce $dll.FullName $destDll $copied
        }
    }

    foreach ($suffix in @("", ".scpcb")) {
        $manifestName = if ($suffix -eq "") { "runtime.json" } else { "scpcb.json" }
        $map = [ordered]@{}
        foreach ($target in $Targets) {
            $map[$target] = "$target$suffix.json"
        }
        $manifest = [ordered]@{ runtimeTargets = $map }
        Write-Utf8NoBom (Join-Path $DestRuntimeDir $manifestName) (($manifest | ConvertTo-Json -Depth 4) + "`n")
    }
}

function Escape-Xml([string]$Value) {
    return [System.Security.SecurityElement]::Escape($Value)
}

function New-VsixManifest([psobject]$Pkg, [bool]$HasVulkan) {
    $id = Escape-Xml ([string]$Pkg.name)
    $version = Escape-Xml ([string]$Pkg.version)
    $publisher = Escape-Xml ([string]$Pkg.publisher)
    $displayName = Escape-Xml ([string]$Pkg.displayName)
    $engine = Escape-Xml ([string]$Pkg.engines.vscode)
    $tags = Escape-Xml (($Pkg.keywords | ForEach-Object { [string]$_ }) -join ",")
    $categories = Escape-Xml (($Pkg.categories | ForEach-Object { [string]$_ }) -join ",")
    $repoUrl = Escape-Xml ([string]$Pkg.repository.url)
    $rendererDesc = if ($HasVulkan) { "Direct3D 11 and Vulkan 1.3 runtimes" } else { "Direct3D 11 runtime" }
    $description = Escape-Xml "BlitzCS syntax highlighting, C# interop and Run, Build and Check commands for Visual Studio Code. Bundles the standalone Windows x64 compiler, .NET 10 Win32 and Win64 runtimes, host packs, crossgen2, and $rendererDesc."

    return @"
<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
  <Metadata>
    <Identity Language="en-US" Id="$id" Version="$version" Publisher="$publisher" TargetPlatform="win32-x64"/>
    <DisplayName>$displayName</DisplayName>
    <Description xml:space="preserve">$description</Description>
    <Tags>$tags</Tags>
    <Categories>$categories</Categories>
    <License>extension/LICENSE</License>
    <Properties>
      <Property Id="Microsoft.VisualStudio.Code.Engine" Value="$engine"/>
      <Property Id="Microsoft.VisualStudio.Code.ExtensionDependencies" Value=""/>
      <Property Id="Microsoft.VisualStudio.Code.ExtensionPack" Value=""/>
      <Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="workspace"/>
      <Property Id="Microsoft.VisualStudio.Code.LocalizedLanguages" Value=""/>
      <Property Id="Microsoft.VisualStudio.Services.Links.Source" Value="$repoUrl"/>
      <Property Id="Microsoft.VisualStudio.Services.Links.GitHub" Value="$repoUrl"/>
    </Properties>
  </Metadata>
  <Installation>
    <InstallationTarget Id="Microsoft.VisualStudio.Code"/>
  </Installation>
  <Dependencies/>
  <Assets>
    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true"/>
    <Asset Type="Microsoft.VisualStudio.Services.Content.Details" Path="extension/README.md" Addressable="true"/>
    <Asset Type="Microsoft.VisualStudio.Services.Content.License" Path="extension/LICENSE" Addressable="true"/>
  </Assets>
</PackageManifest>
"@
}

function Get-ContentTypeForExtension([string]$Extension) {
    switch ($Extension.ToLowerInvariant()) {
        "vsixmanifest" { return "text/xml" }
        "xml"          { return "text/xml" }
        "json"         { return "application/json" }
        "js"           { return "application/javascript" }
        "md"           { return "text/markdown" }
        "txt"          { return "text/plain" }
        "cmd"          { return "text/plain" }
        "rtf"          { return "application/rtf" }
        default        { return "application/octet-stream" }
    }
}

function New-ContentTypesXml([string]$StageDir) {
    $stageFull = [System.IO.Path]::GetFullPath($StageDir).TrimEnd('\', '/')
    $extensions = New-Object 'System.Collections.Generic.SortedSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $overrides = New-Object 'System.Collections.Generic.SortedSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    $null = $extensions.Add("vsixmanifest")
    $null = $extensions.Add("xml")

    foreach ($file in Get-ChildItem -LiteralPath $stageFull -Recurse -File) {
        $rel = $file.FullName.Substring($stageFull.Length).TrimStart('\', '/').Replace('\', '/')
        if ($rel -eq "[Content_Types].xml") {
            continue
        }
        $ext = [System.IO.Path]::GetExtension($file.Name).TrimStart('.')
        if ($ext) {
            $null = $extensions.Add($ext.ToLowerInvariant())
        }
        else {
            $null = $overrides.Add("/$rel")
        }
    }

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
    [void]$sb.AppendLine('<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">')
    foreach ($ext in $extensions) {
        $ct = Get-ContentTypeForExtension $ext
        [void]$sb.AppendLine("  <Default Extension=`"$(Escape-Xml $ext)`" ContentType=`"$ct`"/>")
    }
    foreach ($part in $overrides) {
        [void]$sb.AppendLine("  <Override PartName=`"$(Escape-Xml $part)`" ContentType=`"text/plain`"/>")
    }
    [void]$sb.Append('</Types>')
    return $sb.ToString()
}

function Assert-RelativeRequiresInStage([string]$ExtStageDir) {
    $entryPath = Join-Path $ExtStageDir "extension.js"
    Require-File $entryPath "staged extension.js"
    $content = Get-Content -LiteralPath $entryPath -Raw
    $pattern = 'require\s*\(\s*[''"](\./[^''"]+)[''"]\s*\)'
    $matches = [regex]::Matches($content, $pattern)
    foreach ($m in $matches) {
        $req = $m.Groups[1].Value
        $baseCandidate = Resolve-RepoPath $ExtStageDir $req
        $candidates = @(
            $baseCandidate,
            "$baseCandidate.js",
            "$baseCandidate.json",
            (Join-Path $baseCandidate "index.js")
        )
        $found = $false
        foreach ($cand in $candidates) {
            if (Test-Path -LiteralPath $cand -PathType Leaf) {
                $found = $true
                break
            }
        }
        if (-not $found) {
            throw "Missing staged module for require('$req') in extension.js."
        }
    }
}

function New-VsixArchive([string]$StageDir, [string]$VsixPath) {
    $stageFull = [System.IO.Path]::GetFullPath($StageDir).TrimEnd('\', '/')
    $files = Get-ChildItem -LiteralPath $stageFull -Recurse -File | Sort-Object {
        $_.FullName.Substring($stageFull.Length).TrimStart('\', '/').Replace('\', '/')
    }

    $tmpVsixPath = "$VsixPath.tmp-$([guid]::NewGuid().ToString('N'))"
    try {
        $archive = [System.IO.Compression.ZipFile]::Open($tmpVsixPath, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $entryName = $file.FullName.Substring($stageFull.Length).TrimStart('\', '/').Replace('\', '/')
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive,
                    $file.FullName,
                    $entryName,
                    [System.IO.Compression.CompressionLevel]::Optimal
                )
            }
        }
        finally {
            $archive.Dispose()
        }

        if (Test-Path -LiteralPath $VsixPath -PathType Leaf) {
            [System.IO.File]::Replace($tmpVsixPath, $VsixPath, [NullString]::Value)
        }
        else {
            [System.IO.File]::Move($tmpVsixPath, $VsixPath)
        }
    }
    finally {
        if (Test-Path -LiteralPath $tmpVsixPath -PathType Leaf) {
            Remove-Item -LiteralPath $tmpVsixPath -Force -ErrorAction SilentlyContinue
        }
    }
}

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\.."))
Require-File (Join-Path $repoRoot "BlitzCS.slnx") "repository root marker (BlitzCS.slnx)"

$outDirFull = Resolve-RepoPath $repoRoot $OutDir
$nativeDirFull = Resolve-RepoPath $repoRoot $NativeDir
$extSrcDir = Join-Path $repoRoot "tools\VSCodeExtension"
$pkgJsonPath = Join-Path $extSrcDir "package.json"
Require-File $pkgJsonPath "extension package.json"
$checkVersionScript = Join-Path $repoRoot "scripts\check-version.ps1"
if (Test-Path -LiteralPath $checkVersionScript -PathType Leaf) {
    $null = & $checkVersionScript -RepoRoot $repoRoot
}
$pkg = Get-Content -LiteralPath $pkgJsonPath -Raw | ConvertFrom-Json
$version = [string]$pkg.version
if (-not $version) {
    throw "Extension package.json is missing version."
}

# Validate required inputs up front.
$extFiles = @("extension.js", "commandArgs.js", "package.json", "language-configuration.json", "README.md")
foreach ($extFile in $extFiles) {
    Require-File (Join-Path $extSrcDir $extFile) "extension file ($extFile)"
}
foreach ($extDir in @("snippets", "syntaxes")) {
    Require-Directory (Join-Path $extSrcDir $extDir) "extension directory ($extDir)"
}
foreach ($rootFile in @("LICENSE", "NOTICE", "THIRD_PARTY_NOTICES.md")) {
    Require-File (Join-Path $repoRoot $rootFile) "license notice ($rootFile)"
}
Require-Directory (Join-Path $repoRoot "licenses") "licenses directory"

# Validate D3D11 native inputs for both Win32 and Win64.
foreach ($rid in @("win-x86", "win-x64")) {
    $sdlPath = Join-Path $nativeDirFull "sdl3\$rid\SDL3.dll"
    if (-not (Test-Path -LiteralPath $sdlPath -PathType Leaf)) {
        throw "Missing SDL3 native library for ${rid}: $sdlPath (run: python tools/install_sdl3.py)"
    }
    Require-File (Join-Path $repoRoot "native\fmod\$rid\fmodcore.dll") "FMOD native library ($rid)"
}

$hasVulkan = -not [string]::IsNullOrWhiteSpace($VulkanNative)
$vulkanNativeFull = ""
if ($hasVulkan) {
    $vulkanNativeFull = Resolve-RepoPath $repoRoot $VulkanNative
    Require-Directory $vulkanNativeFull "Vulkan native directory"
    foreach ($rel in @("blitzvk.dll", "SDL3_ttf.dll", "sdl3\win-x64\SDL3.dll")) {
        Require-File (Join-Path $vulkanNativeFull $rel) "Vulkan native file ($rel)"
    }
}

$workId = [guid]::NewGuid().ToString("N")
$stageDir = Join-Path $outDirFull "_stage_$workId"
$buildDir = Join-Path $outDirFull "_build_$workId"
$extStageDir = Join-Path $stageDir "extension"
$cliStageDir = Join-Path $extStageDir "cli"
$vsixPath = Join-Path $outDirFull "blitzcs-$version-win32-x64.vsix"

New-Item -ItemType Directory -Path $outDirFull -Force | Out-Null

try {
    New-Item -ItemType Directory -Path $cliStageDir -Force | Out-Null

    # 1. Publish self-contained win-x64 CLI.
    Write-Host "Publishing BlitzCS.CLI (win-x64, self-contained)..."
    $publishArgs = @(
        "publish", "src\BlitzCS.CLI",
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained",
        "-m:1", "-nodeReuse:false",
        "-o", $cliStageDir
    )
    if ($VersionSuffix) {
        $publishArgs += "-p:VersionSuffix=$VersionSuffix"
    }
    Invoke-Checked "dotnet" $publishArgs $repoRoot "dotnet publish BlitzCS.CLI"

    Write-Utf8NoBom (Join-Path $cliStageDir "blitzcs.cmd") "@echo off`r`n`"%~dp0BlitzCS.CLI.exe`" %*`r`n"

    $runtimeVersion = Get-CliRuntimeVersion (Join-Path $cliStageDir "BlitzCS.CLI.runtimeconfig.json")
    Write-Host "Published CLI uses Microsoft.NETCore.App $runtimeVersion"

    # 2. Generate and rewrite D3D11 Win32 + Win64 catalogs.
    # D3D11 generator references src/*/bin/Release/net10.0/*.dll via samples/Audio/scp.json.
    Write-Host "Building GenerateWindowsRuntimeCatalog (D3D11)..."
    Invoke-Checked "dotnet" @(
        "build", "tools\GenerateWindowsRuntimeCatalog",
        "-c", "Release",
        "-m:1", "-nodeReuse:false"
    ) $repoRoot "dotnet build GenerateWindowsRuntimeCatalog (D3D11)"

    $d3d11GenBin = Join-Path $repoRoot "tools\GenerateWindowsRuntimeCatalog\bin\Release\net10.0"
    $d3d11GenExe = Join-Path $d3d11GenBin "GenerateWindowsRuntimeCatalog.exe"
    Require-File $d3d11GenExe "D3D11 catalog generator executable"

    $d3d11RawDir = Join-Path $buildDir "catalog-d3d11"
    Write-Host "Generating D3D11 Win32/Win64 catalogs..."
    Invoke-Checked $d3d11GenExe @($d3d11RawDir, $nativeDirFull) $repoRoot "GenerateWindowsRuntimeCatalog (D3D11)"
    Rewrite-AndCopyCatalog $d3d11RawDir $d3d11GenBin (Join-Path $cliStageDir "runtime") @("Win32", "Win64")

    # 3. Optionally generate and rewrite Vulkan Win64 catalog.
    if ($hasVulkan) {
        $vkArtifacts = Join-Path $buildDir "vk-artifacts"
        Write-Host "Building GenerateWindowsRuntimeCatalog (Vulkan)..."
        Invoke-Checked "dotnet" @(
            "build", "tools\GenerateWindowsRuntimeCatalog",
            "-c", "Release",
            "-p:BlitzVulkan=true",
            "-m:1", "-nodeReuse:false",
            "--artifacts-path", $vkArtifacts
        ) $repoRoot "dotnet build GenerateWindowsRuntimeCatalog (Vulkan)"

        $vkGenBin = Join-Path $vkArtifacts "bin\GenerateWindowsRuntimeCatalog\release"
        $vkGenExe = Join-Path $vkGenBin "GenerateWindowsRuntimeCatalog.exe"
        Require-File $vkGenExe "Vulkan catalog generator executable"

        $vkRawDir = Join-Path $buildDir "catalog-vulkan"
        Write-Host "Generating Vulkan Win64 catalog..."
        Invoke-Checked $vkGenExe @($vkRawDir, $vulkanNativeFull) $repoRoot "GenerateWindowsRuntimeCatalog (Vulkan)"
        Rewrite-AndCopyCatalog $vkRawDir $vkGenBin (Join-Path $cliStageDir "runtime-vulkan") @("Win64")
    }

    # 4. Copy .NET runtime, host, and crossgen2 toolchain packs matching the CLI runtime version.
    $nugetRoot = Get-NuGetPackagesRoot
    $dotnetRoot = Get-DotNetRoot
    $toolchainStage = Join-Path $cliStageDir "toolchain"
    New-Item -ItemType Directory -Path $toolchainStage -Force | Out-Null

    Write-Host "Copying toolchain packs for .NET $runtimeVersion..."
    foreach ($rid in @("win-x64", "win-x86")) {
        $runtimeCandidates = @((Join-Path $nugetRoot "microsoft.netcore.app.runtime.$rid"))
        $runtimePack = Find-PackVersionDir $runtimeCandidates $runtimeVersion "data\RuntimeList.xml" "runtime.$rid pack"
        Copy-RuntimePack $runtimePack (Join-Path $toolchainStage "runtime.$rid")

        $hostCandidates = @((Join-Path $nugetRoot "microsoft.netcore.app.host.$rid"))
        if ($dotnetRoot) {
            $hostCandidates += (Join-Path $dotnetRoot "packs\Microsoft.NETCore.App.Host.$rid")
        }
        $hostPack = Find-PackVersionDir $hostCandidates $runtimeVersion "runtimes\$rid\native\apphost.exe" "host.$rid pack"
        Copy-HostPack $hostPack $rid (Join-Path $toolchainStage "host.$rid")
    }

    $crossgenCandidates = @((Join-Path $nugetRoot "microsoft.netcore.app.crossgen2.win-x64"))
    $crossgenPack = Find-PackVersionDir $crossgenCandidates $runtimeVersion "tools\crossgen2.exe" "crossgen2.win-x64 pack"
    Copy-Crossgen2Pack $crossgenPack (Join-Path $toolchainStage "crossgen2.win-x64")

    # 5. Copy extension files and notices.
    foreach ($extFile in $extFiles) {
        Copy-Item -LiteralPath (Join-Path $extSrcDir $extFile) -Destination (Join-Path $extStageDir $extFile) -Force
    }
    Assert-RelativeRequiresInStage $extStageDir
    foreach ($extDir in @("snippets", "syntaxes")) {
        Copy-DirectoryRecursive (Join-Path $extSrcDir $extDir) (Join-Path $extStageDir $extDir)
    }
    foreach ($rootFile in @("LICENSE", "NOTICE", "THIRD_PARTY_NOTICES.md")) {
        Copy-Item -LiteralPath (Join-Path $repoRoot $rootFile) -Destination (Join-Path $extStageDir $rootFile) -Force
    }
    Copy-DirectoryRecursive (Join-Path $repoRoot "licenses") (Join-Path $extStageDir "licenses")

    # 5b. Optionally sign BlitzCS-authored PE binaries before packing the VSIX.
    if ($Sign) {
        $signScript = Join-Path $repoRoot "scripts\sign-artifacts.ps1"
        if (Test-Path -LiteralPath $signScript -PathType Leaf) {
            Write-Host "Signing BlitzCS binaries inside staged VSIX..."
            $toSign = @(Get-ChildItem -LiteralPath $cliStageDir -Recurse -File | Where-Object {
                ($_.Name -eq "BlitzCS.CLI.exe" -or $_.Name -eq "blitzvk.dll" -or $_.Name -like "BlitzCS*.dll" -or $_.Name -like "Blitz3DCS*.dll") -and
                ($_.FullName -notmatch '\\toolchain\\')
            } | Select-Object -ExpandProperty FullName)
            if ($toSign.Count -gt 0) {
                $signParams = @{ Paths = $toSign }
                if ($AllowUntrustedRoot) {
                    $signParams["AllowUntrustedRoot"] = $true
                }
                & $signScript @signParams | Out-Host
            }
        }
    }

    # 6. Write VSIX metadata and OPC content types.
    Write-Utf8NoBom (Join-Path $stageDir "extension.vsixmanifest") (New-VsixManifest $pkg $hasVulkan)
    Write-Utf8NoBom (Join-Path $stageDir "[Content_Types].xml") (New-ContentTypesXml $stageDir)

    # 7. Create .vsix archive.
    Write-Host "Packing $vsixPath..."
    New-VsixArchive $stageDir $vsixPath
    Write-Output $vsixPath
}
finally {
    foreach ($tempPath in @($stageDir, $buildDir)) {
        if (Test-Path -LiteralPath $tempPath) {
            Remove-Item -LiteralPath $tempPath -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
