<#
.SYNOPSIS
  Self-hosted install (D-49, docs/install.md): writes .env in the repository root from .env.example with fresh random secrets, and the Data
  Protection key-ring certificate (ADR 0009 §4) to infra/secrets/data-protection.pfx (RSA 3072, valid 10 years).
.DESCRIPTION
  Without .env: the whole file, with SONSTELLATION_ENVIRONMENT=Production and COMPOSE_PROFILES=app,worker (the self-hosted stack).
  With .env: nothing in it is changed. A copy is kept first (.env.backup-<date>-<time>); every line stays byte for byte, a key with an empty
  value is filled where it stands, keys that are missing are added at the end. SONSTELLATION_ENVIRONMENT and COMPOSE_PROFILES are never set
  in an existing .env: that would turn a developer's stack into a self-hosted one at the next "up" (ADR 0018 "Review of 4.2").
  Idempotent: a second run changes nothing; an existing certificate is never replaced. No secret is printed or passed on a command line.
  Works in Windows PowerShell 5.1 and PowerShell 7. Twin of infra/setup/new-env.sh (same behaviour, same tests: frontend/test/new-env.test.ts).
.PARAMETER Developer
  A development checkout: adds only what Compose cannot start without (the secrets of the setup client and the invitations client).
  No other key, no certificate.
.EXAMPLE
  pwsh -File infra/setup/new-env.ps1
.EXAMPLE
  pwsh -File infra/setup/new-env.ps1 -Developer
#>
[CmdletBinding()]
param([switch]$Developer)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$example = Join-Path $root '.env.example'
$target = Join-Path $root '.env'
$secrets = Join-Path (Join-Path $root 'infra') 'secrets'
$pfx = Join-Path $secrets 'data-protection.pfx'
$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Stop-WithMessage([string]$message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

if (-not (Test-Path -LiteralPath $example)) { Stop-WithMessage "Not found: $example" }

# Only the owner may read the file: on Windows an access list with the owner alone, elsewhere mode 600.
function Set-OwnerOnly([string]$path) {
    if ($onWindows) {
        $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        & icacls $path /inheritance:r /grant:r "*${sid}:(F)" | Out-Null
        if ($LASTEXITCODE -ne 0) { Stop-WithMessage "Could not restrict access to $path to your own account (icacls)." }
    } else {
        & chmod 600 $path
        if ($LASTEXITCODE -ne 0) { Stop-WithMessage "Could not restrict access to $path to your own account (chmod)." }
    }
}

# 48 letters and digits (about 285 bits): no character that .env or Compose would interpret. Rejection sampling keeps it uniform.
function New-RandomSecret {
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $chars = New-Object System.Text.StringBuilder
        $buffer = New-Object byte[] 1
        while ($chars.Length -lt 48) {
            $rng.GetBytes($buffer)
            if ($buffer[0] -lt 248) { [void]$chars.Append($alphabet[$buffer[0] % 62]) }
        }
        return $chars.ToString()
    } finally { $rng.Dispose() }
}

# The key of an assignment line (text before the first "="), or $null for a blank line, a comment or a line without "=".
function Get-Key([string]$line) {
    if ($line -eq '' -or $line.StartsWith('#') -or -not $line.Contains('=')) { return $null }
    return $line.Substring(0, $line.IndexOf('='))
}

# A file's lines without their line endings (LF or CRLF), a last line without one included.
function Read-Lines([string]$path) {
    $text = [System.IO.File]::ReadAllText($path)
    if ($text -eq '') { return , @() }
    if ($text.EndsWith("`n")) { $text = $text.Substring(0, $text.Length - 1) }
    return , @($text.Split("`n") | ForEach-Object { $_.TrimEnd("`r") })
}

# Generated when empty or missing. Names only, never values.
$generated = @('POSTGRES_PASSWORD', 'KEYCLOAK_ADMIN_PASSWORD', 'KEYCLOAK_DB_PASSWORD', 'SONSTELLATION_SETUP_CLIENT_SECRET',
    'SONSTELLATION_INVITATIONS_CLIENT_SECRET', 'AUTH_SECRET', 'AUTH_KEYCLOAK_SECRET', 'DataProtection__CertificatePassword', 'E2E_ADMIN_PASSWORD')
