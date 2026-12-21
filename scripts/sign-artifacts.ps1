<#
.SYNOPSIS
Optionally Authenticode-signs PE binaries (.exe/.dll) using a PFX certificate from environment variables or parameters, and verifies every signature.

.DESCRIPTION
Reads certificate material from:
  - BLITZCS_SIGN_PFX_PATH (or -PfxPath): path to a .pfx file
  - BLITZCS_SIGN_PFX_BASE64 (or -PfxBase64): base64-encoded .pfx contents
  - BLITZCS_SIGN_PFX_PASSWORD (or -PfxPassword): password for the .pfx
  - BLITZCS_SIGN_TIMESTAMP_URL (or -TimestampUrl): optional RFC 3161 timestamp server URL

When no certificate is configured, exits 0 with a warning so local builds and unsigned CI stay green.
When -RequireSignature is specified and no certificate is configured, fails nonzero.
When a certificate is configured, signs each target with signtool.exe (SHA-256) and verifies
each signature via Get-AuthenticodeSignature.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Paths,
    [string]$PfxPath = "",
    [string]$PfxBase64 = "",
    [string]$PfxPassword = "",
    [string]$TimestampUrl = "",
    [string]$SignToolPath = "",
    [switch]$AllowUntrustedRoot,
    [switch]$RequireSignature
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Find-SignTool([string]$ExplicitPath) {
    if ($ExplicitPath) {
        if (-not (Test-Path -LiteralPath $ExplicitPath -PathType Leaf)) {
            throw "Specified signtool.exe not found: $ExplicitPath"
        }
        return [System.IO.Path]::GetFullPath($ExplicitPath)
    }

    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) {
        return $cmd.Source
    }

    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path -LiteralPath $kitsRoot -PathType Container) {
        $found = Get-ChildItem -LiteralPath $kitsRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) {
            return $found.FullName
        }
    }

    return $null
}

$resolvedPfxPath = if ($PfxPath) { $PfxPath } elseif ($env:BLITZCS_SIGN_PFX_PATH) { $env:BLITZCS_SIGN_PFX_PATH } else { "" }
$resolvedPfxBase64 = if ($PfxBase64) { $PfxBase64 } elseif ($env:BLITZCS_SIGN_PFX_BASE64) { $env:BLITZCS_SIGN_PFX_BASE64 } else { "" }
$resolvedPassword = if ($PfxPassword) { $PfxPassword } elseif ($env:BLITZCS_SIGN_PFX_PASSWORD) { $env:BLITZCS_SIGN_PFX_PASSWORD } else { "" }
$resolvedTimestamp = if ($TimestampUrl) { $TimestampUrl } elseif ($env:BLITZCS_SIGN_TIMESTAMP_URL) { $env:BLITZCS_SIGN_TIMESTAMP_URL } else { "" }

if (-not $resolvedPfxPath -and -not $resolvedPfxBase64) {
    $msg = "Authenticode signing skipped: neither BLITZCS_SIGN_PFX_PATH nor BLITZCS_SIGN_PFX_BASE64 is configured."
    if ($RequireSignature) {
        throw $msg
    }
    Write-Warning $msg
    exit 0
}

$targetFiles = New-Object System.Collections.Generic.List[string]
foreach ($p in $Paths) {
    if (-not $p) { continue }
    $full = [System.IO.Path]::GetFullPath($p)
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "Signing target does not exist: $full"
    }
    $ext = [System.IO.Path]::GetExtension($full).ToLowerInvariant()
    if ($ext -notin @(".exe", ".dll")) {
        throw "Unsupported file extension '$ext' for Authenticode signing: $full (expected .exe or .dll)."
    }
    $targetFiles.Add($full)
}

if ($targetFiles.Count -eq 0) {
    Write-Warning "Authenticode signing skipped: no target files supplied."
    exit 0
}

$signTool = Find-SignTool $SignToolPath
if (-not $signTool) {
    throw "signtool.exe not found. Install the Windows SDK or pass -SignToolPath."
}

$tempPfx = ""
$pfxToUse = ""
try {
    if ($resolvedPfxPath) {
        if (-not (Test-Path -LiteralPath $resolvedPfxPath -PathType Leaf)) {
            throw "Signing PFX file not found: $resolvedPfxPath"
        }
        $pfxToUse = [System.IO.Path]::GetFullPath($resolvedPfxPath)
    }
    else {
        $bytes = [System.Convert]::FromBase64String($resolvedPfxBase64.Trim())
        $tempPfx = Join-Path ([System.IO.Path]::GetTempPath()) ("blitzcs-sign-" + [guid]::NewGuid().ToString("N") + ".pfx")
        [System.IO.File]::WriteAllBytes($tempPfx, $bytes)
        $pfxToUse = $tempPfx
    }

    # Load certificate once to validate password and extract expected thumbprint without modifying any cert store.
    $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
    try {
        $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($pfxToUse, $resolvedPassword, $flags)
    }
    catch {
        throw "Failed to load PFX certificate (invalid file or password): $($_.Exception.Message)"
    }
    $expectedThumbprint = $cert.Thumbprint
    $cert.Dispose()

    Write-Host "Signing $($targetFiles.Count) file(s) with signtool ($signTool), signer thumbprint $expectedThumbprint..."

    foreach ($file in $targetFiles) {
        $signArgs = @("sign", "/fd", "SHA256", "/f", $pfxToUse)
        if ($resolvedPassword) {
            $signArgs += @("/p", $resolvedPassword)
        }
        if ($resolvedTimestamp) {
            $signArgs += @("/tr", $resolvedTimestamp, "/td", "SHA256")
        }
        $signArgs += $file

        & $signTool @signArgs | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "signtool failed for '$file' with exit code $LASTEXITCODE."
        }

        $sig = Get-AuthenticodeSignature -LiteralPath $file
        if ($null -eq $sig.SignerCertificate) {
            throw "Verification failed for '$file': missing embedded signer certificate."
        }
        if ($sig.SignerCertificate.Thumbprint -ine $expectedThumbprint) {
            throw "Verification failed for '$file': signer thumbprint '$($sig.SignerCertificate.Thumbprint)' does not match expected '$expectedThumbprint'."
        }

        $allowedStatuses = if ($AllowUntrustedRoot) {
            @("Valid", "UnknownError")
        }
        else {
            @("Valid")
        }
        $statusName = $sig.Status.ToString()
        if ($statusName -notin $allowedStatuses) {
            throw "Verification failed for '$file': Authenticode status is '$statusName' ($($sig.StatusMessage))."
        }
        Write-Host "  Verified: $(Split-Path -Leaf $file) [$statusName] thumbprint=$($sig.SignerCertificate.Thumbprint)"
    }
}
finally {
    if ($tempPfx -and (Test-Path -LiteralPath $tempPfx -PathType Leaf)) {
        Remove-Item -LiteralPath $tempPfx -Force -ErrorAction SilentlyContinue
    }
}
