using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Ops.Migrations;

/// <inheritdoc />
public partial class _20261207031118_UpdatesAndMaintenance : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.CreateTable(
            name: "disk_probe",
            schema: "ops",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                probed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                worker_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                data_free_bytes = table.Column<long>(type: "bigint", nullable: false),
                data_total_bytes = table.Column<long>(type: "bigint", nullable: true),
                database_free_bytes = table.Column<long>(type: "bigint", nullable: true),
                database_total_bytes = table.Column<long>(type: "bigint", nullable: true),
                shared = table.Column<bool>(type: "boolean", nullable: false),
                virtual_disk = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_disk_probe", x => x.id);
                table.CheckConstraint("ck_disk_probe_bytes", "data_free_bytes >= 0 and (data_total_bytes is null or data_total_bytes >= 0) and (database_free_bytes is null or database_free_bytes >= 0) and (database_total_bytes is null or database_total_bytes >= 0)");
                table.CheckConstraint("ck_disk_probe_single_row", "id = 1");
            });

        migrationBuilder.CreateTable(
            name: "schedule",
            schema: "ops",
            columns: table => new
            {
                name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                next_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_schedule", x => x.name);
            });

        migrationBuilder.CreateTable(
            name: "source_status",
            schema: "ops",
            columns: table => new
            {
                source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                available_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                available_bytes = table.Column<long>(type: "bigint", nullable: true),
                available_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                error_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_source_status", x => x.source);
                table.CheckConstraint("ck_source_status_bytes", "available_bytes is null or available_bytes >= 0");
                table.CheckConstraint("ck_source_status_source", "source in ('musicbrainz', 'discogs')");
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance', 'update-check')");

        // Rule update-check-schedule-v1: the first check is due at once; the worker enqueues it as soon as setup is complete.
        // The worker now inserts jobs too (the scheduled update check), with the same column-level grant as the API: the insert trigger still
        // refuses anything but a fresh queued job. Status rows are written by the worker and read by the API.
        migrationBuilder.Sql("""
            INSERT INTO ops.schedule (name, next_run_at, last_run_at) VALUES ('update-check', 'epoch', NULL);
            REVOKE ALL ON ops.schedule, ops.source_status, ops.disk_probe FROM PUBLIC;
            GRANT SELECT ON ops.schedule, ops.source_status, ops.disk_probe TO sonstellation_ops_api;
            GRANT SELECT, UPDATE ON ops.schedule TO sonstellation_ops_worker;
            GRANT SELECT, INSERT, UPDATE ON ops.source_status, ops.disk_probe TO sonstellation_ops_worker;
            GRANT INSERT (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at,
                          payload, encrypted_payload)
                ON ops.job TO sonstellation_ops_worker;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Only the column-level grant of this migration is taken back: the worker keeps the table-level INSERT that InitialOps gave it.
        migrationBuilder.Sql("""
            DELETE FROM ops.job_log WHERE job_id IN (SELECT id FROM ops.job WHERE kind = 'update-check');
            DELETE FROM ops.job WHERE kind = 'update-check';
            REVOKE INSERT (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at,
                           payload, encrypted_payload)
                ON ops.job FROM sonstellation_ops_worker;
            """);

        migrationBuilder.DropTable(
            name: "disk_probe",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "schedule",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "source_status",
            schema: "ops");

        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance')");
    }
}
