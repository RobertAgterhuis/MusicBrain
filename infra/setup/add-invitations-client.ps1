<#
.SYNOPSIS
  Upgrading an installation from before slice 4.9 (D-60, ADR 0021, docs/install.md "Upgrading"): adds the client
  sonstellation-invitations to a realm that already exists, with the secret SONSTELLATION_INVITATIONS_CLIENT_SECRET from .env.
.DESCRIPTION
  Keycloak imports the realm file only once, so an existing realm does not get the client by itself. This goes through the Keycloak
  bootstrap admin (KEYCLOAK_ADMIN in .env). The stack must be running. No secret is printed or put on a command line: the values travel
  as environment variables of this process into the Keycloak container. Idempotent. Twin of infra/setup/add-invitations-client.sh.
.EXAMPLE
  pwsh -File infra/setup/add-invitations-client.ps1
#>
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$envFile = Join-Path $root '.env'
if (-not (Test-Path $envFile)) { throw "No .env in ${root}: run infra/setup/new-env.ps1 first." }
$keys = @('KEYCLOAK_ADMIN', 'KEYCLOAK_ADMIN_PASSWORD', 'SONSTELLATION_INVITATIONS_CLIENT_SECRET')
foreach ($line in [System.IO.File]::ReadAllLines($envFile)) {
    if ($line -eq '' -or $line.StartsWith('#') -or -not $line.Contains('=')) { continue }
    $i = $line.IndexOf('=')
    $key = $line.Substring(0, $i)
    if ($key -in $keys) { [Environment]::SetEnvironmentVariable($key, $line.Substring($i + 1), 'Process') }
}
foreach ($key in $keys) {
    if ([string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($key, 'Process'))) {
        throw "$key is not set in .env. Run infra/setup/new-env.ps1 (or -Developer in a development checkout) first."
    }
}
# The inner script goes in on standard input with Unix line endings (bash in the container).
$inner = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'add-invitations-client-inner.sh')).Replace("`r`n", "`n")
# PowerShell ends what it pipes to a program with its own line ending (CRLF on Windows). Bash would run that carriage return as a command
# after the work is done and answer 127; ending on a comment makes it part of the comment.
if (-not $inner.EndsWith("`n")) { $inner += "`n" }
$inner += '# end'
$inner | docker compose -f (Join-Path $root 'infra\docker-compose.yml') --env-file $envFile exec -T `
    -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e SONSTELLATION_INVITATIONS_CLIENT_SECRET keycloak bash -s
if ($LASTEXITCODE -ne 0) { throw "Keycloak refused (exit $LASTEXITCODE). Is the stack running? docker compose ... ps" }
