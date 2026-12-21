<#
.SYNOPSIS
Runs the full non-BCSBRE Windows validation matrix and writes JSON + Markdown reports with exact passed/failed/skipped counts.

.DESCRIPTION
Covers:
  - BlitzCS.Compiler.Tests
  - BlitzCS.CLI.Tests
  - BlitzCS.OriginalRuntime.Host.Tests
  - BlitzCS.NativeInterop.Tests
  - Blitz3DCS.Engine.Tests
  - Blitz3DCS.Audio.Tests
  - Blitz3DCS.Windowing.Tests
  - Blitz3DCS.Graphics.D3D11.Tests
  - Blitz3DCS.Engine.Windows.Tests (Direct3D 11)
  - Optional: Blitz3DCS.Engine.Windows.Tests (Vulkan, when -IncludeVulkan is supplied)
  - VS Code extension tests (node --test tools/VSCodeExtension/test/commandArgs.test.js)

Deprecated BCSBRE projects (BlitzCS.BinaryCompiler*, BlitzCS.Linking.E2E.Tests) are excluded.
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$ReportDir = "artifacts/validation/windows",
    [switch]$DisableGpu,
    [switch]$IncludeVulkan,
    [switch]$IncludePublishTests,
    [int]$MaxCpuCount = 2
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$reportFull = if ([System.IO.Path]::IsPathRooted($ReportDir)) {
    [System.IO.Path]::GetFullPath($ReportDir)
}
else {
    [System.IO.Path]::GetFullPath((Join-Path $repoRoot $ReportDir))
}
$trxDir = Join-Path $reportFull "trx"
New-Item -ItemType Directory -Path $trxDir -Force | Out-Null

# Check native prerequisites for windowing/audio/GPU suites.
$sdl3 = Join-Path $repoRoot "artifacts\native\sdl3\win-x64\SDL3.dll"
$fmod = Join-Path $repoRoot "native\fmod\win-x64\fmodcore.dll"
$hasSdl3 = Test-Path -LiteralPath $sdl3 -PathType Leaf
$hasFmod = Test-Path -LiteralPath $fmod -PathType Leaf
if (-not $DisableGpu) {
    if (-not $hasSdl3) {
        Write-Warning "SDL3.dll not found at $sdl3 (run: python tools/install_sdl3.py). Native windowing/GPU smokes may skip or fail."
    }
    if (-not $hasFmod) {
        Write-Warning "fmodcore.dll not found at $fmod. Native audio tests may skip or fail."
    }
}

$prevHwnd = $env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND
$prevD3d = $env:BLITZCS_RUN_D3D11_SMOKE
$prevPublish = $env:BLITZCS_TEST_PUBLISH

if (-not $DisableGpu) {
    $env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND = "1"
    $env:BLITZCS_RUN_D3D11_SMOKE = "1"
}
else {
    Remove-Item Env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND -ErrorAction SilentlyContinue
    Remove-Item Env:BLITZCS_RUN_D3D11_SMOKE -ErrorAction SilentlyContinue
}
if ($IncludePublishTests) {
    $env:BLITZCS_TEST_PUBLISH = "1"
}

