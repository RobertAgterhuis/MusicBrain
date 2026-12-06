using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206092332_InitialPersonal : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "personal");

        migrationBuilder.CreateTable(
            name: "user_account",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                issuer = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_account", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ux_user_account_issuer_subject",
            schema: "personal",
            table: "user_account",
            columns: new[] { "issuer", "subject" },
            unique: true);

        // NFR-05: the API reaches this schema only as the non-login role sonstellation_personal (PersonalSession). It is no superuser, does
        // not own the tables and cannot bypass row-level security. Roles are cluster-wide, so creating it is idempotent and Down leaves it.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sonstellation_personal') THEN
                    CREATE ROLE sonstellation_personal NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
                END IF;
            END
            $$;
            GRANT sonstellation_personal TO CURRENT_USER;
            GRANT USAGE ON SCHEMA personal TO sonstellation_personal;
            ALTER DEFAULT PRIVILEGES IN SCHEMA personal GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO sonstellation_personal;
            -- No UPDATE on accounts: an owner must never rewrite their issuer/subject (it would capture someone else's first sign-in).
            GRANT SELECT, INSERT, DELETE ON personal.user_account TO sonstellation_personal;
            ALTER TABLE personal.user_account ADD CONSTRAINT ck_user_account_identity CHECK (issuer <> '' AND subject <> '');
            REVOKE ALL ON personal.__ef_migrations_history FROM sonstellation_personal;

            -- The caller of the current transaction (PersonalSession sets it with set_config(..., true)); NULL when not set.
            CREATE FUNCTION personal.current_user_id() RETURNS uuid
                LANGUAGE sql STABLE PARALLEL SAFE
                AS $fn$ SELECT nullif(current_setting('app.user_id', true), '')::uuid $fn$;

            -- Forced, so the table owner is bound too. A transaction sees an account by its id, or (first sign-in only) by its identity.
            ALTER TABLE personal.user_account ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.user_account FORCE ROW LEVEL SECURITY;
            -- After a pooled connection has used app.issuer once, the setting reads '' (not NULL) outside that transaction: nullif keeps it false.
            CREATE POLICY user_account_self ON personal.user_account
                USING (id = personal.current_user_id()
                    OR (issuer = nullif(current_setting('app.issuer', true), '') AND subject = nullif(current_setting('app.subject', true), '')))
                WITH CHECK (id = personal.current_user_id()
                    OR (issuer = nullif(current_setting('app.issuer', true), '') AND subject = nullif(current_setting('app.subject', true), '')));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "user_account",
            schema: "personal");

        // After the table: its policy depends on the function.
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS personal.current_user_id();");
    }
}
