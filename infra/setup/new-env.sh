#!/usr/bin/env bash
# Self-hosted install (D-49, docs/install.md): writes .env in the repository root from .env.example with fresh random secrets, and the Data
# Protection key-ring certificate (ADR 0009 §4) to infra/secrets/data-protection.pfx (RSA 3072, valid 10 years).
#
#   bash infra/setup/new-env.sh          a new installation, or new keys for an existing one
#   bash infra/setup/new-env.sh --dev    a development checkout: only what Compose cannot start without (the setup client's secret)
#
# Without .env: the whole file, with SONSTELLATION_ENVIRONMENT=Production and COMPOSE_PROFILES=app,worker (the self-hosted stack).
# With .env: nothing in it is changed. A copy is kept first (.env.backup-<date>-<time>); every line stays byte for byte, a key with an
# empty value is filled where it stands, keys that are missing are added at the end. SONSTELLATION_ENVIRONMENT and COMPOSE_PROFILES are
# never set in an existing .env: that would turn a developer's stack into a self-hosted one at the next "up" (ADR 0018 "Review of 4.2").
# Idempotent: a second run changes nothing; an existing certificate is never replaced. No secret is printed or passed on a command line
# (openssl reads the certificate password from the environment). PowerShell twin: infra/setup/new-env.ps1 (same behaviour, same tests:
# frontend/test/new-env.test.ts).
set -euo pipefail
umask 077
if [ "${BASH_VERSINFO[0]}" -lt 4 ]; then echo "Needs bash 4 or later (macOS: brew install bash), or use infra/setup/new-env.ps1 with PowerShell." >&2; exit 1; fi

fail() { echo "$1" >&2; exit 1; }

dev=0
for arg in "$@"; do
  case "$arg" in
    --dev|--developer) dev=1 ;;
    *) fail "Unknown option: $arg. Usage: bash infra/setup/new-env.sh [--dev]" ;;
  esac
done

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
example="$root/.env.example"
target="$root/.env"
secrets="$root/infra/secrets"
pfx="$secrets/data-protection.pfx"
windows=0
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) windows=1 ;; esac

command -v openssl >/dev/null || fail "openssl is needed for the random secrets and the key-ring certificate (Git for Windows and most Linux and macOS systems have it)."
[ -f "$example" ] || fail "Not found: $example"

# Only the owner may read the file: mode 600, and on Windows (where that means nothing) an access list with the owner alone.
private() {
  chmod 600 "$1"
  if [ "$windows" = 1 ] && command -v icacls >/dev/null && [ -n "${USERNAME:-}" ]; then
    local account="$USERNAME"
    if [ -n "${USERDOMAIN:-}" ]; then account="$USERDOMAIN\\$USERNAME"; fi
    MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' icacls "$(cygpath -w "$1")" /inheritance:r /grant:r "$account:(F)" >/dev/null \
      || fail "Could not restrict access to $1 to your own account (icacls)."
  fi
}

# 48 letters and digits (about 285 bits): no character that .env or Compose would interpret. openssl's CSPRNG, filtered (dropping +/= keeps
# the rest uniform).
random_secret() {
  local s=""
  while [ "${#s}" -lt 48 ]; do s+="$(openssl rand -base64 48 | LC_ALL=C tr -dc 'A-Za-z0-9')"; done
  printf '%s' "${s:0:48}"
}

# Generated when empty or missing. Names only, never values.
generated=" POSTGRES_PASSWORD KEYCLOAK_ADMIN_PASSWORD KEYCLOAK_DB_PASSWORD SONSTELLATION_SETUP_CLIENT_SECRET SONSTELLATION_INVITATIONS_CLIENT_SECRET AUTH_SECRET AUTH_KEYCLOAK_SECRET DataProtection__CertificatePassword E2E_ADMIN_PASSWORD "
# All the developer switch adds: Compose refuses to start Keycloak without them.
developer=" SONSTELLATION_SETUP_CLIENT_SECRET SONSTELLATION_INVITATIONS_CLIENT_SECRET "
# What makes a stack self-hosted: only ever written to a new .env.
self_hosted=" SONSTELLATION_ENVIRONMENT COMPOSE_PROFILES "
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

