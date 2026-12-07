#!/usr/bin/env bash
# Break-glass administrator (D-51, docs/install.md "Locked out"): creates or resets e2e-admin@example.invalid with the realm role
# sonstellation-admin and the password E2E_ADMIN_PASSWORD from .env, through the Keycloak bootstrap admin (KEYCLOAK_ADMIN in .env).
# The stack must be running. No secret is printed or put on a command line.  Usage: bash infra/setup/break-glass.sh
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
[ -f "$root/.env" ] || { echo "No .env in $root: run infra/setup/new-env.sh first." >&2; exit 1; }
while IFS= read -r line || [ -n "$line" ]; do
  case "$line" in ''|\#*) continue ;; esac
  case "${line%%=*}" in KEYCLOAK_ADMIN|KEYCLOAK_ADMIN_PASSWORD|E2E_ADMIN_PASSWORD) export "${line%%=*}=${line#*=}" ;; esac
done < "$root/.env"
: "${KEYCLOAK_ADMIN:?KEYCLOAK_ADMIN is not set in .env}"
: "${KEYCLOAK_ADMIN_PASSWORD:?KEYCLOAK_ADMIN_PASSWORD is not set in .env}"
: "${E2E_ADMIN_PASSWORD:?E2E_ADMIN_PASSWORD is not set in .env}"
export BREAK_GLASS_USERNAME="${BREAK_GLASS_USERNAME:-e2e-admin@example.invalid}"
docker compose -f "$root/infra/docker-compose.yml" --env-file "$root/.env" exec -T \
  -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e E2E_ADMIN_PASSWORD -e BREAK_GLASS_USERNAME \
  keycloak bash -s < "$root/infra/setup/break-glass-inner.sh"
