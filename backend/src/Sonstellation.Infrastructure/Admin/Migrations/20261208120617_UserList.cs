using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Admin.Migrations;

/// <inheritdoc />
public partial class _20261208120617_UserList : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "access");

        migrationBuilder.CreateTable(
            name: "user_entry",
            schema: "access",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                issuer = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                account = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                account_error = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                invited_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_entry", x => x.id);
                table.CheckConstraint("ck_user_entry_account", "account in ('none', 'pending', 'created', 'linked', 'failed')");
                table.CheckConstraint("ck_user_entry_email_normalised", "email = lower(btrim(email))");
                table.CheckConstraint("ck_user_entry_identity", "(status = 'invited' and issuer is null) or (status <> 'invited' and issuer is not null and subject is not null)");
                table.CheckConstraint("ck_user_entry_not_blank", "email <> '' and issuer <> '' and subject <> ''");
                table.CheckConstraint("ck_user_entry_role", "role in ('user', 'data-manager', 'administrator')");
                table.CheckConstraint("ck_user_entry_status", "status in ('invited', 'active', 'disabled')");
            });

        migrationBuilder.CreateIndex(
            name: "ux_user_entry_email",
            schema: "access",
            table: "user_entry",
            column: "email",
            unique: true,
            filter: "email is not null");

        migrationBuilder.CreateIndex(
            name: "ux_user_entry_identity",
            schema: "access",
            table: "user_entry",
            columns: new[] { "issuer", "subject" },
            unique: true,
            filter: "issuer is not null");

        migrationBuilder.CreateIndex(
            name: "ux_user_entry_invited_subject",
            schema: "access",
            table: "user_entry",
            column: "subject",
            unique: true,
            filter: "issuer is null and subject is not null");

        // The list has no owner to scope rows by, so row-level security has nothing to say here (ADR 0021). What the database keeps by
        // itself instead, whoever writes:
        // - an entry's identity, once bound, never changes — nobody can point somebody's entry (and role) at another sign-in account;
        // - the last active administrator is never removed, disabled or demoted (SQLSTATE SN409). The trigger takes the list's advisory
        //   lock (the same key as PostgresAccessStore.ListLock), so two changes cannot each see the other's administrator.
        migrationBuilder.Sql("""
            CREATE FUNCTION access.user_entry_guard() RETURNS trigger
                LANGUAGE plpgsql
                AS $fn$
                BEGIN
                    PERFORM pg_advisory_xact_lock(6003102999331947347);
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.id <> OLD.id THEN
                            RAISE EXCEPTION 'access.user_entry: an entry keeps its id' USING ERRCODE = 'check_violation';
                        END IF;
                        IF OLD.issuer IS NOT NULL AND (NEW.issuer IS DISTINCT FROM OLD.issuer OR NEW.subject IS DISTINCT FROM OLD.subject) THEN
                            RAISE EXCEPTION 'access.user_entry: a bound identity never changes' USING ERRCODE = 'check_violation';
                        END IF;
                    END IF;
                    IF OLD.status = 'active' AND OLD.role = 'administrator'
                       AND (TG_OP = 'DELETE' OR NEW.status <> 'active' OR NEW.role <> 'administrator')
                       AND NOT EXISTS (SELECT 1 FROM access.user_entry other
                                       WHERE other.id <> OLD.id AND other.status = 'active' AND other.role = 'administrator') THEN
                        RAISE EXCEPTION 'access.user_entry: the last active administrator stays' USING ERRCODE = 'SN409';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END
                $fn$;

            CREATE TRIGGER user_entry_guard BEFORE UPDATE OR DELETE ON access.user_entry
                FOR EACH ROW EXECUTE FUNCTION access.user_entry_guard();
            """);

        // Nobody is locked out by the list arriving (D-60). Once, here and never again — run later it would put back people an administrator
        // removed:
        // - everybody who has an account in the application is on the list as an active User, without an address (none was ever stored);
        // - the administrator setup created is known by the subject in the first-admin job's result: Administrator — on their entry when
        //   they have signed in, else as an invitation bound to that subject at their first sign-in.
        // Where no first-admin job is known (an installation from before setup, a developer stack), nobody is Administrator: the break-glass
        // account appoints one. On a new database the personal and ops schemas do not exist yet and there is nothing to adopt.
        migrationBuilder.Sql("""
            DO $do$
            DECLARE
                first_admin text;
            BEGIN
                IF to_regclass('personal.user_account') IS NOT NULL THEN
                    EXECUTE $q$
                        INSERT INTO access.user_entry (id, email, status, role, issuer, subject, account, created_at, activated_at)
                        SELECT gen_random_uuid(), NULL, 'active', 'user', a.issuer, a.subject, 'none', a.created_at, a.created_at
                        FROM personal.user_account a
                        ON CONFLICT DO NOTHING
                    $q$;
                END IF;
                IF to_regclass('ops.job') IS NOT NULL THEN
                    EXECUTE $q$
                        SELECT result ->> 'userId' FROM ops.job
                        WHERE kind = 'first-admin' AND state = 'succeeded' AND coalesce(result ->> 'userId', '') <> ''
                        ORDER BY finished_at DESC NULLS LAST, created_at DESC LIMIT 1
                    $q$ INTO first_admin;
                    IF first_admin IS NOT NULL THEN
                        UPDATE access.user_entry SET role = 'administrator' WHERE subject = first_admin;
                        IF NOT FOUND THEN
                            INSERT INTO access.user_entry (id, email, status, role, issuer, subject, account, invited_by, created_at)
                            VALUES (gen_random_uuid(), NULL, 'invited', 'administrator', NULL, first_admin, 'created', 'setup', now());
                        END IF;
                    END IF;
                END IF;
                -- FR-110: on record, one row per adopted entry — by entry id with the role it got, never an issuer, subject or address.
                INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
                SELECT gen_random_uuid(), now(), 'migration', 'migration', 'UserAdopted', 'user:' || e.id::text, NULL, e.role
                FROM access.user_entry e;
            END
            $do$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "user_entry",
            schema: "access");

        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS access.user_entry_guard();
            DROP SCHEMA IF EXISTS access;
            """);
    }
}
