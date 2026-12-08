# Run by job-son-dbinit (containerapps.bicep) with psql's own environment variables. Idempotent; the same statements as
# infra/postgres/init/01-keycloak-db.sh, plus the membership a managed server's administrator (not a superuser) needs to hand
# a database to another role. The password travels as a psql variable, never on a command line.
set -eu
psql -v ON_ERROR_STOP=1 -v kc_pw="$KEYCLOAK_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE keycloak LOGIN PASSWORD ' || quote_literal(:'kc_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'keycloak') \gexec
GRANT keycloak TO CURRENT_USER;
SELECT 'CREATE DATABASE keycloak OWNER keycloak'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'keycloak') \gexec
SQL
