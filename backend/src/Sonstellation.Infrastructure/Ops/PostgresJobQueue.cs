using System.Text;
using Npgsql;
using NpgsqlTypes;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>Log text as stored: control characters become spaces and a line is cut at <see cref="MaxLength"/> characters.</summary>
public static class JobLogText
{
    public const int MaxLength = 500;

    /// <summary>Lines kept per job; older ones are deleted as new ones arrive (ADR 0018 §2).</summary>
    public const int MaxLines = 500;

    public static string Clean(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = new StringBuilder(Math.Min(message.Length, MaxLength));
        foreach (var c in message)
        {
            if (text.Length == MaxLength) break;
            text.Append(char.IsControl(c) ? ' ' : c);
        }

        return text.ToString();
    }
}

/// <summary>
/// ADR 0018 §2: the job queue on PostgreSQL. A claim locks candidate rows with <c>FOR UPDATE SKIP LOCKED</c> and then takes a session-level
/// advisory lock per job on a connection the lease keeps open: a second process can never run a job whose holder is alive, even after its
/// lease expired (a stalled heartbeat), while a dead holder's lock goes with its connection. Every later write is fenced by worker id and
/// attempt. Database time (<c>now()</c>) is used for leases, so workers on different machines agree on expiry. Transitions follow rule
/// job-state-v1 and each one is logged in <c>ops.job_log</c> (kit rule 17).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "The adapter of IJobQueue (ADR 0018).")]
public sealed class PostgresJobQueue(NpgsqlDataSource dataSource, IIdGenerator ids) : IJobQueue, IJobHistory
{
    /// <summary>Advisory lock class of a job lock ('OPS1'); the object id is <c>hashtext(job id)</c>. A collision only delays a claim.</summary>
    internal const int JobLockClass = 0x4F50_5331;

    /// <summary>Transaction lock that serialises enqueues, so two requests cannot both start a chain.</summary>
    private const long EnqueueLock = 0x4F50_5345_4E51; // "OPSENQ"

    private const int ClaimCandidates = 10;

    internal const string Columns = """
        j.id, j.chain_id, j.chain_order, j.kind, j.source, j.state, j.step, j.completed_steps, j.bytes_done, j.bytes_total, j.rows, j.attempt,
        j.error_code, j.requested_by, j.created_at, j.started_at, j.finished_at, j.lease_until, j.cancel_requested_at, j.payload::text, j.result::text
        """;

    public async Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        if (jobs.Count == 0) throw new ArgumentException("A chain has at least one job.", nameof(jobs));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockEnqueueAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        if (await IsBusyAsync(connection, tx, cancellationToken).ConfigureAwait(false)) return null;

        var chainId = await InsertChainAsync(connection, tx, jobs, requestedBy, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return chainId;
    }

    public async Task<Guid?> EnqueueAuditedChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        if (jobs.Count == 0) throw new ArgumentException("A chain has at least one job.", nameof(jobs));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockEnqueueAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        if (await IsBusyAsync(connection, tx, cancellationToken).ConfigureAwait(false)) return null;

