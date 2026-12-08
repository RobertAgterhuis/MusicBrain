#!/usr/bin/env bash
# Local development and e2e only (ADR 0004 §7) — never run it on an installation: lets the web client redirect to the Playwright server
# (http://localhost:3100; the realm file every installation imports does not), syncs the realm's registration and language settings, and
# creates or updates five users in the local realm `sonstellation`. Since slice 4.9 (D-60, ADR 0021) signing in gives no access by
# itself: the installation's user list does. So the script then puts the accounts on that list with their role — through the developer
# command `Sonstellation.Ingest list-user` (Development only), never by editing a table.
#   E2E_ADMIN_USERNAME (default e2e-admin@example.invalid) with the realm role sonstellation-admin: the break-glass administrator,
#   who needs no entry on the list
#   E2E_USER_USERNAME  (default e2e-user@example.invalid)  on the list as User
#   E2E_DATA_USERNAME  (default e2e-data@example.invalid)  on the list as Data manager
#   E2E_LEAVER_USERNAME (default e2e-leaver@example.invalid) on the list as User; the NFR-06 journey deletes its Sonstellation account
#   — and with it its entry — on every run (the Keycloak user stays, D-42), so no other journey may use it; run this script again to
#   put it back
#   E2E_STRANGER_USERNAME (default e2e-stranger@example.invalid) NOT on the list: the account that can sign in and gets "no access"
# Everybody but the administrator has the password E2E_USER_PASSWORD.
# The list step needs dotnet and ConnectionStrings__Sonstellation from .env, and migrated schemas (it migrates like every Ingest
# command). SKIP_USER_LIST=1 leaves it out and prints the commands instead.
# The realm uses the e-mail address as user name (registrationEmailAsUsername). Passwords come from the environment (E2E_ADMIN_PASSWORD, E2E_USER_PASSWORD, KEYCLOAK_ADMIN_PASSWORD; load .env first) and are passed
# to the container as environment variables, never as command-line arguments. Idempotent: run it as often as you like.
set -euo pipefail

: "${KEYCLOAK_ADMIN:?load .env first}"
: "${KEYCLOAK_ADMIN_PASSWORD:?load .env first}"
: "${E2E_ADMIN_PASSWORD:?set E2E_ADMIN_PASSWORD in .env}"
: "${E2E_USER_PASSWORD:?set E2E_USER_PASSWORD in .env}"
export E2E_ADMIN_USERNAME="${E2E_ADMIN_USERNAME:-e2e-admin@example.invalid}"
export E2E_USER_USERNAME="${E2E_USER_USERNAME:-e2e-user@example.invalid}"
export E2E_LEAVER_USERNAME="${E2E_LEAVER_USERNAME:-e2e-leaver@example.invalid}"
export E2E_DATA_USERNAME="${E2E_DATA_USERNAME:-e2e-data@example.invalid}"
export E2E_STRANGER_USERNAME="${E2E_STRANGER_USERNAME:-e2e-stranger@example.invalid}"
container="${KEYCLOAK_CONTAINER:-sonstellation-keycloak-1}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

# The container's last lines name who belongs on the user list: "list-entry <role> <address> <account id>".
output=$(docker exec -i \
  -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e E2E_ADMIN_USERNAME -e E2E_ADMIN_PASSWORD -e E2E_USER_USERNAME -e E2E_USER_PASSWORD -e E2E_LEAVER_USERNAME \
  -e E2E_DATA_USERNAME -e E2E_STRANGER_USERNAME -e ENABLE_PERF_TOKENS \
  "$container" bash -s <<'INNER'
set -euo pipefail
kc=/opt/keycloak/bin/kcadm.sh
cfg=$(mktemp)
trap 'rm -f "$cfg"' EXIT
# No password ever becomes a command-line argument (the container's process list shows those): kcadm takes the administrator's from
# KC_CLI_PASSWORD and a user's from standard input. kcadm keeps its token in $cfg only.
KC_CLI_PASSWORD="$KEYCLOAK_ADMIN_PASSWORD" $kc config credentials --config "$cfg" --server http://localhost:8080 --realm master --user "$KEYCLOAK_ADMIN" >/dev/null

upsert() {
  local username=$1 password=$2 role=$3 id
  id=$($kc get users --config "$cfg" -r sonstellation -q exact=true -q "email=$username" --fields id --format csv --noquotes | head -1)
  if [ -z "$id" ]; then
    id=$($kc create users --config "$cfg" -r sonstellation -i -s "username=$username" -s "email=$username" -s enabled=true       -s emailVerified=true -s firstName=E2E -s lastName=Test)
    echo "created $username"
  else
    echo "exists  $username"
  fi
  case "$password" in
    *'"'* | *'\'*) echo "the password for $username holds a quote or a backslash; choose one without" >&2; exit 1 ;;
  esac
  printf '{"type":"password","temporary":false,"value":"%s"}' "$password" \
    | $kc update "users/$id/reset-password" --config "$cfg" -r sonstellation -f - >/dev/null
  if [ -n "$role" ]; then
    $kc add-roles --config "$cfg" -r sonstellation --uid "$id" --rolename "$role"
  fi
  # Slice 4.9: who goes on the installation's user list, for the step outside the container.
  if [ -n "${4:-}" ]; then
    list_entries="$list_entries
list-entry $4 $username $id"
  fi
}
list_entries=""

# The Playwright server of the end-to-end tests runs on port 3100. Only a developer's realm accepts it: realm-sonstellation.json, which
# every installation imports, names the installation's own address (SONSTELLATION_PUBLIC_URL) and nothing else. So it is added here, to
# whatever the client already allows, and only when it is not there yet (run this as often as you like; nothing is duplicated or removed).
e2e_origin="http://localhost:3100"
client=$($kc get clients --config "$cfg" -r sonstellation -q clientId=sonstellation-web --fields id --format csv --noquotes | head -1)
[ -n "$client" ] || { echo "client sonstellation-web not found in realm sonstellation" >&2; exit 1; }

# The values of one field of the client, one per line.
values() {
  $kc get "clients/$client" --config "$cfg" -r sonstellation --fields "$1" --format csv --noquotes | tr ',' '\n' | sed '/^$/d'
}

# Lines on stdin as a JSON array of strings. A value with a quote or a backslash is refused instead of written wrongly.
json_list() {
  local out="" line
  while IFS= read -r line; do
    case "$line" in *'"'* | *'\'*) echo "refusing a value with a quote or backslash" >&2; return 1 ;; esac
    out="$out${out:+,}\"$line\""
  done
  printf '[%s]' "$out"
}

add_to_list() {
  local field=$1 value=$2 list
  if values "$field" | grep -qxF -- "$value"; then
    echo "kept    sonstellation-web $field: $value"
    return
  fi
  list=$({ values "$field"; printf '%s\n' "$value"; } | json_list)
  $kc update "clients/$client" --config "$cfg" -r sonstellation -s "$field=$list"
  echo "added   sonstellation-web $field: $value"
}

# post.logout.redirect.uris is one attribute, its values separated by "##".
add_post_logout() {
  local value=$1 current
  current=$($kc get "clients/$client" --config "$cfg" -r sonstellation --fields 'attributes(post.logout.redirect.uris)' --format csv --noquotes | head -1)
  case "##$current##" in
    *"##$value##"*)
      echo "kept    sonstellation-web post-logout redirect: $value"
      return
      ;;
  esac
  $kc update "clients/$client" --config "$cfg" -r sonstellation -s "attributes.\"post.logout.redirect.uris\"=${current:+$current##}$value"
  echo "added   sonstellation-web post-logout redirect: $value"
}

