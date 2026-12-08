# Runs inside the Keycloak container (piped in by add-invitations-client.sh / .ps1; not meant to be run directly). For a realm that was
# imported before slice 4.9 (D-60, ADR 0021): creates the client sonstellation-invitations as realm-sonstellation.json defines it — a
# confidential service-account client without any browser or password flow — sets its secret to SONSTELLATION_INVITATIONS_CLIENT_SECRET,
# and gives its service account the role manage-users of realm-management and nothing else. Idempotent: an existing client keeps its
# settings and gets the secret from .env again.
# Credentials arrive as environment variables and never appear on a command line, not even inside the container: kcadm reads the
# administrator's password from KC_CLI_PASSWORD and the client's secret from standard input. kcadm keeps its token in a temporary file only.
set -euo pipefail
kc=/opt/keycloak/bin/kcadm.sh
cfg=$(mktemp)
trap 'rm -f "$cfg"' EXIT
KC_CLI_PASSWORD="$KEYCLOAK_ADMIN_PASSWORD" $kc config credentials --config "$cfg" --server http://localhost:8080 --realm master --user "$KEYCLOAK_ADMIN" >/dev/null 2>&1 \
  || { echo "Keycloak refused the bootstrap administrator (KEYCLOAK_ADMIN / KEYCLOAK_ADMIN_PASSWORD in .env)." >&2; exit 1; }
case "$SONSTELLATION_INVITATIONS_CLIENT_SECRET" in
  *'"'* | *'\'*) echo "SONSTELLATION_INVITATIONS_CLIENT_SECRET holds a quote or a backslash; generate it with infra/setup/new-env." >&2; exit 1 ;;
esac
client_id=sonstellation-invitations
id=$($kc get clients --config "$cfg" -r sonstellation -q "clientId=$client_id" --fields id --format csv --noquotes | head -1)
if [ -z "$id" ]; then
  printf '{"clientId":"%s","name":"Sonstellation invitations (worker)","description":"Lasting (D-60, ADR 0021): the worker creates the sign-in account of somebody an administrator invited. May manage this realm users and nothing else.","enabled":true,"protocol":"openid-connect","publicClient":false,"clientAuthenticatorType":"client-secret","secret":"%s","standardFlowEnabled":false,"implicitFlowEnabled":false,"directAccessGrantsEnabled":false,"serviceAccountsEnabled":true,"fullScopeAllowed":false,"redirectUris":[],"webOrigins":[],"defaultClientScopes":["basic","roles","kc-admin-api","service_account"],"optionalClientScopes":[]}' \
    "$client_id" "$SONSTELLATION_INVITATIONS_CLIENT_SECRET" | $kc create clients --config "$cfg" -r sonstellation -f - >/dev/null
  id=$($kc get clients --config "$cfg" -r sonstellation -q "clientId=$client_id" --fields id --format csv --noquotes | head -1)
  [ -n "$id" ] || { echo "The client $client_id could not be created." >&2; exit 1; }
  echo "Created the client $client_id."
else
  printf '{"secret":"%s"}' "$SONSTELLATION_INVITATIONS_CLIENT_SECRET" | $kc update "clients/$id" --config "$cfg" -r sonstellation -f - >/dev/null
  echo "The client $client_id exists; its secret is the one in .env again."
fi
# The role in the client's scope (fullScopeAllowed is off, so a token carries only what is mapped) and on its service account.
management=$($kc get clients --config "$cfg" -r sonstellation -q clientId=realm-management --fields id --format csv --noquotes | head -1)
[ -n "$management" ] || { echo "The realm has no realm-management client." >&2; exit 1; }
role=$($kc get "clients/$management/roles/manage-users" --config "$cfg" -r sonstellation --fields id --format csv --noquotes | head -1)
[ -n "$role" ] || { echo "The realm has no role manage-users." >&2; exit 1; }
printf '[{"id":"%s","name":"manage-users"}]' "$role" | $kc create "clients/$id/scope-mappings/clients/$management" --config "$cfg" -r sonstellation -f - >/dev/null
$kc add-roles --config "$cfg" -r sonstellation --uusername "service-account-$client_id" --cclientid realm-management --rolename manage-users
echo "Its service account may manage this realm's users and nothing else. Restart the worker so it reads the secret: docker compose ... up -d worker"
