using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Ops.Migrations;

/// <summary>
/// Review 4.1, L6 (ADR 0018 §6): the API role inserts only the columns of a new job (column-level INSERT instead of the whole row), and a
/// trigger refuses, for every role, an insert that is not a fresh queued job: state queued, attempt 0, no progress, no lease, no timing, no
/// result. A worker never inserts jobs; it only moves them with UPDATE.
/// </summary>
public partial class _20261207003524_ApiInsertsOnlyQueuedJobs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            REVOKE INSERT ON ops.job FROM sonstellation_ops_api;
            GRANT INSERT (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at,
                          payload, encrypted_payload)
                ON ops.job TO sonstellation_ops_api;

            CREATE FUNCTION ops.job_insert_queued_only() RETURNS trigger
                LANGUAGE plpgsql
                AS $fn$
                BEGIN
                    IF NEW.state <> 'queued' OR NEW.attempt <> 0 OR cardinality(NEW.completed_steps) <> 0 OR NEW.bytes_done <> 0
                       OR NEW.bytes_total IS NOT NULL OR NEW.rows <> 0 OR NEW.step IS NOT NULL OR NEW.error_code IS NOT NULL
                       OR NEW.started_at IS NOT NULL OR NEW.finished_at IS NOT NULL OR NEW.lease_owner IS NOT NULL OR NEW.lease_until IS NOT NULL
                       OR NEW.cancel_requested_at IS NOT NULL OR NEW.result IS NOT NULL THEN
                        RAISE EXCEPTION 'ops.job: a job is inserted queued, with no progress, lease or result' USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END
                $fn$;
            CREATE TRIGGER job_insert_queued_only BEFORE INSERT ON ops.job
                FOR EACH ROW EXECUTE FUNCTION ops.job_insert_queued_only();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS job_insert_queued_only ON ops.job;
            DROP FUNCTION IF EXISTS ops.job_insert_queued_only();
            REVOKE INSERT ON ops.job FROM sonstellation_ops_api;
            GRANT INSERT ON ops.job TO sonstellation_ops_api;
            """);
    }
}
