# Runs inside the Keycloak container (piped in by break-glass.sh / break-glass.ps1; not meant to be run directly). Creates or resets the
# break-glass administrator: enabled, e-mail verified, the password from E2E_ADMIN_PASSWORD (not temporary), realm role sonstellation-admin.
# Credentials arrive as environment variables and never appear on a command line, not even inside the container: kcadm reads the
# administrator's password from KC_CLI_PASSWORD and the new password from standard input. kcadm keeps its token in a temporary file only.
set -euo pipefail
kc=/opt/keycloak/bin/kcadm.sh
cfg=$(mktemp)
trap 'rm -f "$cfg"' EXIT
KC_CLI_PASSWORD="$KEYCLOAK_ADMIN_PASSWORD" $kc config credentials --config "$cfg" --server http://localhost:8080 --realm master --user "$KEYCLOAK_ADMIN" >/dev/null 2>&1 \
  || { echo "Keycloak refused the bootstrap administrator (KEYCLOAK_ADMIN / KEYCLOAK_ADMIN_PASSWORD in .env)." >&2; exit 1; }
id=$($kc get users --config "$cfg" -r sonstellation -q exact=true -q "username=$BREAK_GLASS_USERNAME" --fields id --format csv --noquotes | head -1)
if [ -z "$id" ]; then
  id=$($kc create users --config "$cfg" -r sonstellation -i -s "username=$BREAK_GLASS_USERNAME" -s "email=$BREAK_GLASS_USERNAME" -s enabled=true -s emailVerified=true)
  echo "Created the break-glass administrator $BREAK_GLASS_USERNAME."
else
  $kc update "users/$id" --config "$cfg" -r sonstellation -s enabled=true -s emailVerified=true
  echo "Reset the break-glass administrator $BREAK_GLASS_USERNAME."
fi
# The password as a JSON string on standard input (backslash and double quote escaped; new-env generates letters and digits only).
escaped=${E2E_ADMIN_PASSWORD//\\/\\\\}
escaped=${escaped//\"/\\\"}
printf '{"type":"password","temporary":false,"value":"%s"}' "$escaped" | $kc update "users/$id/reset-password" --config "$cfg" -r sonstellation -f - >/dev/null
$kc add-roles --config "$cfg" -r sonstellation --uid "$id" --rolename sonstellation-admin
echo "Sign in with it, then disable it again in Keycloak (Users > $BREAK_GLASS_USERNAME > Enabled off) once your own account works."