# The key of an assignment line (text before the first "="), or nothing for a blank line, a comment or a line without "=".
# A trailing carriage return (a file saved with Windows line endings) is not part of the line.
key_of() {
  local line="${1%$'\r'}"
  case "$line" in
    ''|\#*) ;;
    *=*) printf '%s' "${line%%=*}" ;;
  esac
}

have_env=0
eol=$'\n'
declare -A existing=()
if [ -f "$target" ]; then
  have_env=1
  while IFS= read -r line || [ -n "$line" ]; do
    # Windows line endings anywhere: what this run adds gets them too (read here, not with grep — Git Bash's grep drops them).
    if [ "${line%$'\r'}" != "$line" ]; then eol=$'\r\n'; fi
    key="$(key_of "$line")"
    [ -n "$key" ] || continue
    line="${line%$'\r'}"
    existing["$key"]="${line#*=}"
  done < "$target"
fi

# Refuse before anything is written (C-L2).
if [ "$dev" = 0 ]; then
  if [ -f "$pfx" ] && [ -z "${existing[DataProtection__CertificatePassword]:-}" ]; then
    fail "infra/secrets/data-protection.pfx exists, but .env has no DataProtection__CertificatePassword for it: a new password would not open it, and the API would not start.
Restore .env from your backup (it holds the password). Only if this installation stores no keys for external services yet (nothing was entered on the setup or admin screen), you may instead remove infra/secrets/data-protection.pfx and run this again."
  fi
  if ! mkdir -p "$secrets" 2>/dev/null || ! ( : > "$secrets/.new-env-write-test" ) 2>/dev/null; then
    fail "The folder infra/secrets cannot be created or written ($secrets). Make it a folder you may write to, then run this again; .env was not touched."
  fi
  rm -f "$secrets/.new-env-write-test"
fi

# What this run adds: key -> value, in .env.example's order.
declare -A fill=()
order=()
created=()
while IFS= read -r line || [ -n "$line" ]; do
  key="$(key_of "$line")"
  [ -n "$key" ] || continue
  [ -z "${existing[$key]:-}" ] || continue
  [ -z "${fill[$key]:-}" ] || continue
  if [ "$dev" = 1 ] && [[ "$developer" != *" $key "* ]]; then continue; fi
  line="${line%$'\r'}"
  if [[ "$generated" == *" $key "* ]]; then
    value="$(random_secret)"
    created+=("$key")
  elif [ "$have_env" = 1 ] && [[ "$self_hosted" == *" $key "* ]]; then
    continue
  else
    value="${line#*=}"
    if [ -z "$value" ]; then value="$(default_for "$key")"; fi
  fi
  [ -n "$value" ] || continue
  fill["$key"]="$value"
  order+=("$key")
done < "$example"

out="$(mktemp "$root/.env.new.XXXXXX")"
trap 'rm -f "$out"' EXIT
changed=1
if [ "$have_env" = 0 ]; then
  # A new file: .env.example's lines, with the values of this run.
  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    key="$(key_of "$line")"
    if [ -n "$key" ] && [ -n "${fill[$key]:-}" ]; then line="$key=${fill[$key]}"; fi
    printf '%s\n' "$line" >>"$out"
  done < "$example"
elif [ "${#order[@]}" -eq 0 ]; then
  changed=0
  echo "Nothing to add: .env has every value this version needs. It was not changed."
