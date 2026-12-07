#!/usr/bin/env bash
# The first-run setup journey (e2e/setup.spec.ts) on a stack of its own: fresh volumes, fixture sources, its own Keycloak, ports 13000
# (web) and 18081 (Keycloak), subnet 172.31.250.0/24. Needs the repository's .env and key-ring certificate (infra/setup/new-env.sh).
# Usage: bash frontend/e2e/setup-stack/run.sh [--keep] [--build]     --keep leaves the stack up afterwards; --build rebuilds the images.
# Environment: HELP_SCREENSHOTS=1 also writes the help screenshots. Never touches another compose project.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
keep=0; build=()
for arg in "$@"; do case "$arg" in --keep) keep=1 ;; --build) build=(--build) ;; *) echo "unknown option $arg" >&2; exit 2 ;; esac; done
[ -f "$root/.env" ] || { echo "Run infra/setup/new-env.sh first." >&2; exit 1; }
compose=(docker compose -p sonst-setup-e2e -f "$root/infra/docker-compose.yml" -f "$root/frontend/e2e/setup-stack/docker-compose.e2e.yml"
  --env-file "$root/.env" --env-file "$root/frontend/e2e/setup-stack/e2e.env")

# Compose lets the shell's environment win over --env-file. A developer's shell often carries another stack's values (POSTGRES_*,
# KEYCLOAK_*, AUTH_*): drop every key the two files set, so this stack is built from them alone.
for file in "$root/.env" "$root/frontend/e2e/setup-stack/e2e.env"; do
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in ''|\#*) continue ;; esac
    unset "${line%%=*}" 2>/dev/null || true
  done < "$file"
done

"${compose[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
"${compose[@]}" up -d --wait --wait-timeout 600 "${build[@]}"
status=0
(cd "$root/frontend" && SETUP_E2E=1 E2E_BASE_URL=http://localhost:13000 npx playwright test e2e/setup.spec.ts --workers=1) || status=$?
if [ "$keep" -eq 0 ]; then "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1 || true; fi
exit "$status"
