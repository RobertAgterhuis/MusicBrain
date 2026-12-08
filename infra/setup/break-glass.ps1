<#
.SYNOPSIS
  Break-glass administrator (D-51, docs/install.md "Locked out"): creates or resets e2e-admin@example.invalid with the realm role
  sonstellation-admin and the password E2E_ADMIN_PASSWORD from .env, through the Keycloak bootstrap admin (KEYCLOAK_ADMIN in .env).
.DESCRIPTION
  The stack must be running. No secret is printed or put on a command line: the values travel as environment variables of this process
  into the Keycloak container. Twin of infra/setup/break-glass.sh.
.EXAMPLE
  pwsh -File infra/setup/break-glass.ps1
#>
[CmdletBinding()]
param([string]$Username = 'e2e-admin@example.invalid')
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$envFile = Join-Path $root '.env'
if (-not (Test-Path $envFile)) { throw "No .env in ${root}: run infra/setup/new-env.ps1 first." }
foreach ($line in [System.IO.File]::ReadAllLines($envFile)) {
    if ($line -eq '' -or $line.StartsWith('#') -or -not $line.Contains('=')) { continue }
    $i = $line.IndexOf('=')
    $key = $line.Substring(0, $i)
    if ($key -in @('KEYCLOAK_ADMIN', 'KEYCLOAK_ADMIN_PASSWORD', 'E2E_ADMIN_PASSWORD')) {
        [Environment]::SetEnvironmentVariable($key, $line.Substring($i + 1), 'Process')
    }
}
foreach ($key in @('KEYCLOAK_ADMIN', 'KEYCLOAK_ADMIN_PASSWORD', 'E2E_ADMIN_PASSWORD')) {
    if ([string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($key, 'Process'))) { throw "$key is not set in .env." }
}
$env:BREAK_GLASS_USERNAME = $Username
# The inner script goes in on standard input with Unix line endings (bash in the container).
$inner = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'break-glass-inner.sh')).Replace("`r`n", "`n")
# PowerShell ends what it pipes to a program with its own line ending (CRLF on Windows). Bash would run that carriage return as a command
# after the work is done and answer 127; ending on a comment makes it part of the comment.
if (-not $inner.EndsWith("`n")) { $inner += "`n" }
$inner += '# end'
$inner | docker compose -f (Join-Path $root 'infra\docker-compose.yml') --env-file $envFile exec -T `
    -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e E2E_ADMIN_PASSWORD -e BREAK_GLASS_USERNAME keycloak bash -s
if ($LASTEXITCODE -ne 0) { throw "Keycloak refused (exit $LASTEXITCODE). Is the stack running? docker compose ... ps" }
