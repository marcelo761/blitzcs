param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

$sdl3 = Join-Path $RepoRoot "artifacts\native\sdl3\win-x64\SDL3.dll"
$sndfile = Join-Path $RepoRoot "artifacts\native\libsndfile\win-x64\sndfile.dll"
if (-not (Test-Path $sdl3)) {
    throw "Missing $sdl3. Run 'python tools/install_sdl3.py' first."
}
if (-not (Test-Path $sndfile)) {
    throw "Missing $sndfile. Run 'python tools/install_libsndfile.py' first."
}

$env:BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND = "1"
$env:BLITZCS_RUN_D3D11_SMOKE = "1"

$suites = @(
    "tests/Blitz3DCS.Audio.Tests/Blitz3DCS.Audio.Tests.csproj",
    "tests/Blitz3DCS.Windowing.Tests/Blitz3DCS.Windowing.Tests.csproj",
    "tests/Blitz3DCS.Graphics.D3D11.Tests/Blitz3DCS.Graphics.D3D11.Tests.csproj",
    "tests/Blitz3DCS.Engine.Windows.Tests/Blitz3DCS.Engine.Windows.Tests.csproj"
)

foreach ($suite in $suites) {
    Write-Host "=== Running $suite ($Configuration) ==="
    dotnet test $suite -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}
