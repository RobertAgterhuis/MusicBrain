# Runs inside the Keycloak container (piped in by break-glass.sh / break-glass.ps1; not meant to be run directly). Creates or resets the
# break-glass administrator: enabled, e-mail verified, the password from E2E_ADMIN_PASSWORD (not temporary), realm role sonstellation-admin.
# Credentials arrive as environment variables, never as arguments of this script; kcadm keeps its token in a temporary file only.
set -euo pipefail
kc=/opt/keycloak/bin/kcadm.sh
cfg=$(mktemp)
trap 'rm -f "$cfg"' EXIT
$kc config credentials --config "$cfg" --server http://localhost:8080 --realm master --user "$KEYCLOAK_ADMIN" --password "$KEYCLOAK_ADMIN_PASSWORD" >/dev/null
id=$($kc get users --config "$cfg" -r sonstellation -q exact=true -q "username=$BREAK_GLASS_USERNAME" --fields id --format csv --noquotes | head -1)
if [ -z "$id" ]; then
  id=$($kc create users --config "$cfg" -r sonstellation -i -s "username=$BREAK_GLASS_USERNAME" -s "email=$BREAK_GLASS_USERNAME" -s enabled=true -s emailVerified=true)
  echo "Created the break-glass administrator $BREAK_GLASS_USERNAME."
else
  $kc update "users/$id" --config "$cfg" -r sonstellation -s enabled=true -s emailVerified=true
  echo "Reset the break-glass administrator $BREAK_GLASS_USERNAME."
fi
$kc set-password --config "$cfg" -r sonstellation --userid "$id" --new-password "$E2E_ADMIN_PASSWORD"
$kc add-roles --config "$cfg" -r sonstellation --uid "$id" --rolename sonstellation-admin
echo "Sign in with it, then disable it again in Keycloak (Users > $BREAK_GLASS_USERNAME > Enabled off) once your own account works."
