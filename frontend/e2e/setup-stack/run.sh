#!/usr/bin/env bash
# The first-run setup journey (e2e/setup.spec.ts) on a stack of its own: fresh volumes, fixture sources, its own Keycloak, ports 13000
# (web) and 18081 (Keycloak), subnet 172.31.250.0/24. Needs the repository's .env and key-ring certificate (infra/setup/new-env.sh).
# Usage: bash frontend/e2e/setup-stack/run.sh [--keep] [--build]     --keep leaves the stack up afterwards; --build rebuilds the images.
# Environment: HELP_SCREENSHOTS=1 also writes the help screenshots. Never touches another compose project.
#   SETUP_E2E_PROJECT   another compose project name (default sonst-setup-e2e), for a second stack next to this one
#   SETUP_E2E_OVERLAY   an env file applied last, with that stack's own WEB_PORT, KEYCLOAK_PORT, Site__PublicUrl and SONSTELLATION_* subnet
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
keep=0; build=()
for arg in "$@"; do case "$arg" in --keep) keep=1 ;; --build) build=(--build) ;; *) echo "unknown option $arg" >&2; exit 2 ;; esac; done
[ -f "$root/.env" ] || { echo "Run infra/setup/new-env.sh first." >&2; exit 1; }
project="${SETUP_E2E_PROJECT:-sonst-setup-e2e}"
files=("$root/.env" "$root/frontend/e2e/setup-stack/e2e.env")
if [ -n "${SETUP_E2E_OVERLAY:-}" ]; then
  [ -f "$SETUP_E2E_OVERLAY" ] || { echo "SETUP_E2E_OVERLAY is not a file." >&2; exit 2; }
  files+=("$SETUP_E2E_OVERLAY")
fi
compose=(docker compose -p "$project" -f "$root/infra/docker-compose.yml" -f "$root/frontend/e2e/setup-stack/docker-compose.e2e.yml")
for file in "${files[@]}"; do compose+=(--env-file "$file"); done

# Compose lets the shell's environment win over --env-file. A developer's shell often carries another stack's values (POSTGRES_*,
# KEYCLOAK_*, AUTH_*): drop every key the files set, so this stack is built from them alone.
for file in "${files[@]}"; do
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in ''|\#*) continue ;; esac
    unset "${line%%=*}" 2>/dev/null || true
  done < "$file"
done

# The last file that sets a key wins, as for Compose. Only ports are read here; no secret is.
setting() {
  local key="$1" value="" file line
  for file in "${files[@]}"; do
    while IFS= read -r line || [ -n "$line" ]; do
      case "$line" in "$key="*) value="${line#*=}" ;; esac
    done < "$file"
  done
  printf '%s' "${value%$'\r'}"
}
web_port="$(setting WEB_PORT)"
keycloak_port="$(setting KEYCLOAK_PORT)"

"${compose[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
"${compose[@]}" up -d --wait --wait-timeout 600 "${build[@]}"
status=0
(cd "$root/frontend" && SETUP_E2E=1 E2E_BASE_URL="http://localhost:$web_port" SETUP_E2E_KEYCLOAK_URL="http://localhost:$keycloak_port" \
  SETUP_E2E_FIXTURES_CONTAINER="$project-fixtures-1" npx playwright test e2e/setup.spec.ts --workers=1) || status=$?
if [ "$keep" -eq 0 ]; then "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1 || true; fi
exit "$status"