        var chainId = await InsertChainAsync(connection, tx, jobs, requestedBy, cancellationToken).ConfigureAwait(false);
        // FR-110: who asked, when and for what, in the same transaction as the jobs it caused; never a payload.
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
            VALUES (@id, @at, @subject, @name, @action, @target, NULL, @new)
            """, connection, tx))
        {
            insert.Parameters.AddWithValue("id", audit.Id);
            insert.Parameters.AddWithValue("at", audit.At);
            insert.Parameters.AddWithValue("subject", audit.Actor.Subject);
            insert.Parameters.AddWithValue("name", (object?)audit.Actor.Name ?? DBNull.Value);
            insert.Parameters.AddWithValue("action", audit.Action.ToString());
            insert.Parameters.AddWithValue("target", audit.Target);
            insert.Parameters.AddWithValue("new", (object?)audit.NewValue ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return chainId;
    }

    public async Task<ScheduledEnqueue> EnqueueIfDueAsync(string schedule, NewJob job, string requestedBy, TimeSpan interval, TimeSpan retry,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schedule);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        // The schedule row is the lock: a second worker skips it while the first decides, and finds it not due afterwards.
        await using (var due = new NpgsqlCommand("""
            SELECT s.next_run_at <= now() FROM ops.schedule s WHERE s.name = @name FOR UPDATE SKIP LOCKED
            """, connection, tx))
        {
            due.Parameters.AddWithValue("name", schedule);
            if (await due.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true) return ScheduledEnqueue.NotDue;
        }

        await using (var setup = new NpgsqlCommand("SELECT phase FROM ops.installation WHERE id = 1", connection, tx))
        {
            if (await setup.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not "completed") return ScheduledEnqueue.SetupIncomplete;
        }

        await LockEnqueueAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        var busy = await IsBusyAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        if (!busy) await InsertChainAsync(connection, tx, [job], requestedBy, cancellationToken).ConfigureAwait(false);
        await using (var move = new NpgsqlCommand("""
            UPDATE ops.schedule SET next_run_at = now() + @after, last_run_at = CASE WHEN @busy THEN last_run_at ELSE now() END WHERE name = @name
            """, connection, tx))
        {
            move.Parameters.AddWithValue("after", busy ? retry : interval);
            move.Parameters.AddWithValue("busy", busy);
            move.Parameters.AddWithValue("name", schedule);
            await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return busy ? ScheduledEnqueue.Busy : ScheduledEnqueue.Enqueued;
    }

    public async Task<ScheduleState?> GetScheduleAsync(string schedule, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT name, next_run_at, last_run_at FROM ops.schedule WHERE name = @name");
        command.Parameters.AddWithValue("name", schedule);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;
        return new ScheduleState(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2));
    }

    public Task<IReadOnlyList<JobRecord>> LatestFinishedAsync(bool succeededOnly, CancellationToken cancellationToken) => QueryAsync($"""
        SELECT DISTINCT ON (j.kind, j.source) {Columns} FROM ops.job j
        WHERE j.state IN ('succeeded', 'failed', 'cancelled') AND (NOT @succeeded OR j.state = 'succeeded') AND j.finished_at IS NOT NULL
          AND j.started_at IS NOT NULL
        ORDER BY j.kind, j.source, j.finished_at DESC, j.id DESC
        """, p => p.AddWithValue("succeeded", succeededOnly), cancellationToken);

    private static async Task LockEnqueueAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        await using var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", connection, tx);
        lockCommand.Parameters.AddWithValue("k", EnqueueLock);
        await lockCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> IsBusyAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        // Rule job-lane-v1: one data chain at a time; control jobs (probe, first-admin) never block it.
        await using var busy = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM ops.job WHERE state IN ('queued', 'running') AND kind = ANY(@kinds))", connection, tx);
        busy.Parameters.AddWithValue("kinds", LaneKinds(JobLane.Data));
        return (bool)(await busy.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<Guid> InsertChainAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken)
    {
        var chainId = ids.NewId();
        foreach (var job in jobs)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO ops.job (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at,
                                     payload, encrypted_payload)
                VALUES (@id, @chain, @order, @kind, @source, 'queued', '{}', 0, 0, 0, @by, now(), @payload, @secret)
                """, connection, tx);
            insert.Parameters.AddWithValue("id", ids.NewId());
            insert.Parameters.AddWithValue("chain", chainId);
            insert.Parameters.AddWithValue("order", job.Plan.Order);
            insert.Parameters.AddWithValue("kind", job.Plan.Kind.Name());
            insert.Parameters.AddWithValue("source", (object?)job.Plan.Source?.Name() ?? DBNull.Value);
            insert.Parameters.AddWithValue("by", requestedBy.Length > 255 ? requestedBy[..255] : requestedBy);
            insert.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = job.Payload });
            insert.Parameters.Add(new NpgsqlParameter("secret", NpgsqlDbType.Bytea) { Value = (object?)job.EncryptedPayload ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return chainId;
    }

    public async Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        if (JobLanes.Of(job.Plan.Kind) != JobLane.Control || job.Plan.Order != 0 || job.Plan.Source is not null)
        {
            throw new ArgumentException("A control job is a chain of its own: order 0, no source, a control-lane kind.", nameof(job));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockEnqueueAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        await using (var busy = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM ops.job WHERE state IN ('queued', 'running') AND kind = @kind)", connection, tx))
        {
            busy.Parameters.AddWithValue("kind", job.Plan.Kind.Name());
            if ((bool)(await busy.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!) return null;
        }

        var chainId = await InsertChainAsync(connection, tx, [job], requestedBy, cancellationToken).ConfigureAwait(false);
        if (audit is not null) await InsertAuditAsync(connection, tx, audit, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return chainId;
    }

    /// <summary>FR-110: an audit row in the caller's transaction, so it lands with the change it describes or not at all.</summary>
    internal static async Task InsertAuditAsync(NpgsqlConnection connection, NpgsqlTransaction tx, AuditEntry audit, CancellationToken cancellationToken)
    {
        await using var insert = new NpgsqlCommand("""
            INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
            VALUES (@id, @at, @subject, @name, @action, @target, @old, @new)
            """, connection, tx);
        insert.Parameters.AddWithValue("id", audit.Id);
        insert.Parameters.AddWithValue("at", audit.At);
        insert.Parameters.AddWithValue("subject", audit.Actor.Subject);
        insert.Parameters.AddWithValue("name", (object?)audit.Actor.Name ?? DBNull.Value);
        insert.Parameters.AddWithValue("action", audit.Action.ToString());
        insert.Parameters.AddWithValue("target", audit.Target);
        insert.Parameters.AddWithValue("old", (object?)audit.OldValue ?? DBNull.Value);
        insert.Parameters.AddWithValue("new", (object?)audit.NewValue ?? DBNull.Value);
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE ops.job SET encrypted_payload = NULL WHERE state = 'queued' AND encrypted_payload IS NOT NULL AND created_at < @before");
        command.Parameters.AddWithValue("before", queuedBefore.ToUniversalTime());
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string[] LaneKinds(JobLane lane) => [.. JobLanes.Kinds(lane).Select(k => k.Name())];

    public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken) =>
        ClaimAsync(workerId, lease, null, cancellationToken);

    public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken) =>
        ClaimAsync(workerId, lease, (JobLane?)lane, cancellationToken);

    private async Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, JobLane? lane, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var kinds = lane is { } l ? LaneKinds(l) : [.. Enum.GetValues<JobKind>().Select(k => k.Name())];
            var claimed = await TryClaimAsync(connection, workerId, lease, kinds, cancellationToken).ConfigureAwait(false);
            if (claimed is null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            var (job, from) = claimed.Value;
            var result = new PostgresJobLease(dataSource, connection, job, workerId, lease);
            await result.LogAsync(JobLogLevel.Info,
                from == JobState.Queued ? $"State queued → running (attempt {job.Attempt})."
                    : $"State running → running: lease expired, taken over (attempt {job.Attempt}).", cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            // Kit rule 17 (review 4.1, L1): a job lock taken before the claim failed is released explicitly, not left to the pool's reset.
            await UnlockAllAsync(connection).ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task UnlockAllAsync(NpgsqlConnection connection)
    {
        if (connection.State != System.Data.ConnectionState.Open) return;
        try
        {
            await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", connection);
            await unlock.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (NpgsqlException)
        {
            // The connection is broken; its session locks end with it.
        }
    }

    private static async Task<(JobRecord Job, JobState From)?> TryClaimAsync(
        NpgsqlConnection connection, string workerId, TimeSpan lease, string[] kinds, CancellationToken cancellationToken)
    {
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<(Guid Id, JobState State)>();
        await using (var select = new NpgsqlCommand("""
            SELECT j.id, j.state FROM ops.job j
            WHERE (j.state = 'queued' OR (j.state = 'running' AND j.lease_until < now()))
              AND j.cancel_requested_at IS NULL
              AND j.kind = ANY(@kinds)
              AND NOT EXISTS (SELECT 1 FROM ops.job e WHERE e.chain_id = j.chain_id AND e.chain_order < j.chain_order AND e.state <> 'succeeded')
            ORDER BY j.created_at, j.chain_id, j.chain_order
            LIMIT @n
            FOR UPDATE OF j SKIP LOCKED
            """, connection, tx))
        {
            select.Parameters.AddWithValue("n", ClaimCandidates);
            select.Parameters.AddWithValue("kinds", kinds);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                candidates.Add((reader.GetGuid(0), OpsWireNames.ParseState(reader.GetString(1))));
            }
        }

        foreach (var (id, state) in candidates)
        {
            if (!JobStates.CanMove(state, JobState.Running)) continue;
            await using (var tryLock = new NpgsqlCommand("SELECT pg_try_advisory_lock(@c, hashtext(@id::text))", connection, tx))
            {
                tryLock.Parameters.AddWithValue("c", JobLockClass);
                tryLock.Parameters.AddWithValue("id", id);
                if (!(bool)(await tryLock.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!) continue;
            }

            await using var update = new NpgsqlCommand($"""
                UPDATE ops.job j SET state = 'running', lease_owner = @owner, lease_until = now() + @lease, attempt = j.attempt + 1,
                       started_at = coalesce(j.started_at, now())
                WHERE j.id = @id
                RETURNING {Columns}
                """, connection, tx);
            update.Parameters.AddWithValue("owner", workerId);
            update.Parameters.AddWithValue("lease", lease);
            update.Parameters.AddWithValue("id", id);
            JobRecord job;
            await using (var reader = await update.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                job = Read(reader);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (job, state);
        }

        await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
        return null;
    }

    public async Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // First the abandoned running jobs, so the queued rest of their chains is cancelled in the same sweep.
        var moved = await CancelAbandonedAsync(connection, cancellationToken).ConfigureAwait(false);
        // A chain is short (rule job-chain-v1: at most seven jobs); each round cancels the next blocked job, so this ends.
        for (var round = 0; round < 64; round++)
        {
            await using var command = new NpgsqlCommand("""
                WITH target AS (
                    SELECT j.id, CASE WHEN j.cancel_requested_at IS NOT NULL THEN 'cancelled_by_admin' ELSE 'earlier_job_failed' END AS code
                    FROM ops.job j
                    WHERE j.state = 'queued'
                      AND (j.cancel_requested_at IS NOT NULL
                           OR EXISTS (SELECT 1 FROM ops.job e WHERE e.chain_id = j.chain_id AND e.chain_order < j.chain_order
                                      AND e.state IN ('failed', 'cancelled')))
                    FOR UPDATE OF j SKIP LOCKED),
                moved AS (
                    UPDATE ops.job j SET state = 'cancelled', error_code = t.code, finished_at = now(), encrypted_payload = NULL
                    FROM target t WHERE j.id = t.id
                    RETURNING j.id, t.code)
                INSERT INTO ops.job_log (job_id, at, level, message)
                SELECT id, now(), 'warning', 'State queued → cancelled (' || code || ').' FROM moved
                """, connection);
            var count = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            moved += count;
        }

        return moved;
    }

    /// <summary>A running job with a cancel request whose holder is gone (lease expired, job lock free) is cancelled here, not resumed.</summary>
    private static async Task<int> CancelAbandonedAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        await using (var select = new NpgsqlCommand(
            "SELECT id FROM ops.job WHERE state = 'running' AND lease_until < now() AND cancel_requested_at IS NOT NULL", connection))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) ids.Add(reader.GetGuid(0));
        }

        var moved = 0;
        foreach (var id in ids)
        {
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@c, hashtext(@id::text))", connection);
            command.Parameters.AddWithValue("c", JobLockClass);
            command.Parameters.AddWithValue("id", id);
            if (!(bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!) continue;
            try
            {
                await using var cancel = new NpgsqlCommand("""
                    WITH moved AS (
                        UPDATE ops.job SET state = 'cancelled', error_code = 'cancelled_by_admin', finished_at = now(), encrypted_payload = NULL,
                               lease_owner = NULL, lease_until = NULL
                        WHERE id = @id AND state = 'running' AND lease_until < now() AND cancel_requested_at IS NOT NULL
                        RETURNING id)
                    INSERT INTO ops.job_log (job_id, at, level, message)
                    SELECT id, now(), 'warning', 'State running → cancelled (cancelled_by_admin; the worker had stopped).' FROM moved
                    """, connection);
                cancel.Parameters.AddWithValue("id", id);
                moved += await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(@c, hashtext(@id::text))", connection);
                unlock.Parameters.AddWithValue("c", JobLockClass);
                unlock.Parameters.AddWithValue("id", id);
                await unlock.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        return moved;
    }

    public async Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One statement: the request and its audit row (FR-110: who, when, which job; never the payload) land together or not at all.
        await using var command = new NpgsqlCommand("""
            WITH requested AS (
                UPDATE ops.job SET cancel_requested_at = now()
                WHERE id = @id AND state IN ('queued', 'running') AND cancel_requested_at IS NULL
                RETURNING id),
            audited AS (
                INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
                SELECT @audit_id, @at, @subject, @name, @action, @target, NULL, NULL FROM requested
                RETURNING 1)
            SELECT coalesce((SELECT 'requested' FROM requested WHERE EXISTS (SELECT 1 FROM audited)),
                            (SELECT CASE WHEN state IN ('queued', 'running') THEN 'requested' ELSE 'finished' END FROM ops.job WHERE id = @id),
                            'not_found')
            """, connection);
        command.Parameters.AddWithValue("id", jobId);
        command.Parameters.AddWithValue("audit_id", audit.Id);
        command.Parameters.AddWithValue("at", audit.At);
        command.Parameters.AddWithValue("subject", audit.Actor.Subject);
        command.Parameters.AddWithValue("name", (object?)audit.Actor.Name ?? DBNull.Value);
        command.Parameters.AddWithValue("action", audit.Action.ToString());
        command.Parameters.AddWithValue("target", audit.Target);
        return (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! switch
        {
            "requested" => CancelRequest.Requested,
            "finished" => CancelRequest.AlreadyFinished,
            _ => CancelRequest.NotFound,
        };
    }

    public async Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        // Whole chains only, and only when every job is final: a chain's later jobs read the results of its earlier ones.
        await using var command = dataSource.CreateCommand("""
            WITH old AS (
                SELECT chain_id FROM ops.job GROUP BY chain_id
                HAVING bool_and(state IN ('succeeded', 'failed', 'cancelled')) AND coalesce(max(finished_at), max(created_at)) < @before)
            DELETE FROM ops.job j USING old WHERE j.chain_id = old.chain_id
            """);
        command.Parameters.AddWithValue("before", olderThan);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) =>
        (await QueryAsync($"SELECT {Columns} FROM ops.job j WHERE j.id = @id", p => p.AddWithValue("id", jobId), cancellationToken)
            .ConfigureAwait(false)).SingleOrDefault();

    public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken) => QueryAsync($"""
        SELECT {Columns} FROM ops.job j
        JOIN (SELECT chain_id, min(created_at) AS started FROM ops.job GROUP BY chain_id ORDER BY started DESC, chain_id LIMIT @n) c
          ON c.chain_id = j.chain_id
        ORDER BY c.started DESC, j.chain_id, j.chain_order
        """, p => p.AddWithValue("n", chains), cancellationToken);

    public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken) => QueryAsync($"""
        SELECT {Columns} FROM ops.job j
        JOIN (SELECT chain_id, min(created_at) AS started FROM ops.job WHERE kind = ANY(@kinds)
              GROUP BY chain_id ORDER BY started DESC, chain_id LIMIT @n) c
          ON c.chain_id = j.chain_id
        ORDER BY c.started DESC, j.chain_id, j.chain_order
        """, p =>
        {
            p.AddWithValue("n", chains);
            p.AddWithValue("kinds", LaneKinds(lane));
        }, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken) => QueryAsync($"""
        SELECT {Columns} FROM ops.job j
        JOIN (SELECT chain_id, min(created_at) AS started FROM ops.job
              WHERE chain_id IN (SELECT chain_id FROM ops.job WHERE state IN ('queued', 'running') AND kind = ANY(@kinds))
              GROUP BY chain_id) c
          ON c.chain_id = j.chain_id
        ORDER BY c.started, j.chain_id, j.chain_order
        """, p => p.AddWithValue("kinds", LaneKinds(lane)), cancellationToken);

    public async Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) =>
        (await QueryAsync($"SELECT {Columns} FROM ops.job j WHERE j.kind = @kind ORDER BY j.created_at DESC, j.id DESC LIMIT 1",
            p => p.AddWithValue("kind", kind.Name()), cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    public async Task<bool> DataJobsActiveAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM ops.job WHERE state IN ('queued', 'running') AND kind = ANY(@kinds))");
        command.Parameters.AddWithValue("kinds", LaneKinds(JobLane.Data));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) =>
        QueryAsync($"SELECT {Columns} FROM ops.job j WHERE j.chain_id = @c ORDER BY j.chain_order", p => p.AddWithValue("c", chainId), cancellationToken);

    public async Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT sequence, at, level, message FROM (
                SELECT sequence, at, level, message FROM ops.job_log WHERE job_id = @id ORDER BY sequence DESC LIMIT @n) l
            ORDER BY sequence
            """);
        command.Parameters.AddWithValue("id", jobId);
        command.Parameters.AddWithValue("n", Math.Clamp(lines, 1, JobLogText.MaxLines));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<JobLogLine>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new JobLogLine(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), ParseLevel(reader.GetString(2)), reader.GetString(3)));
        }

        return list;
    }

    private async Task<IReadOnlyList<JobRecord>> QueryAsync(string sql, Action<NpgsqlParameterCollection> bind, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        bind(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<JobRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(Read(reader));
        return list;
    }

    internal static JobRecord Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetInt32(2), OpsWireNames.ParseKind(r.GetString(3)),
        r.IsDBNull(4) ? null : OpsWireNames.ParseSource(r.GetString(4)), OpsWireNames.ParseState(r.GetString(5)),
        r.IsDBNull(6) ? null : r.GetString(6), r.GetFieldValue<string[]>(7), r.GetInt64(8), r.IsDBNull(9) ? null : r.GetInt64(9), r.GetInt64(10),
        r.GetInt32(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetString(13), r.GetFieldValue<DateTimeOffset>(14),
        r.IsDBNull(15) ? null : r.GetFieldValue<DateTimeOffset>(15), r.IsDBNull(16) ? null : r.GetFieldValue<DateTimeOffset>(16),
        r.IsDBNull(17) ? null : r.GetFieldValue<DateTimeOffset>(17), r.IsDBNull(18) ? null : r.GetFieldValue<DateTimeOffset>(18),
        r.GetString(19), r.IsDBNull(20) ? null : r.GetString(20));

    internal static string LevelName(JobLogLevel level) => level switch
    {
        JobLogLevel.Info => "info",
        JobLogLevel.Warning => "warning",
        JobLogLevel.Error => "error",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
    };

    private static JobLogLevel ParseLevel(string name) => name switch
    {
        "warning" => JobLogLevel.Warning,
        "error" => JobLogLevel.Error,
        _ => JobLogLevel.Info,
    };
}
