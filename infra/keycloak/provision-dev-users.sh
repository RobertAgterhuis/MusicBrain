#!/usr/bin/env bash
# Local development and e2e only (ADR 0004 §7) — never run it on an installation: lets the web client redirect to the Playwright server
# (http://localhost:3100; the realm file every installation imports does not), syncs the realm's registration and language settings, and
# creates or updates three users in the local realm `sonstellation`.
#   E2E_ADMIN_USERNAME (default e2e-admin@example.invalid) with the realm role sonstellation-admin
#   E2E_USER_USERNAME  (default e2e-user@example.invalid)  without any Sonstellation role
#   E2E_LEAVER_USERNAME (default e2e-leaver@example.invalid) without a role, same password as the user; the NFR-06 journey deletes its
#   Sonstellation account on every run (the Keycloak user stays, D-42), so no other journey may use it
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
container="${KEYCLOAK_CONTAINER:-sonstellation-keycloak-1}"

docker exec -i \
  -e KEYCLOAK_ADMIN -e KEYCLOAK_ADMIN_PASSWORD -e E2E_ADMIN_USERNAME -e E2E_ADMIN_PASSWORD -e E2E_USER_USERNAME -e E2E_USER_PASSWORD -e E2E_LEAVER_USERNAME \
  "$container" bash -s <<'INNER'
set -euo pipefail
kc=/opt/keycloak/bin/kcadm.sh
cfg=$(mktemp)
trap 'rm -f "$cfg"' EXIT
# --password reads from the environment variable through bash, not from this script's text; kcadm keeps the token in $cfg only.
$kc config credentials --config "$cfg" --server http://localhost:8080 --realm master --user "$KEYCLOAK_ADMIN" --password "$KEYCLOAK_ADMIN_PASSWORD" >/dev/null

upsert() {
  local username=$1 password=$2 role=$3 id
  id=$($kc get users --config "$cfg" -r sonstellation -q exact=true -q "email=$username" --fields id --format csv --noquotes | head -1)
  if [ -z "$id" ]; then
    id=$($kc create users --config "$cfg" -r sonstellation -i -s "username=$username" -s "email=$username" -s enabled=true       -s emailVerified=true -s firstName=E2E -s lastName=Test)
    echo "created $username"
  else
    echo "exists  $username"
  fi
  $kc set-password --config "$cfg" -r sonstellation --userid "$id" --new-password "$password"
  if [ -n "$role" ]; then
    $kc add-roles --config "$cfg" -r sonstellation --uid "$id" --rolename "$role"
  fi
}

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

# D-36: invite only while Sonstellation is not public; the admin creates accounts (Keycloak admin console or this script). Login pages en/nl (D-06).
$kc update realms/sonstellation --config "$cfg" -s registrationAllowed=false -s internationalizationEnabled=true -s 'supportedLocales=["en","nl"]' -s defaultLocale=en
echo "updated realm: registration off, login pages en/nl"

upsert "$E2E_ADMIN_USERNAME" "$E2E_ADMIN_PASSWORD" sonstellation-admin
upsert "$E2E_USER_USERNAME" "$E2E_USER_PASSWORD" ""
upsert "$E2E_LEAVER_USERNAME" "$E2E_USER_PASSWORD" ""
INNER
