using Npgsql;
using NpgsqlTypes;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// A claimed job (ADR 0018 §2). <paramref name="lockConnection"/> holds the job's advisory lock and nothing else; writes use pooled connections
/// and are fenced by <c>lease_owner</c> and <c>attempt</c>, so a write after a takeover changes nothing and raises <see cref="LeaseLostException"/>.
/// </summary>
internal sealed class PostgresJobLease(NpgsqlDataSource dataSource, NpgsqlConnection lockConnection, JobRecord job, string workerId, TimeSpan lease)
    : IJobLease
{
    private const string Fence = "j.id = @id AND j.lease_owner = @owner AND j.attempt = @attempt AND j.state = 'running'";

    private int _disposed;

    public JobRecord Job { get; } = job;

    public async Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken)
    {
        await using var command = Fenced($"UPDATE ops.job j SET lease_until = now() + @lease WHERE {Fence} RETURNING j.cancel_requested_at IS NOT NULL");
        command.Parameters.AddWithValue("lease", lease);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result switch
        {
            null => LeaseStatus.Lost,
            true => LeaseStatus.CancelRequested,
            _ => LeaseStatus.Held,
        };
    }

    public async Task ReportAsync(JobProgress progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        await using var command = Fenced($"""
            UPDATE ops.job j SET step = @step, bytes_done = @done, bytes_total = @total, rows = @rows WHERE {Fence}
            """);
        command.Parameters.AddWithValue("step", Cut(progress.Step, 100));
        command.Parameters.AddWithValue("done", Math.Max(0, progress.BytesDone));
        command.Parameters.AddWithValue("total", (object?)progress.BytesTotal ?? DBNull.Value);
        command.Parameters.AddWithValue("rows", Math.Max(0, progress.Rows));
        await ExecuteFencedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task StepDoneAsync(string stepName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);
        await using var command = Fenced($"""
            UPDATE ops.job j SET completed_steps = CASE WHEN @step = ANY (j.completed_steps) THEN j.completed_steps
                                                       ELSE array_append(j.completed_steps, @step) END
            WHERE {Fence}
            """);
        command.Parameters.AddWithValue("step", Cut(stepName, 100));
        await ExecuteFencedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetResultAsync(string result, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        await using var command = Fenced($"UPDATE ops.job j SET result = @result WHERE {Fence}");
        command.Parameters.Add(new NpgsqlParameter("result", NpgsqlDbType.Jsonb) { Value = result });
        await ExecuteFencedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        await using var command = Fenced($"""
            WITH added AS (
                INSERT INTO ops.job_log (job_id, at, level, message)
                SELECT j.id, now(), @level, @message FROM ops.job j WHERE {Fence}
                RETURNING job_id)
            DELETE FROM ops.job_log l
            WHERE l.job_id IN (SELECT job_id FROM added)
              AND l.sequence <= (SELECT sequence FROM ops.job_log WHERE job_id = @id ORDER BY sequence DESC OFFSET @keep LIMIT 1)
            """);
        command.Parameters.AddWithValue("level", PostgresJobQueue.LevelName(level));
        command.Parameters.AddWithValue("message", JobLogText.Clean(message));
        // The new line is not visible to the DELETE's subquery (same statement), so keep one fewer of the old ones.
        command.Parameters.AddWithValue("keep", JobLogText.MaxLines - 1);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken)
    {
        await using var command = Fenced($"SELECT j.encrypted_payload FROM ops.job j WHERE {Fence}");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) throw new LeaseLostException(Job.Id);
        return reader.IsDBNull(0) ? null : reader.GetFieldValue<byte[]>(0);
    }

    public async Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (!JobStates.CanMove(JobState.Running, outcome.State) || outcome.State is JobState.Running or JobState.Queued)
        {
            throw new InvalidOperationException($"A run cannot end as {outcome.State}.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var complete = new NpgsqlCommand($"""
            UPDATE ops.job j SET state = @state, error_code = @code, finished_at = now(), encrypted_payload = NULL, lease_owner = NULL, lease_until = NULL
            WHERE {Fence}
            """, connection, tx))
        {
            Bind(complete.Parameters);
            complete.Parameters.AddWithValue("state", outcome.State.Name());
            complete.Parameters.AddWithValue("code", (object?)outcome.ErrorCode ?? DBNull.Value);
            if (await complete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0) throw new LeaseLostException(Job.Id);
        }

        await using (var log = new NpgsqlCommand("""
            INSERT INTO ops.job_log (job_id, at, level, message) VALUES (@id, now(), @level, @message)
            """, connection, tx))
        {
            log.Parameters.AddWithValue("id", Job.Id);
            log.Parameters.AddWithValue("level", outcome.State == JobState.Succeeded ? "info" : "warning");
            log.Parameters.AddWithValue("message", $"State running → {outcome.State.Name()}{(outcome.ErrorCode is null ? "" : $" ({outcome.ErrorCode})")}.");
            await log.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (outcome.State != JobState.Succeeded)
        {
            // Rule job-chain-v1: the rest of the chain can never start.
            await using var rest = new NpgsqlCommand("""
                WITH moved AS (
                    UPDATE ops.job SET state = 'cancelled', error_code = 'earlier_job_failed', finished_at = now(), encrypted_payload = NULL
                    WHERE chain_id = @chain AND chain_order > @order AND state = 'queued'
                    RETURNING id)
                INSERT INTO ops.job_log (job_id, at, level, message)
                SELECT id, now(), 'warning', 'State queued → cancelled (earlier_job_failed).' FROM moved
                """, connection, tx);
            rest.Parameters.AddWithValue("chain", Job.ChainId);
            rest.Parameters.AddWithValue("order", Job.ChainOrder);
            await rest.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        await using var command = Fenced($"""
            WITH released AS (
                UPDATE ops.job j SET state = 'queued', lease_owner = NULL, lease_until = NULL WHERE {Fence} RETURNING j.id)
            INSERT INTO ops.job_log (job_id, at, level, message)
            SELECT id, now(), 'info', 'State running → queued (released by a stopping worker).' FROM released
            """);
        await ExecuteFencedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try
        {
            // Kit rule 17: the lock is released explicitly, not left to the connection's end.
            await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(@c, hashtext(@id::text))", lockConnection);
            unlock.Parameters.AddWithValue("c", PostgresJobQueue.JobLockClass);
            unlock.Parameters.AddWithValue("id", Job.Id);
            await unlock.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (NpgsqlException)
        {
            // The connection is gone, and its session lock with it.
        }
        finally
        {
            await lockConnection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private NpgsqlCommand Fenced(string sql)
    {
        var command = dataSource.CreateCommand(sql);
        Bind(command.Parameters);
        return command;
    }

    private void Bind(NpgsqlParameterCollection parameters)
    {
        parameters.AddWithValue("id", Job.Id);
        parameters.AddWithValue("owner", workerId);
        parameters.AddWithValue("attempt", Job.Attempt);
    }

    private async Task ExecuteFencedAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0) throw new LeaseLostException(Job.Id);
    }

    private async Task EnsureHeldAsync(CancellationToken cancellationToken)
    {
        await using var command = Fenced($"SELECT EXISTS (SELECT 1 FROM ops.job j WHERE {Fence})");
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!) throw new LeaseLostException(Job.Id);
    }

    private static string Cut(string text, int max) => JobLogText.Clean(text) is var clean && clean.Length > max ? clean[..max] : clean;
}
