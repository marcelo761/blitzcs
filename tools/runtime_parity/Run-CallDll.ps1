param(
    [string]$Msvc,
    [string]$CatalogDir,
    [switch]$CompareOriginal
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $CatalogDir) { $CatalogDir = Join-Path $root 'artifacts/windows-runtime-catalog' }
$CatalogDir = (Resolve-Path -LiteralPath $CatalogDir).Path
$expected = @(
    'shared 8087 131 231'
    'distinct 8123 17 117 217'
    'output 122 100 200'
    'input 8001 17'
    'neither 0'
) * 128

function Invoke-ProbeProcess($Exe, [string[]]$Arguments, $Work, $EnvironmentOverrides = @{}, $Timeout = 120) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($Exe)
    $info.WorkingDirectory = $Work
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    # Arguments are fixture paths and switches. Every path ends in a file name.
    $info.Arguments = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    foreach ($key in $EnvironmentOverrides.Keys) {
        $info.EnvironmentVariables[$key] = $EnvironmentOverrides[$key]
    }
    $process = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($Timeout * 1000)) {
            $process.Kill()
            $null = $process.WaitForExit(5000)
            $detail = if ($stderr.Status -eq 'RanToCompletion') { $stderr.Result }
            throw "$Exe timed out after $Timeout seconds`n$detail"
        }
        if ($process.ExitCode -ne 0) {
            throw "$Exe $($info.Arguments) exited $($process.ExitCode)`n$($stdout.Result)$($stderr.Result)"
        }
        return $stdout.Result
    }
    finally {
        $process.Dispose()
    }
}

function Assert-PeMachine($Path, $ExpectedMachine) {
    $reader = [System.IO.BinaryReader]::new([System.IO.File]::OpenRead($Path))
    try {
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne $ExpectedMachine) {
            throw "$Path has the wrong PE machine. Expected $('0x{0:X4}' -f $ExpectedMachine)."
        }
    }
    finally {
        $reader.Dispose()
    }
}

function Assert-ProbeOutput($Label, $Work) {
    $path = Join-Path $Work 'call_dll.out'
    $lines = [System.IO.File]::ReadAllLines($path)
    Remove-Item -LiteralPath $path
    if ($lines.Count -ne $expected.Count) {
        throw "$Label produced $($lines.Count) lines, expected $($expected.Count)."
    }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($lines[$i] -cne $expected[$i]) {
            throw "$Label line $($i + 1) produced '$($lines[$i])', expected '$($expected[$i])'."
        }
    }
    Write-Host "[PASS] ${Label}: $($lines.Count) native calls across 5 bank cases"
}

if (-not $Msvc) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $installation = (Invoke-ProbeProcess $vswhere @(
        '-latest', '-products', '*', '-requires', 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64',
        '-property', 'installationPath'
    ) $root).Trim()
    if (-not $installation) { throw 'MSVC x64/x86 build tools are required. Use -Msvc to specify the toolset directory.' }
    $vc = Join-Path $installation 'VC'
    $version = (Get-Content -LiteralPath "$vc/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt" -Raw).Trim()
    $Msvc = Join-Path $vc "Tools/MSVC/$version"
}
$Msvc = (Resolve-Path -LiteralPath $Msvc).Path
$cli = Join-Path $root 'src/BlitzCS.CLI/bin/Release/net10.0/BlitzCS.CLI.dll'
$scratch = (New-Item -ItemType Directory -Force -Path "$root/artifacts/tmp").FullName
$runDir = (New-Item -ItemType Directory -Path (Join-Path $scratch "call-dll-$([guid]::NewGuid())")).FullName
try {
    foreach ($platform in @(
        @{ Target = 'Win32'; Arch = 'x86'; Machine = 0x14c }
        @{ Target = 'Win64'; Arch = 'x64'; Machine = 0x8664 }
    )) {
        $target = $platform.Target
        $work = (New-Item -ItemType Directory -Path (Join-Path $runDir $target)).FullName
        $tools = Join-Path $Msvc "bin/Hostx64/$($platform.Arch)"
        $source = Join-Path $work 'call_dll.bb'
        Copy-Item -LiteralPath "$PSScriptRoot/call_dll.bb" -Destination $source
        $null = Invoke-ProbeProcess "$tools/cl.exe" @(
            '/nologo', '/c', '/W4', '/WX', '/GS-', '/Focall_dll.obj', "$PSScriptRoot/call_dll.c"
        ) $work
        $null = Invoke-ProbeProcess "$tools/link.exe" @(
            '/NOLOGO', '/DLL', '/NOENTRY', '/NODEFAULTLIB', '/EXPORT:BankProbe', '/OUT:call_dll.dll', 'call_dll.obj'
        ) $work
        Assert-PeMachine "$work/call_dll.dll" $platform.Machine

        $null = Invoke-ProbeProcess 'dotnet' @(
            $cli, 'build', $source, '--target', $target, '--externals', "$CatalogDir/$target.json", '--folder'
        ) $work
        $exe = Join-Path $work 'dist/call_dll/call_dll.exe'
        Assert-PeMachine $exe $platform.Machine
        $null = Invoke-ProbeProcess $exe @() $work @{ BLITZCS_WORKING_DIRECTORY = $work } -Timeout 30
        Assert-ProbeOutput "BlitzCS $target" $work
    }

    if ($CompareOriginal) {
        if ($env:BLITZ3D_HOME) {
            $work = Join-Path $runDir 'Win32'
            $original = Join-Path $work 'original.exe'
            $originalEnv = @{ blitzpath = $env:BLITZ3D_HOME }
            $null = Invoke-ProbeProcess "$env:BLITZ3D_HOME/bin/blitzcc.exe" @(
                '+q', '-o', $original, (Join-Path $work 'call_dll.bb')
            ) $work $originalEnv -Timeout 30
            Assert-PeMachine $original 0x14c
            $null = Invoke-ProbeProcess $original @() $work $originalEnv -Timeout 30
            Assert-ProbeOutput 'Blitz3D V1.118 Win32' $work
        }
        else {
            Write-Host '[SKIPPED] Blitz3D oracle: BLITZ3D_HOME is unset'
        }
    }
}
finally {
    $resolvedRun = (Resolve-Path -LiteralPath $runDir).Path
    if ([IO.Path]::GetDirectoryName($resolvedRun) -eq $scratch) {
        Remove-Item -LiteralPath $resolvedRun -Recurse -Force
    }
}