else
  backup="$target.backup-$(date +%Y%m%d-%H%M%S)"
  cp "$target" "$backup"
  private "$backup"
  echo "Kept a copy of .env as $(basename "$backup")."
  # Every line as it is; an empty value this run fills is filled where it stands; the rest is added at the end.
  declare -A placed=()
  while IFS= read -r line || [ -n "$line" ]; do
    bare="${line%$'\r'}"
    key="$(key_of "$line")"
    if [ -n "$key" ] && [ "$bare" = "$key=" ] && [ -n "${fill[$key]:-}" ] && [ -z "${placed[$key]:-}" ]; then
      printf '%s%s' "$key=${fill[$key]}" "$eol" >>"$out"
      placed["$key"]=1
    else
      printf '%s\n' "$line" >>"$out"
    fi
  done < "$target"
  header=0
  for key in "${order[@]}"; do
    [ -z "${placed[$key]:-}" ] || continue
    if [ "$header" = 0 ]; then
      printf '%s%s' "# Added by infra/setup/new-env on $(date +%Y-%m-%d)" "$eol" >>"$out"
      header=1
    fi
    printf '%s%s' "$key=${fill[$key]}" "$eol" >>"$out"
  done
fi

if [ "$changed" = 1 ]; then
  mv "$out" "$target"
  trap - EXIT
  if [ "${#created[@]}" -gt 0 ]; then echo "Generated: ${created[*]}"; fi
else
  rm -f "$out"
  trap - EXIT
fi
private "$target"

if [ "$dev" = 1 ]; then
  echo "Done (development): only the setup client's secret is managed here. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d"
  exit 0
fi

if [ "$have_env" = 1 ] && [ -z "${existing[COMPOSE_PROFILES]:-}" ]; then
  echo "Left as they are: SONSTELLATION_ENVIRONMENT and COMPOSE_PROFILES. An existing .env is never switched to a self-hosted install; without
COMPOSE_PROFILES=app,worker Compose starts only PostgreSQL, Keycloak and telemetry (a development stack). To run the API, web tier and worker
in containers too, set SONSTELLATION_ENVIRONMENT=Production and COMPOSE_PROFILES=app,worker yourself (docs/install.md)."
fi

# The key-ring certificate, with the password that is in .env (handed to openssl in its environment only).
password="${existing[DataProtection__CertificatePassword]:-${fill[DataProtection__CertificatePassword]:-}}"
if [ -f "$pfx" ]; then
  echo "Keeping the existing key-ring certificate infra/secrets/data-protection.pfx."
else
  work="$(mktemp -d)"
  trap 'rm -rf "$work"' EXIT
  # openssl's own messages are shown when it fails (they never hold the password). Relative file names inside the work folder: Git Bash on
  # Windows must not rewrite "/CN=…" as a path (MSYS_NO_PATHCONV), and with that set it cannot translate absolute paths either.
  if ! (cd "$work" && MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:3072 -nodes -sha256 -days 3650 -subj "/CN=Sonstellation Data Protection" \
    -keyout key.pem -out cert.pem 2>openssl.log); then
    cat "$work/openssl.log" >&2
    fail "openssl could not create the key-ring certificate (its message is above)."
  fi
  if ! (cd "$work" && SONST_PFX_PASSWORD="$password" openssl pkcs12 -export -inkey key.pem -in cert.pem -out data-protection.pfx \
    -name "Sonstellation Data Protection" -passout env:SONST_PFX_PASSWORD 2>openssl.log); then
    cat "$work/openssl.log" >&2
    fail "openssl could not write the key-ring certificate (its message is above)."
  fi
  mv "$work/data-protection.pfx" "$pfx" || fail "The certificate could not be written to infra/secrets ($pfx)."
  rm -rf "$work"
  trap - EXIT
  echo "Created the key-ring certificate infra/secrets/data-protection.pfx (RSA 3072, 10 years)."
fi
if [ "$windows" = 1 ]; then
  # Docker Desktop reads bind mounts as the signed-in user: the certificate can be the owner's alone.
  private "$pfx"
else
  # The containers run as a non-root user with another uid: the folder and the (password-protected) file must be readable by it. The
  # password itself is only in .env (mode 600).
  chmod 755 "$secrets"
  chmod 644 "$pfx"
fi
echo "Done. Next: docker compose -f infra/docker-compose.yml --env-file .env up -d   (see docs/install.md)"