$suites = @(
    @{ Name = "BlitzCS.Compiler.Tests"; Project = "tests/BlitzCS.Compiler.Tests/BlitzCS.Compiler.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "BlitzCS.CLI.Tests"; Project = "tests/BlitzCS.CLI.Tests/BlitzCS.CLI.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "BlitzCS.OriginalRuntime.Host.Tests"; Project = "tests/BlitzCS.OriginalRuntime.Host.Tests/BlitzCS.OriginalRuntime.Host.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "BlitzCS.NativeInterop.Tests"; Project = "tests/BlitzCS.NativeInterop.Tests/BlitzCS.NativeInterop.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "Blitz3DCS.Engine.Tests"; Project = "tests/Blitz3DCS.Engine.Tests/Blitz3DCS.Engine.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "Blitz3DCS.Audio.Tests"; Project = "tests/Blitz3DCS.Audio.Tests/Blitz3DCS.Audio.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "Blitz3DCS.Windowing.Tests"; Project = "tests/Blitz3DCS.Windowing.Tests/Blitz3DCS.Windowing.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "Blitz3DCS.Graphics.D3D11.Tests"; Project = "tests/Blitz3DCS.Graphics.D3D11.Tests/Blitz3DCS.Graphics.D3D11.Tests.csproj"; ExtraArgs = @() },
    @{ Name = "Blitz3DCS.Engine.Windows.Tests (D3D11)"; Project = "tests/Blitz3DCS.Engine.Windows.Tests/Blitz3DCS.Engine.Windows.Tests.csproj"; ExtraArgs = @() }
)

if ($IncludeVulkan) {
    $vkArtifacts = Join-Path $reportFull "vk-artifacts"
    $suites += @{
        Name = "Blitz3DCS.Engine.Windows.Tests (Vulkan)"
        Project = "tests/Blitz3DCS.Engine.Windows.Tests/Blitz3DCS.Engine.Windows.Tests.csproj"
        ExtraArgs = @("-p:BlitzVulkan=true", "--artifacts-path", $vkArtifacts)
    }
}

$results = New-Object System.Collections.Generic.List[object]
$totalPassed = 0
$totalFailed = 0
$totalSkipped = 0
$anyFailure = $false

function Parse-TrxCounts([string]$TrxPath) {
    [xml]$xml = Get-Content -LiteralPath $TrxPath -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace("t", "http://microsoft.com/schemas/VisualStudio/TeamTest/2010")
    $counters = $xml.SelectSingleNode("//t:ResultSummary/t:Counters", $ns)
    if ($null -eq $counters) {
        return @{ Total = 0; Passed = 0; Failed = 0; Skipped = 0 }
    }
    $total = [int]$counters.total
    $executed = [int]$counters.executed
    $passed = [int]$counters.passed
    $failed = [int]$counters.failed + [int]$counters.error + [int]$counters.timeout + [int]$counters.aborted
    $skipped = [Math]::Max(0, $total - $executed)
    return @{ Total = $total; Passed = $passed; Failed = $failed; Skipped = $skipped }
}

try {
    Push-Location $repoRoot
    try {
        $commit = (& git rev-parse --short HEAD 2>$null | Out-String).Trim()
        if (-not $commit) { $commit = "unknown" }

        foreach ($suite in $suites) {
            $safeName = ($suite.Name -replace '[^A-Za-z0-9._-]', '_')
            $trxName = "$safeName.trx"
            $trxPath = Join-Path $trxDir $trxName
            if (Test-Path -LiteralPath $trxPath -PathType Leaf) {
                Remove-Item -LiteralPath $trxPath -Force
            }

            Write-Host "=== Running $($suite.Name) ($Configuration) ==="
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $dotnetArgs = @(
                "test", $suite.Project,
                "-c", $Configuration,
                "-m:$MaxCpuCount",
                "--nologo",
                "--results-directory", $trxDir,
                "--logger", "trx;LogFileName=$trxName"
            ) + $suite.ExtraArgs

            & dotnet @dotnetArgs | Out-Host
            $exitCode = $LASTEXITCODE
            $sw.Stop()

            $counts = if (Test-Path -LiteralPath $trxPath -PathType Leaf) {
                Parse-TrxCounts $trxPath
            }
            else {
                @{ Total = 0; Passed = 0; Failed = if ($exitCode -ne 0) { 1 } else { 0 }; Skipped = 0 }
            }

            if ($exitCode -ne 0 -or $counts.Failed -gt 0) {
                $anyFailure = $true
            }
            $totalPassed += $counts.Passed
            $totalFailed += $counts.Failed
            $totalSkipped += $counts.Skipped

            $results.Add([ordered]@{
                name = $suite.Name
                passed = $counts.Passed
                failed = $counts.Failed
                skipped = $counts.Skipped
                total = $counts.Total
                exitCode = $exitCode
                durationSeconds = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
                trxFile = $trxName
            })
        }

        # Run VS Code extension unit tests when node is available.
        if (Get-Command node -ErrorAction SilentlyContinue) {
            Write-Host "=== Running VS Code extension tests (node --test) ==="
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $nodeOut = (& node --test tools/VSCodeExtension/test/commandArgs.test.js 2>&1 | Out-String)
            $nodeExit = $LASTEXITCODE
            $sw.Stop()
            Write-Host $nodeOut

            $nPass = 0; $nFail = 0; $nSkip = 0; $nTotal = 0
            if ($nodeOut -match '(?m)^.*tests\s+(\d+)') { $nTotal = [int]$Matches[1] }
            if ($nodeOut -match '(?m)^.*pass\s+(\d+)') { $nPass = [int]$Matches[1] }
            if ($nodeOut -match '(?m)^.*fail\s+(\d+)') { $nFail = [int]$Matches[1] }
            if ($nodeOut -match '(?m)^.*skipped\s+(\d+)') { $nSkip = [int]$Matches[1] }

            if ($nodeExit -ne 0 -or $nFail -gt 0) {
                $anyFailure = $true
            }
            $totalPassed += $nPass
            $totalFailed += $nFail
            $totalSkipped += $nSkip

            $results.Add([ordered]@{
                name = "VSCodeExtension (commandArgs.test.js)"
                passed = $nPass
                failed = $nFail
                skipped = $nSkip
                total = $nTotal
                exitCode = $nodeExit
                durationSeconds = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
                trxFile = ""
            })
        }

        $report = [ordered]@{
            generatedAt = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
            commit = $commit
            configuration = $Configuration
            gpuEnabled = (-not $DisableGpu)
            publishTestsEnabled = [bool]$IncludePublishTests
            vulkanIncluded = [bool]$IncludeVulkan
            summary = [ordered]@{
                passed = $totalPassed
                failed = $totalFailed
                skipped = $totalSkipped
                suites = $results.Count
                allPassed = (-not $anyFailure)
            }
            suites = $results
        }

        $jsonPath = Join-Path $reportFull "report.json"
        [System.IO.File]::WriteAllText($jsonPath, (($report | ConvertTo-Json -Depth 8) + "`n"), $utf8NoBom)

        $mdLines = New-Object System.Collections.Generic.List[string]
        $mdLines.Add("# Windows Validation Report")
        $mdLines.Add("")
        $mdLines.Add("- Commit: ``$commit``")
        $mdLines.Add("- Configuration: ``$Configuration``")
        $mdLines.Add("- GPU smokes enabled: ``$(-not $DisableGpu)``")
        $mdLines.Add("- Publish tests enabled: ``$([bool]$IncludePublishTests)``")
        $mdLines.Add("- Generated at (UTC): ``$($report.generatedAt)``")
        $mdLines.Add("")
        $mdLines.Add("| Suite | Passed | Failed | Skipped | Duration (s) | Exit |")
        $mdLines.Add("| --- | ---: | ---: | ---: | ---: | ---: |")
        foreach ($r in $results) {
            $mdLines.Add("| $($r.name) | $($r.passed) | $($r.failed) | $($r.skipped) | $($r.durationSeconds) | $($r.exitCode) |")
        }
        $mdLines.Add("| **Total** | **$totalPassed** | **$totalFailed** | **$totalSkipped** | | |")
        $mdPath = Join-Path $reportFull "report.md"
        [System.IO.File]::WriteAllText($mdPath, (($mdLines -join "`n") + "`n"), $utf8NoBom)

        Write-Host ""
        Write-Host "Validation summary: $totalPassed passed, $totalFailed failed, $totalSkipped skipped"
        Write-Host "Reports written to: $jsonPath and $mdPath"
    }
    finally {
        Pop-Location
    }
}
finally {
    if ($null -eq $prevHwnd) { Remove-Item Env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND -ErrorAction SilentlyContinue } else { $env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND = $prevHwnd }
    if ($null -eq $prevD3d) { Remove-Item Env:BLITZCS_RUN_D3D11_SMOKE -ErrorAction SilentlyContinue } else { $env:BLITZCS_RUN_D3D11_SMOKE = $prevD3d }
    if ($null -eq $prevPublish) { Remove-Item Env:BLITZCS_TEST_PUBLISH -ErrorAction SilentlyContinue } else { $env:BLITZCS_TEST_PUBLISH = $prevPublish }
}

if ($anyFailure) {
    exit 1
}
