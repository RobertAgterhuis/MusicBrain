#!/usr/bin/env bash
# Upgrading an installation from before slice 4.9 (D-60, ADR 0021, docs/install.md "Upgrading"): Keycloak imports the realm file only
# once, so a realm that exists does not get the client sonstellation-invitations by itself. This adds it through the Keycloak bootstrap
# admin (KEYCLOAK_ADMIN in .env), with the secret SONSTELLATION_INVITATIONS_CLIENT_SECRET from .env (infra/setup/new-env adds that key).
# The stack must be running. No secret is printed or put on a command line. Idempotent.  Usage: bash infra/setup/add-invitations-client.sh
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
[ -f "$root/.env" ] || { echo "No .env in $root: run infra/setup/new-env.sh first." >&2; exit 1; }
while IFS= read -r line || [ -n "$line" ]; do
  line="${line%$'\r'}"
  case "$line" in ''|\#*) continue ;; esac
  case "${line%%=*}" in KEYCLOAK_ADMIN|KEYCLOAK_ADMIN_PASSWORD|SONSTELLATION_INVITATIONS_CLIENT_SECRET) export "${line%%=*}=${line#*=}" ;; esac
done < "$root/.env"
: "${KEYCLOAK_ADMIN:?KEYCLOAK_ADMIN is not set in .env}"
: "${KEYCLOAK_ADMIN_PASSWORD:?KEYCLOAK_ADMIN_PASSWORD is not set in .env}"
: "${SONSTELLATION_INVITATIONS_CLIENT_SECRET:?SONSTELLATION_INVITATIONS_CLIENT_SECRET is not set in .env: run infra/setup/new-env.sh (or --dev in a development checkout) first}"
docker compose -f "$root/infra/docker-compose.yml" --env-file "$root/.env" exec -T \
  -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e SONSTELLATION_INVITATIONS_CLIENT_SECRET \
  keycloak bash -s < "$root/infra/setup/add-invitations-client-inner.sh"
