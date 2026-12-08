#!/usr/bin/env bash
# Development only: prints an access token of the listed end-to-end user (e2e-user, role User) for the k6 runs — since slice 4.9 the
# API answers nobody without one (ADR 0021). Usage, with .env loaded (set -a; . ./.env; set +a):
#   export API_TOKEN=$(bash perf/k6/token.sh)
# Needs a developer realm that allows the password grant on the web client: run infra/keycloak/provision-dev-users.sh with
# ENABLE_PERF_TOKENS=1 once (the realm file every installation imports does not allow it, and no installation should).
# Nothing secret goes on a command line: curl reads its whole request from standard input. The token lives five minutes.
set -euo pipefail
: "${AUTH_KEYCLOAK_ISSUER:?load .env first}"
: "${AUTH_KEYCLOAK_ID:?load .env first}"
: "${AUTH_KEYCLOAK_SECRET:?load .env first}"
: "${E2E_USER_PASSWORD:?load .env first}"
username="${E2E_USER_USERNAME:-e2e-user@example.invalid}"
for value in "$AUTH_KEYCLOAK_ID" "$AUTH_KEYCLOAK_SECRET" "$E2E_USER_PASSWORD" "$username"; do
  case "$value" in *'"'* | *'\'*) echo "a value holds a quote or a backslash; this script does not escape those" >&2; exit 1 ;; esac
done
response=$(printf 'url = "%s/protocol/openid-connect/token"\nsilent\nshow-error\ndata-urlencode = "grant_type=password"\ndata-urlencode = "scope=openid"\ndata-urlencode = "client_id=%s"\ndata-urlencode = "client_secret=%s"\ndata-urlencode = "username=%s"\ndata-urlencode = "password=%s"\n' \
  "$AUTH_KEYCLOAK_ISSUER" "$AUTH_KEYCLOAK_ID" "$AUTH_KEYCLOAK_SECRET" "$username" "$E2E_USER_PASSWORD" | curl --config -)
token=$(printf '%s' "$response" | sed -n 's/.*"access_token":"\([^"]*\)".*/\1/p')
[ -n "$token" ] || { echo "Keycloak gave no token (is the password grant enabled? ENABLE_PERF_TOKENS=1 infra/keycloak/provision-dev-users.sh)" >&2; exit 1; }
printf '%s' "$token"
