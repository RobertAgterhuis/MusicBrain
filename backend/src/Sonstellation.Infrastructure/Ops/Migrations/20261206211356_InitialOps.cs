using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sonstellation.Infrastructure.Ops.Migrations;

/// <inheritdoc />
public partial class _20261206211356_InitialOps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ops");

        migrationBuilder.CreateTable(
            name: "installation",
            schema: "ops",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                phase = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_installation", x => x.id);
                table.CheckConstraint("ck_installation_completed", "(phase = 'completed') = (completed_at is not null)");
                table.CheckConstraint("ck_installation_phase", "phase in ('not_started', 'in_progress', 'completed')");
                table.CheckConstraint("ck_installation_single_row", "id = 1");
            });

        migrationBuilder.CreateTable(
            name: "job",
            schema: "ops",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                chain_id = table.Column<Guid>(type: "uuid", nullable: false),
                chain_order = table.Column<int>(type: "integer", nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                state = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                step = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                completed_steps = table.Column<List<string>>(type: "text[]", nullable: false),
                bytes_done = table.Column<long>(type: "bigint", nullable: false),
                bytes_total = table.Column<long>(type: "bigint", nullable: true),
                rows = table.Column<long>(type: "bigint", nullable: false),
                attempt = table.Column<int>(type: "integer", nullable: false),
                error_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                requested_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lease_owner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancel_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                encrypted_payload = table.Column<byte[]>(type: "bytea", nullable: true),
                result = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_job", x => x.id);
                table.CheckConstraint("ck_job_kind", "kind in ('download', 'import', 'maintenance')");
                table.CheckConstraint("ck_job_progress", "bytes_done >= 0 and (bytes_total is null or bytes_total >= 0) and rows >= 0 and attempt >= 0");
                table.CheckConstraint("ck_job_source", "source is null or source in ('musicbrainz', 'wikimedia', 'discogs')");
                table.CheckConstraint("ck_job_state", "state in ('queued', 'running', 'succeeded', 'failed', 'cancelled')");
            });

        migrationBuilder.CreateTable(
            name: "job_log",
            schema: "ops",
            columns: table => new
            {
                sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                level = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_job_log", x => x.sequence);
                table.CheckConstraint("ck_job_log_level", "level in ('info', 'warning', 'error')");
                table.ForeignKey(
                    name: "fk_job_log_job_job_id",
                    column: x => x.job_id,
                    principalSchema: "ops",
                    principalTable: "job",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_job_state_created",
            schema: "ops",
            table: "job",
            columns: new[] { "state", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ux_job_chain_order",
            schema: "ops",
            table: "job",
            columns: new[] { "chain_id", "chain_order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_job_log_job_sequence",
            schema: "ops",
            table: "job_log",
            columns: new[] { "job_id", "sequence" });

        // ADR 0018 §2: one installation row; setup only moves forward and, once completed, never goes back (rule installation-v1).
        // ADR 0018 §6: the API may enqueue jobs, read progress and ask for a cancel; only the worker moves a job. Both are NOLOGIN roles that a
        // least-privilege login is made a member of (BACKLOG, D-20); today the API and the worker connect as the database owner, which these
        // grants do not bind. Roles are cluster-wide, so creating them is idempotent and Down leaves them.
        migrationBuilder.Sql("""
            INSERT INTO ops.installation (id, phase, completed_at, updated_at) VALUES (1, 'not_started', NULL, now());

            CREATE FUNCTION ops.installation_forward_only() RETURNS trigger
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
            CREATE TRIGGER installation_forward_only BEFORE UPDATE OR DELETE ON ops.installation
                FOR EACH ROW EXECUTE FUNCTION ops.installation_forward_only();
            CREATE TRIGGER installation_no_truncate BEFORE TRUNCATE ON ops.installation
                FOR EACH STATEMENT EXECUTE FUNCTION ops.installation_forward_only();

            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sonstellation_ops_api') THEN
                    CREATE ROLE sonstellation_ops_api NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
                END IF;
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sonstellation_ops_worker') THEN
                    CREATE ROLE sonstellation_ops_worker NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
                END IF;
            END
            $$;
            REVOKE ALL ON ALL TABLES IN SCHEMA ops FROM PUBLIC;
            GRANT USAGE ON SCHEMA ops TO sonstellation_ops_api, sonstellation_ops_worker;
            GRANT SELECT ON ops.job, ops.job_log, ops.installation TO sonstellation_ops_api;
            GRANT INSERT ON ops.job TO sonstellation_ops_api;
            GRANT UPDATE (cancel_requested_at) ON ops.job TO sonstellation_ops_api;
            GRANT SELECT, INSERT, UPDATE, DELETE ON ops.job, ops.job_log TO sonstellation_ops_worker;
            GRANT SELECT, UPDATE ON ops.installation TO sonstellation_ops_worker;
            REVOKE ALL ON ops.__ef_migrations_history FROM sonstellation_ops_api, sonstellation_ops_worker;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS installation_no_truncate ON ops.installation;
            DROP TRIGGER IF EXISTS installation_forward_only ON ops.installation;
            DROP FUNCTION IF EXISTS ops.installation_forward_only();
            """);

        migrationBuilder.DropTable(
            name: "installation",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "job_log",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "job",
            schema: "ops");
    }
}
