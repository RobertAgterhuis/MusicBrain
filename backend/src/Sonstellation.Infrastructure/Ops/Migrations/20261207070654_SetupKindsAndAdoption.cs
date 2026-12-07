using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Ops.Migrations;

/// <summary>
/// Slice 4.2 (ADR 0018 "Slice 4.2"): job kinds probe and first-admin (control lane, rule job-lane-v1); rule installation-v2 adopts an existing
/// catalogue as completed; the API role may finish setup (forward only, by trigger).
/// </summary>
public partial class _20261207070654_SetupKindsAndAdoption : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.AddColumn<bool>(
            name: "adopted",
            schema: "ops",
            table: "installation",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "admin_created_at",
            schema: "ops",
            table: "installation",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance', 'update-check', 'probe', 'first-admin')");

        // Slice 4.2 (ADR 0018 "Slice 4.2" and "Review of 4.2"):
        // - rule installation-v2: an installation that never started setup but already holds a completed MusicBrainz import is adopted as
        //   completed (every installation from before setup existed). One function, called here, by `Ingest migrate` and at worker start;
        //   it writes its own audit row (actor setup), so it runs with its owner's rights and a fixed search path, and only the worker
        //   role may call it;
        // - the trigger also keeps the adopted marker once completed, and the first administrator's record (rule first-admin-run-v1)
        //   from the moment it is set, in any phase;
        // - the API role finishes setup (phase, completed_at, updated_at); the trigger keeps that forward only for every role.
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION ops.installation_forward_only() RETURNS trigger
                LANGUAGE plpgsql
                AS $fn$
                BEGIN
                    IF TG_OP <> 'UPDATE' THEN
                        RAISE EXCEPTION 'ops.installation keeps its one row' USING ERRCODE = 'check_violation';
                    END IF;
                    IF NEW.id <> OLD.id
                       OR (OLD.phase = 'completed' AND (NEW.phase <> 'completed' OR NEW.completed_at IS DISTINCT FROM OLD.completed_at
                                                        OR NEW.adopted IS DISTINCT FROM OLD.adopted))
                       OR (OLD.admin_created_at IS NOT NULL AND NEW.admin_created_at IS DISTINCT FROM OLD.admin_created_at)
                       OR array_position(ARRAY['not_started', 'in_progress', 'completed'], NEW.phase::text)
                          < array_position(ARRAY['not_started', 'in_progress', 'completed'], OLD.phase::text) THEN
                        RAISE EXCEPTION 'ops.installation: setup never goes back (% → %)', OLD.phase, NEW.phase USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END
                $fn$;

            CREATE OR REPLACE FUNCTION ops.adopt_existing_installation() RETURNS boolean
                LANGUAGE plpgsql
                SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $fn$
                DECLARE
                    adopted_now boolean := false;
                BEGIN
                    IF to_regclass('ingest.import_run') IS NULL THEN
                        RETURN false;
                    END IF;
                    UPDATE ops.installation SET phase = 'completed', completed_at = now(), updated_at = now(), adopted = true
                    WHERE id = 1 AND phase = 'not_started'
                      AND EXISTS (SELECT 1 FROM ingest.import_run WHERE source = 'MusicBrainz' AND state = 'Completed')
                    RETURNING true INTO adopted_now;
                    IF coalesce(adopted_now, false) AND to_regclass('admin.audit') IS NOT NULL THEN
                        -- FR-110: the installation was taken as set up without the setup screen; on record as actor setup.
                        INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
                        VALUES (gen_random_uuid(), now(), 'setup', 'setup', 'InstallationAdopted', 'installation', NULL, NULL);
                    END IF;
                    RETURN coalesce(adopted_now, false);
                END
                $fn$;
            REVOKE ALL ON FUNCTION ops.adopt_existing_installation() FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION ops.adopt_existing_installation() TO sonstellation_ops_worker;

            SELECT ops.adopt_existing_installation();

            GRANT UPDATE (phase, completed_at, updated_at) ON ops.installation TO sonstellation_ops_api;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The kinds this migration introduced leave with it: the older constraint would refuse their rows (log lines cascade). They are
        // control jobs of the setup screen; nothing else refers to them.
        migrationBuilder.Sql("""
            DELETE FROM ops.job WHERE kind IN ('probe', 'first-admin');
            REVOKE UPDATE (phase, completed_at, updated_at) ON ops.installation FROM sonstellation_ops_api;
            DROP FUNCTION IF EXISTS ops.adopt_existing_installation();
            CREATE OR REPLACE FUNCTION ops.installation_forward_only() RETURNS trigger
                LANGUAGE plpgsql
                AS $fn$
                BEGIN
                    IF TG_OP <> 'UPDATE' THEN
                        RAISE EXCEPTION 'ops.installation keeps its one row' USING ERRCODE = 'check_violation';
                    END IF;
                    IF NEW.id <> OLD.id
                       OR (OLD.phase = 'completed' AND (NEW.phase <> 'completed' OR NEW.completed_at IS DISTINCT FROM OLD.completed_at))
                       OR array_position(ARRAY['not_started', 'in_progress', 'completed'], NEW.phase::text)
                          < array_position(ARRAY['not_started', 'in_progress', 'completed'], OLD.phase::text) THEN
                        RAISE EXCEPTION 'ops.installation: setup never goes back (% → %)', OLD.phase, NEW.phase USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END
                $fn$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.DropColumn(
            name: "admin_created_at",
            schema: "ops",
            table: "installation");

        migrationBuilder.DropColumn(
            name: "adopted",
            schema: "ops",
            table: "installation");

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance', 'update-check')");
    }
}
