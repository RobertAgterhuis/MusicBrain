#!/usr/bin/env bash
# Self-hosted install (D-49, docs/install.md): writes .env in the repository root from .env.example with fresh random secrets, and the Data
# Protection key-ring certificate (ADR 0009 §4) to infra/secrets/data-protection.pfx (RSA 3072, valid 10 years).
# Idempotent: a value already in .env is never changed, an existing certificate is never replaced. No secret is printed or passed on a
# command line (openssl reads the certificate password from the environment).
# Usage (from anywhere):  bash infra/setup/new-env.sh        PowerShell twin: infra/setup/new-env.ps1
set -euo pipefail
umask 077
if [ "${BASH_VERSINFO[0]}" -lt 4 ]; then echo "Needs bash 4 or later (macOS: brew install bash), or use infra/setup/new-env.ps1 with PowerShell." >&2; exit 1; fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
example="$root/.env.example"
target="$root/.env"
secrets="$root/infra/secrets"
pfx="$secrets/data-protection.pfx"

command -v openssl >/dev/null || { echo "openssl is needed to create the key-ring certificate (Git for Windows and most Linux and macOS systems have it)." >&2; exit 1; }
[ -f "$example" ] || { echo "Not found: $example" >&2; exit 1; }

# 48 letters and digits (about 285 bits): no character that .env or Compose would interpret. openssl's CSPRNG, filtered (dropping +/= keeps
# the rest uniform).
random_secret() {
  local s=""
  while [ "${#s}" -lt 48 ]; do s+="$(openssl rand -base64 48 | LC_ALL=C tr -dc 'A-Za-z0-9')"; done
  printf '%s' "${s:0:48}"
}

# Generated when empty; the other keys take .env.example's value. Names only, never values.
generated=" POSTGRES_PASSWORD KEYCLOAK_ADMIN_PASSWORD KEYCLOAK_DB_PASSWORD SONSTELLATION_SETUP_CLIENT_SECRET AUTH_SECRET AUTH_KEYCLOAK_SECRET Narration__ClientBucketKey DataProtection__CertificatePassword E2E_ADMIN_PASSWORD "
# Self-hosted defaults for keys .env.example leaves empty for developers.
default_for() {
  case "$1" in
    POSTGRES_USER) echo sonstellation ;;
    POSTGRES_DB) echo sonstellation ;;
    KEYCLOAK_ADMIN) echo sonstellation-bootstrap ;;
    KEYCLOAK_PORT) echo 8081 ;;
    AUTH_KEYCLOAK_ID) echo sonstellation-web ;;
    SONSTELLATION_ENVIRONMENT) echo Production ;;
    COMPOSE_PROFILES) echo app,worker ;;
    *) echo "" ;;
  esac
}

declare -A existing=()
if [ -f "$target" ]; then
  echo "Keeping every value already in .env; only empty or missing ones are filled in."
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in ''|\#*) continue ;; esac
    existing["${line%%=*}"]="${line#*=}"
  done < "$target"
fi

out="$(mktemp "$root/.env.new.XXXXXX")"
trap 'rm -f "$out"' EXIT
declare -A written=()
created=()
while IFS= read -r line || [ -n "$line" ]; do
  case "$line" in
    ''|\#*) printf '%s\n' "$line" >>"$out"; continue ;;
  esac
  key="${line%%=*}"
  value="${line#*=}"
  if [ -n "${existing[$key]:-}" ]; then
    value="${existing[$key]}"
  elif [[ "$generated" == *" $key "* ]]; then
    value="$(random_secret)"
    created+=("$key")
  elif [ -z "$value" ]; then
    value="$(default_for "$key")"
  fi
  printf '%s=%s\n' "$key" "$value" >>"$out"
  written["$key"]=1
done < "$example"

# Keys the user added that .env.example does not know stay as they are.
for key in "${!existing[@]}"; do
  if [ -z "${written[$key]:-}" ]; then printf '%s=%s\n' "$key" "${existing[$key]}" >>"$out"; fi
done

mv "$out" "$target"
trap - EXIT
chmod 600 "$target"
if [ "${#created[@]}" -gt 0 ]; then echo "Generated: ${created[*]}"; fi

# The key-ring certificate, with the password now in .env (read from the file, exported only to openssl's environment).
password="$(grep -E '^DataProtection__CertificatePassword=' "$target" | head -1 | cut -d= -f2-)"
mkdir -p "$secrets"
if [ -f "$pfx" ]; then
  echo "Keeping the existing key-ring certificate infra/secrets/data-protection.pfx."
else
  work="$(mktemp -d)"
  trap 'rm -rf "$work"' EXIT
  # Relative file names inside the work folder: Git Bash on Windows must not rewrite "/CN=…" as a path (MSYS_NO_PATHCONV), and with that
  # set it cannot translate absolute paths either.
  (cd "$work" && MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:3072 -nodes -sha256 -days 3650 -subj "/CN=Sonstellation Data Protection" \
    -keyout key.pem -out cert.pem 2>/dev/null)
  (cd "$work" && SONST_PFX_PASSWORD="$password" openssl pkcs12 -export -inkey key.pem -in cert.pem -out data-protection.pfx \
    -name "Sonstellation Data Protection" -passout env:SONST_PFX_PASSWORD)
  mv "$work/data-protection.pfx" "$pfx"
  rm -rf "$work"
  trap - EXIT
  echo "Created the key-ring certificate infra/secrets/data-protection.pfx (RSA 3072, 10 years)."
fi
# The containers run as a non-root user with another uid: the folder and the (password-protected) file must be readable by it. The password
# itself is only in .env (mode 600).
chmod 755 "$secrets"
chmod 644 "$pfx"
echo "Done. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d   (see docs/install.md)"