# All the developer switch adds: Compose refuses to start Keycloak without them.
$developerKeys = @('SONSTELLATION_SETUP_CLIENT_SECRET', 'SONSTELLATION_INVITATIONS_CLIENT_SECRET')
# What makes a stack self-hosted: only ever written to a new .env.
$selfHosted = @('SONSTELLATION_ENVIRONMENT', 'COMPOSE_PROFILES')
# Self-hosted defaults for keys .env.example leaves empty for developers.
$defaults = @{
    POSTGRES_USER = 'sonstellation'; POSTGRES_DB = 'sonstellation'; KEYCLOAK_ADMIN = 'sonstellation-bootstrap'; KEYCLOAK_PORT = '8081'
    AUTH_KEYCLOAK_ID = 'sonstellation-web'; SONSTELLATION_ENVIRONMENT = 'Production'; COMPOSE_PROFILES = 'app,worker'
}

$haveEnv = Test-Path -LiteralPath $target
$eol = "`n"
# Case-sensitive, as the names in .env are.
$existing = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
$original = @()
if ($haveEnv) {
    if ([System.IO.File]::ReadAllText($target).Contains("`r`n")) { $eol = "`r`n" }
    $original = Read-Lines $target
    foreach ($line in $original) {
        $key = Get-Key $line
        if ($null -ne $key) { $existing[$key] = $line.Substring($key.Length + 1) }
    }
}
function Get-Existing([string]$key) { if ($existing.ContainsKey($key)) { return $existing[$key] } return '' }

# Refuse before anything is written (C-L2).
if (-not $Developer) {
    if ((Test-Path -LiteralPath $pfx) -and (Get-Existing 'DataProtection__CertificatePassword') -eq '') {
        Stop-WithMessage ("infra/secrets/data-protection.pfx exists, but .env has no DataProtection__CertificatePassword for it: a new password would not open it, and the API would not start.`n" +
            "Restore .env from your backup (it holds the password). Only if this installation stores no keys for external services yet (nothing was entered on the setup or admin screen), you may instead remove infra/secrets/data-protection.pfx and run this again.")
    }
    $writable = $true
    try {
        if (Test-Path -LiteralPath $secrets -PathType Leaf) { throw 'not a folder' }
        New-Item -ItemType Directory -Force -Path $secrets | Out-Null
        $probe = Join-Path $secrets '.new-env-write-test'
        [System.IO.File]::WriteAllText($probe, '')
        Remove-Item -LiteralPath $probe -Force
    } catch { $writable = $false }
    if (-not $writable) {
        Stop-WithMessage "The folder infra/secrets cannot be created or written ($secrets). Make it a folder you may write to, then run this again; .env was not touched."
    }
}

# What this run adds: key -> value, in .env.example's order.
$fill = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
$order = New-Object System.Collections.Generic.List[string]
$created = New-Object System.Collections.Generic.List[string]
$exampleLines = Read-Lines $example
foreach ($line in $exampleLines) {
    $key = Get-Key $line
    if ($null -eq $key -or (Get-Existing $key) -ne '' -or $fill.ContainsKey($key)) { continue }
    if ($Developer -and $developerKeys -cnotcontains $key) { continue }
    if ($generated -ccontains $key) { $value = New-RandomSecret; $created.Add($key) }
    elseif ($haveEnv -and $selfHosted -ccontains $key) { continue }
    else {
        $value = $line.Substring($key.Length + 1)
        if ($value -eq '' -and $defaults.ContainsKey($key)) { $value = $defaults[$key] }
    }
    if ($value -eq '') { continue }
    $fill[$key] = $value
    $order.Add($key)
}