add_to_list redirectUris "$e2e_origin/api/auth/callback/keycloak"
add_to_list webOrigins "$e2e_origin"
add_post_logout "$e2e_origin/*"

# Load tests (perf/k6/token.sh) need an access token without a browser. Only on request, and only ever in a developer's realm: the
# password grant on the web client.
if [ "${ENABLE_PERF_TOKENS:-}" = 1 ]; then
  $kc update "clients/$client" --config "$cfg" -r sonstellation -s directAccessGrantsEnabled=true
  echo "updated sonstellation-web: password grant on, for perf/k6/token.sh"
fi

# D-36: invite only while Sonstellation is not public; the admin creates accounts (Keycloak admin console or this script). Login pages en/nl (D-06).
$kc update realms/sonstellation --config "$cfg" -s registrationAllowed=false -s internationalizationEnabled=true -s 'supportedLocales=["en","nl"]' -s defaultLocale=en
echo "updated realm: registration off, login pages en/nl"

upsert "$E2E_ADMIN_USERNAME" "$E2E_ADMIN_PASSWORD" sonstellation-admin
upsert "$E2E_USER_USERNAME" "$E2E_USER_PASSWORD" "" user
upsert "$E2E_LEAVER_USERNAME" "$E2E_USER_PASSWORD" "" user
upsert "$E2E_DATA_USERNAME" "$E2E_USER_PASSWORD" "" data-manager
upsert "$E2E_STRANGER_USERNAME" "$E2E_USER_PASSWORD" ""
printf '%s\n' "$list_entries"
INNER
)
printf '%s\n' "$output" | grep -v -e '^list-entry ' -e '^$' || true

# The invitations client (D-60): a realm imported before slice 4.9 does not have it. Added here when .env holds its secret, so a
# developer stack can invite people and the journeys can find an account by its address (frontend/e2e/user-list.ts). Idempotent.
if [ -n "${SONSTELLATION_INVITATIONS_CLIENT_SECRET:-}" ]; then
  docker exec -i -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e SONSTELLATION_INVITATIONS_CLIENT_SECRET "$container" bash -s \
    < "$root/infra/setup/add-invitations-client-inner.sh"
else
  echo "no invitations client: SONSTELLATION_INVITATIONS_CLIENT_SECRET is not set (infra/setup/new-env.sh --dev adds it)"
fi

# The user list (slice 4.9). The break-glass administrator and the stranger are deliberately not on it.
printf '%s\n' "$output" | grep '^list-entry ' | while read -r _ role address subject; do
  subject="${subject%$'\r'}"
  if [ "${SKIP_USER_LIST:-}" = 1 ] || [ -z "${ConnectionStrings__Sonstellation:-}" ] || ! command -v dotnet >/dev/null; then
    echo "not listed $address: run  dotnet run --project backend/src/Sonstellation.Ingest -c Release --no-launch-profile -- list-user $address $role --subject $subject"
    continue
  fi
  DOTNET_ENVIRONMENT=Development dotnet run --project "$root/backend/src/Sonstellation.Ingest" -c Release --no-launch-profile -- \
    list-user "$address" "$role" --subject "$subject" </dev/null | grep -F -- "$address" || { echo "could not list $address" >&2; exit 1; }
done
