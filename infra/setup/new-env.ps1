<#
.SYNOPSIS
  Self-hosted install (D-49, docs/install.md): writes .env in the repository root from .env.example with fresh random secrets, and the Data
  Protection key-ring certificate (ADR 0009 §4) to infra/secrets/data-protection.pfx (RSA 3072, valid 10 years).
.DESCRIPTION
  Idempotent: a value already in .env is never changed, an existing certificate is never replaced. No secret is printed or passed on a command
  line. Works in Windows PowerShell 5.1 and PowerShell 7. Twin of infra/setup/new-env.sh.
.EXAMPLE
  pwsh -File infra/setup/new-env.ps1
#>
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$example = Join-Path $root '.env.example'
$target = Join-Path $root '.env'
$secrets = Join-Path $root 'infra\secrets'
$pfx = Join-Path $secrets 'data-protection.pfx'
if (-not (Test-Path $example)) { throw "Not found: $example" }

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

# Generated when empty; the other keys take .env.example's value. Names only, never values.
$generated = @('POSTGRES_PASSWORD', 'KEYCLOAK_ADMIN_PASSWORD', 'KEYCLOAK_DB_PASSWORD', 'SONSTELLATION_SETUP_CLIENT_SECRET', 'AUTH_SECRET', 'AUTH_KEYCLOAK_SECRET',
    'Narration__ClientBucketKey', 'DataProtection__CertificatePassword', 'E2E_ADMIN_PASSWORD')
# Self-hosted defaults for keys .env.example leaves empty for developers.
$defaults = @{
    POSTGRES_USER = 'sonstellation'; POSTGRES_DB = 'sonstellation'; KEYCLOAK_ADMIN = 'sonstellation-bootstrap'; KEYCLOAK_PORT = '8081'
    AUTH_KEYCLOAK_ID = 'sonstellation-web'; SONSTELLATION_ENVIRONMENT = 'Production'; COMPOSE_PROFILES = 'app,worker'
}

$existing = [ordered]@{}
if (Test-Path $target) {
    Write-Host 'Keeping every value already in .env; only empty or missing ones are filled in.'
    foreach ($line in [System.IO.File]::ReadAllLines($target)) {
        if ($line -eq '' -or $line.StartsWith('#') -or -not $line.Contains('=')) { continue }
        $i = $line.IndexOf('=')
        $existing[$line.Substring(0, $i)] = $line.Substring($i + 1)
    }
}

$out = New-Object System.Collections.Generic.List[string]
$written = @{}
$created = New-Object System.Collections.Generic.List[string]
foreach ($line in [System.IO.File]::ReadAllLines($example)) {
    if ($line -eq '' -or $line.StartsWith('#') -or -not $line.Contains('=')) { $out.Add($line); continue }
    $i = $line.IndexOf('=')
    $key = $line.Substring(0, $i)
    $value = $line.Substring($i + 1)
    if ($existing.Contains($key) -and $existing[$key] -ne '') { $value = $existing[$key] }
    elseif ($generated -contains $key) { $value = New-RandomSecret; $created.Add($key) }
    elseif ($value -eq '' -and $defaults.ContainsKey($key)) { $value = $defaults[$key] }
    $out.Add("$key=$value")
    $written[$key] = $true
}
# Keys the user added that .env.example does not know stay as they are.
foreach ($key in $existing.Keys) { if (-not $written.ContainsKey($key)) { $out.Add("$key=$($existing[$key])") } }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$temporary = "$target.new"
[System.IO.File]::WriteAllText($temporary, (($out -join "`n") + "`n"), $utf8)
Move-Item -Force $temporary $target
if ($created.Count -gt 0) { Write-Host ("Generated: " + ($created -join ' ')) }

$passwordLine = [System.IO.File]::ReadAllLines($target) | Where-Object { $_.StartsWith('DataProtection__CertificatePassword=') } | Select-Object -First 1
$password = $passwordLine.Substring('DataProtection__CertificatePassword='.Length)
New-Item -ItemType Directory -Force -Path $secrets | Out-Null
if (Test-Path $pfx) {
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
    } finally { $rsa.Dispose() }
    Write-Host 'Created the key-ring certificate infra/secrets/data-protection.pfx (RSA 3072, 10 years).'
}
Write-Host 'Done. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d   (see docs/install.md)'