$out = New-Object System.Text.StringBuilder
$changed = $true
if (-not $haveEnv) {
    # A new file: .env.example's lines, with the values of this run.
    foreach ($line in $exampleLines) {
        $key = Get-Key $line
        if ($null -ne $key -and $fill.ContainsKey($key)) { $line = "$key=$($fill[$key])" }
        [void]$out.Append($line).Append("`n")
    }
} elseif ($order.Count -eq 0) {
    $changed = $false
    Write-Host 'Nothing to add: .env has every value this version needs. It was not changed.'
} else {
    $backup = "$target.backup-$([DateTime]::Now.ToString('yyyyMMdd-HHmmss'))"
    Copy-Item -LiteralPath $target -Destination $backup
    Set-OwnerOnly $backup
    Write-Host "Kept a copy of .env as $(Split-Path -Leaf $backup)."
    # Every line as it is; an empty value this run fills is filled where it stands; the rest is added at the end. The file is taken
    # apart on line feeds only, so each line keeps its own ending.
    $placed = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $text = [System.IO.File]::ReadAllText($target)
    $rawLines = @()
    if ($text -ne '') {
        if ($text.EndsWith("`n")) { $text = $text.Substring(0, $text.Length - 1) }
        $rawLines = $text.Split("`n")
    }
    foreach ($raw in $rawLines) {
        $bare = $raw.TrimEnd("`r")
        $key = Get-Key $bare
        if ($null -ne $key -and $bare -ceq "$key=" -and $fill.ContainsKey($key) -and $placed.Add($key)) {
            [void]$out.Append("$key=$($fill[$key])").Append($eol)
        } else {
            [void]$out.Append($raw).Append("`n")
        }
    }
    $header = $false
    foreach ($key in $order) {
        if ($placed.Contains($key)) { continue }
        if (-not $header) {
            [void]$out.Append("# Added by infra/setup/new-env on $([DateTime]::Now.ToString('yyyy-MM-dd'))").Append($eol)
            $header = $true
        }
        [void]$out.Append("$key=$($fill[$key])").Append($eol)
    }
}

if ($changed) {
    $temporary = "$target.new"
    [System.IO.File]::WriteAllText($temporary, $out.ToString(), $utf8)
    Move-Item -Force -LiteralPath $temporary -Destination $target
    if ($created.Count -gt 0) { Write-Host ("Generated: " + ($created -join ' ')) }
}
Set-OwnerOnly $target

if ($Developer) {
    Write-Host "Done (development): only the setup client's secret is managed here. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d"
    exit 0
}

if ($haveEnv -and (Get-Existing 'COMPOSE_PROFILES') -eq '') {
    Write-Host ("Left as they are: SONSTELLATION_ENVIRONMENT and COMPOSE_PROFILES. An existing .env is never switched to a self-hosted install; without`n" +
        "COMPOSE_PROFILES=app,worker Compose starts only PostgreSQL, Keycloak and telemetry (a development stack). To run the API, web tier and worker`n" +
        "in containers too, set SONSTELLATION_ENVIRONMENT=Production and COMPOSE_PROFILES=app,worker yourself (docs/install.md).")
}

# The key-ring certificate, with the password that is in .env.
$password = Get-Existing 'DataProtection__CertificatePassword'
if ($password -eq '') { $password = $fill['DataProtection__CertificatePassword'] }
if (Test-Path -LiteralPath $pfx) {
    Write-Host 'Keeping the existing key-ring certificate infra/secrets/data-protection.pfx.'
} else {
    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    try {
        $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest('CN=Sonstellation Data Protection', $rsa,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $now = [DateTimeOffset]::UtcNow
        $certificate = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddYears(10))
        try {
            $bytes = $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password)
            [System.IO.File]::WriteAllBytes($pfx, $bytes)
        } finally { $certificate.Dispose() }
    } catch {
        Stop-WithMessage "The key-ring certificate could not be created in infra/secrets: $($_.Exception.Message)"
    } finally { $rsa.Dispose() }
    Write-Host 'Created the key-ring certificate infra/secrets/data-protection.pfx (RSA 3072, 10 years).'
}
if ($onWindows) {
    # Docker Desktop reads bind mounts as the signed-in user: the certificate can be the owner's alone.
    Set-OwnerOnly $pfx
} else {
    # The containers run as a non-root user with another uid: the folder and the (password-protected) file must be readable by it. The
    # password itself is only in .env (mode 600).
    & chmod 755 $secrets
    & chmod 644 $pfx
}
Write-Host 'Done. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d   (see docs/install.md)'
