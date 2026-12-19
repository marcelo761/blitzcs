<#
.SYNOPSIS
Copies FMOD Core (fmod.dll from the FMOD Engine install) into artifacts/native/fmod/<rid>/fmodcore.dll.

.DESCRIPTION
BlitzCS implements the FMOD 3.75 API on FMOD Core. The Core library is renamed fmodcore.dll so it never clashes
with the fmod.dll (3.75) that Blitz3D games ship next to their executables. FMOD is proprietary: it is not in the
repository, and distributing it needs an FMOD licence (https://www.fmod.com/licensing).

.PARAMETER FmodRoot
The FMOD Engine "api/core" folder. Defaults to the Windows installer's location.
#>
param(
    [string]$FmodRoot = "${env:ProgramFiles(x86)}\FMOD SoundSystem\FMOD Studio API Windows\api\core"
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$targets = @{ 'win-x64' = 'x64'; 'win-x86' = 'x86'; 'win-arm64' = 'arm64' }
foreach ($rid in $targets.Keys) {
    $source = Join-Path $FmodRoot "lib\$($targets[$rid])\fmod.dll"
    if (-not (Test-Path $source)) { Write-Warning "FMOD Core for $rid not found at $source"; continue }
    $destination = Join-Path $repository "artifacts\native\fmod\$rid"
    New-Item -ItemType Directory -Force $destination | Out-Null
    Copy-Item $source (Join-Path $destination 'fmodcore.dll') -Force
    Write-Output "$rid -> $destination\fmodcore.dll"
}
