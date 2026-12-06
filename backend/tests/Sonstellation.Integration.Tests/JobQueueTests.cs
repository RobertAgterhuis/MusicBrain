using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0018 §2 on a throwaway PostgreSQL 19: enqueue, claim (SKIP LOCKED + job lock), lease takeover, fencing, cancel, logs, installation, grants.</summary>
[Trait("Category", "Docker")]
public sealed class JobQueueTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(60);

    private IJobQueue Queue => db.Services.GetRequiredService<IJobQueue>();

    public async Task InitializeAsync()
    {
        await using var scope = db.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
        await ExecuteAsync("DELETE FROM ops.job");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_chain_is_stored_queued_in_order_and_a_second_waits_until_it_is_finished()
    {
        var chain = await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);

        var jobs = await Queue.GetChainAsync(chain!.Value, CancellationToken.None);
        Assert.Equal([JobKind.Download, JobKind.Import, JobKind.Maintenance], jobs.Select(j => j.Kind));
        Assert.All(jobs, j => Assert.Equal((JobState.Queued, "robert", 0), (j.State, j.RequestedBy, j.Attempt)));
        Assert.Null(await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None));

        await ExecuteAsync("UPDATE ops.job SET state = 'succeeded'");
        Assert.NotNull(await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None));
    }

    [Fact]
    public async Task Only_the_first_unfinished_job_of_a_chain_can_be_claimed()
    {
        var chain = (await Queue.EnqueueChainAsync(Chain(DataSource.MusicBrainz), "robert", CancellationToken.None))!.Value;

        await using (var first = await Queue.ClaimAsync("w1", Lease, CancellationToken.None))
        {
            Assert.Equal(0, first!.Job.ChainOrder);
            Assert.Equal((JobState.Running, 1), (first.Job.State, first.Job.Attempt));
            Assert.Null(await Queue.ClaimAsync("w2", Lease, CancellationToken.None));
            await first.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None);
        }

        await using var second = await Queue.ClaimAsync("w2", Lease, CancellationToken.None);
        Assert.Equal(1, second!.Job.ChainOrder);
        Assert.Equal(chain, second.Job.ChainId);
    }

    [Fact]
    public async Task Concurrent_workers_never_claim_the_same_job()
    {
        for (var i = 0; i < 12; i++) await InsertSingleJobChainAsync();

        // SKIP LOCKED: a claim that finds every candidate locked by another claim returns nothing, and its worker tries again later.
        var leases = (await Task.WhenAll(Enumerable.Range(0, 20).Select(i => ClaimWithRetriesAsync($"w{i}")))).ToList();
        try
        {
            var claimed = leases.Where(l => l is not null).Select(l => l!.Job.Id).ToList();
            Assert.Equal(12, claimed.Count);
            Assert.Equal(12, claimed.Distinct().Count());
        }
        finally
        {
            foreach (var lease in leases.Where(l => l is not null)) await lease!.DisposeAsync();
        }
    }

    [Fact]
    public async Task An_expired_lease_is_taken_over_only_once_its_holder_is_gone_and_the_old_holder_is_fenced_out()
    {
        await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);
        var old = (await Queue.ClaimAsync("w1", Lease, CancellationToken.None))!;
        await old.StepDoneAsync("resolve", CancellationToken.None);
        await old.ReportAsync(new JobProgress("fetch:x", 10, 100), CancellationToken.None);
        await ExecuteAsync("UPDATE ops.job SET lease_until = now() - interval '1 second' WHERE state = 'running'");

        // The holder is alive (its job lock is held): no second process may start the same job.
        Assert.Null(await Queue.ClaimAsync("w2", Lease, CancellationToken.None));

        await old.DisposeAsync(); // the worker dies: its job lock goes
        await using var next = await Queue.ClaimAsync("w2", Lease, CancellationToken.None);

        Assert.NotNull(next);
        Assert.Equal((old.Job.Id, 2, JobState.Running), (next.Job.Id, next.Job.Attempt, next.Job.State));
        Assert.Equal(["resolve"], next.Job.CompletedSteps);
        Assert.Equal(("fetch:x", 10L, 100L), (next.Job.Step, next.Job.BytesDone, next.Job.BytesTotal!.Value));
        Assert.Equal(LeaseStatus.Lost, await old.HeartbeatAsync(CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.ReportAsync(new JobProgress("x"), CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.StepDoneAsync("fetch:x", CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.SetResultAsync("{}", CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.LogAsync(JobLogLevel.Info, "x", CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None));
        await Assert.ThrowsAsync<LeaseLostException>(() => old.ReleaseAsync(CancellationToken.None));
        var log = await Queue.GetLogAsync(next.Job.Id, 50, CancellationToken.None);
        Assert.Contains(log, l => l.Message.Contains("taken over (attempt 2)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_released_job_resumes_at_its_last_finished_step()
    {
        await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);
        await using (var first = await Queue.ClaimAsync("w1", Lease, CancellationToken.None))
        {
            await first!.StepDoneAsync("resolve", CancellationToken.None);
            await first.StepDoneAsync("resolve", CancellationToken.None);
            await first.SetResultAsync("""{"version":"20261201"}""", CancellationToken.None);
            await first.ReleaseAsync(CancellationToken.None);
        }

        await using var again = await Queue.ClaimAsync("w2", Lease, CancellationToken.None);

        Assert.Equal(["resolve"], again!.Job.CompletedSteps);
        Assert.Contains("20261201", again.Job.Result, StringComparison.Ordinal);
        Assert.Equal(2, again.Job.Attempt);
        Assert.Equal(LeaseStatus.Held, await again.HeartbeatAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_failure_cancels_the_rest_of_the_chain_and_wipes_the_encrypted_payload()
    {
        var chain = (await Queue.EnqueueChainAsync(
            [.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}", [1, 2, 3]))], "robert", CancellationToken.None))!.Value;
        await using (var lease = await Queue.ClaimAsync("w1", Lease, CancellationToken.None))
        {
            await lease!.CompleteAsync(JobOutcome.Failed(JobErrorCodes.ChecksumMismatch), CancellationToken.None);
        }

        var jobs = await Queue.GetChainAsync(chain, CancellationToken.None);
        Assert.Equal([JobState.Failed, JobState.Cancelled, JobState.Cancelled], jobs.Select(j => j.State));
        Assert.Equal([JobErrorCodes.ChecksumMismatch, JobErrorCodes.EarlierJobFailed, JobErrorCodes.EarlierJobFailed], jobs.Select(j => j.ErrorCode));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE encrypted_payload IS NOT NULL"));
        Assert.Null(await Queue.ClaimAsync("w1", Lease, CancellationToken.None));
    }

    [Fact]
    public async Task A_run_cannot_end_queued_or_running()
    {
        await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);
        await using var lease = await Queue.ClaimAsync("w1", Lease, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => lease!.CompleteAsync(new JobOutcome(JobState.Queued, null), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => lease!.CompleteAsync(new JobOutcome(JobState.Running, null), CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_requests_are_applied_by_the_worker_to_queued_jobs_and_seen_by_a_running_one()
    {
        var chain = (await Queue.EnqueueChainAsync(Chain(DataSource.MusicBrainz), "robert", CancellationToken.None))!.Value;
        var jobs = await Queue.GetChainAsync(chain, CancellationToken.None);

        Assert.Equal(CancelRequest.NotFound, await Queue.RequestCancelAsync(Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(CancelRequest.Requested, await Queue.RequestCancelAsync(jobs[1].Id, CancellationToken.None));
        Assert.Equal(CancelRequest.Requested, await Queue.RequestCancelAsync(jobs[1].Id, CancellationToken.None));
        Assert.Equal(JobState.Queued, (await Queue.GetAsync(jobs[1].Id, CancellationToken.None))!.State);

        await using (var lease = await Queue.ClaimAsync("w1", Lease, CancellationToken.None))
        {
            Assert.Equal(jobs[0].Id, lease!.Job.Id);
            Assert.Equal(LeaseStatus.Held, await lease.HeartbeatAsync(CancellationToken.None));
            Assert.Equal(CancelRequest.Requested, await Queue.RequestCancelAsync(jobs[0].Id, CancellationToken.None));
            Assert.Equal(LeaseStatus.CancelRequested, await lease.HeartbeatAsync(CancellationToken.None));
            await lease.CompleteAsync(JobOutcome.Cancelled(JobErrorCodes.CancelledByAdmin), CancellationToken.None);
        }

        Assert.Equal(CancelRequest.AlreadyFinished, await Queue.RequestCancelAsync(jobs[0].Id, CancellationToken.None));
        Assert.All((await Queue.GetChainAsync(chain, CancellationToken.None)).Skip(1), j => Assert.Equal(JobState.Cancelled, j.State));
    }

    [Fact]
    public async Task The_sweep_cancels_requested_and_blocked_queued_jobs_with_a_logged_transition()
    {
        var chain = (await Queue.EnqueueChainAsync(Chain(DataSource.MusicBrainz), "robert", CancellationToken.None))!.Value;
        var jobs = await Queue.GetChainAsync(chain, CancellationToken.None);
        await Queue.RequestCancelAsync(jobs[0].Id, CancellationToken.None);

        Assert.Equal(jobs.Count, await Queue.ApplyCancelRequestsAsync(CancellationToken.None));

        var after = await Queue.GetChainAsync(chain, CancellationToken.None);
        Assert.Equal(JobErrorCodes.CancelledByAdmin, after[0].ErrorCode);
        Assert.All(after.Skip(1), j => Assert.Equal(JobErrorCodes.EarlierJobFailed, j.ErrorCode));
        Assert.Contains(await Queue.GetLogAsync(jobs[0].Id, 10, CancellationToken.None), l => l.Message == "State queued → cancelled (cancelled_by_admin).");
        Assert.Equal(0, await Queue.ApplyCancelRequestsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_running_job_with_a_cancel_request_whose_worker_is_gone_is_cancelled_not_resumed()
    {
        await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);
        var lease = (await Queue.ClaimAsync("w1", Lease, CancellationToken.None))!;
        await Queue.RequestCancelAsync(lease.Job.Id, CancellationToken.None);
        await ExecuteAsync("UPDATE ops.job SET lease_until = now() - interval '1 second' WHERE state = 'running'");

        Assert.Equal(0, await Queue.ApplyCancelRequestsAsync(CancellationToken.None));
        Assert.Equal(JobState.Running, (await Queue.GetAsync(lease.Job.Id, CancellationToken.None))!.State); // holder still alive

        await lease.DisposeAsync();
        Assert.Equal(3, await Queue.ApplyCancelRequestsAsync(CancellationToken.None));

        Assert.Equal(JobState.Cancelled, (await Queue.GetAsync(lease.Job.Id, CancellationToken.None))!.State);
        Assert.Null(await Queue.ClaimAsync("w2", Lease, CancellationToken.None));
    }

    [Fact]
    public async Task The_log_keeps_the_last_500_lines_and_cleans_control_characters()
    {
        await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None);
        await using var lease = await Queue.ClaimAsync("w1", Lease, CancellationToken.None);
        for (var i = 0; i < 520; i++) await lease!.LogAsync(JobLogLevel.Info, $"line {i}", CancellationToken.None);
        await lease!.LogAsync(JobLogLevel.Error, "bad\u001b[31m\nline" + new string('x', 600), CancellationToken.None);

        Assert.Equal(500L, await ScalarAsync<long>($"SELECT count(*) FROM ops.job_log WHERE job_id = '{lease.Job.Id}'"));
        var log = await Queue.GetLogAsync(lease.Job.Id, 1000, CancellationToken.None);
        Assert.Equal(500, log.Count);
        Assert.Equal("line 21", log[0].Message);
        Assert.Equal(JobLogLevel.Error, log[^1].Level);
        Assert.StartsWith("bad [31m line", log[^1].Message, StringComparison.Ordinal);
        Assert.Equal(JobLogText.MaxLength, log[^1].Message.Length);
        Assert.Equal(2, (await Queue.GetLogAsync(lease.Job.Id, 2, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task Recent_chains_come_newest_first_with_their_jobs_in_order()
    {
        var first = (await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "a", CancellationToken.None))!.Value;
        await ExecuteAsync("UPDATE ops.job SET state = 'succeeded', created_at = created_at - interval '1 hour'");
        var second = (await Queue.EnqueueChainAsync(Chain(DataSource.Wikimedia), "b", CancellationToken.None))!.Value;

        var recent = await Queue.ListRecentAsync(10, CancellationToken.None);
        var one = await Queue.ListRecentAsync(1, CancellationToken.None);

        Assert.Equal([second, second, second, first, first, first], recent.Select(j => j.ChainId));
        Assert.Equal([0, 1, 2, 0, 1, 2], recent.Select(j => j.ChainOrder));
        Assert.All(one, j => Assert.Equal(second, j.ChainId));
    }

    [Fact]
    public async Task The_installation_moves_forward_only_and_never_leaves_completed()
    {
        await ExecuteAsync("UPDATE ops.installation SET phase = 'in_progress', updated_at = now()");
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET phase = 'not_started'"));
        await ExecuteAsync("UPDATE ops.installation SET phase = 'completed', completed_at = now()");

        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET phase = 'in_progress', completed_at = NULL"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET completed_at = now() + interval '1 day'"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("DELETE FROM ops.installation"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("TRUNCATE ops.installation"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("INSERT INTO ops.installation VALUES (2, 'not_started', NULL, now())"));
        await ExecuteAsync("UPDATE ops.installation SET updated_at = now()"); // staying completed is allowed
        Assert.Equal("completed", await ScalarAsync<string>("SELECT phase FROM ops.installation"));
    }

    [Fact]
    public async Task The_api_role_may_enqueue_read_and_request_a_cancel_but_only_the_worker_role_moves_a_job()
    {
        var chain = (await Queue.EnqueueChainAsync(Chain(DataSource.Discogs), "robert", CancellationToken.None))!.Value;

        await AsRoleAsync("sonstellation_ops_api", $"SELECT count(*) FROM ops.job; SELECT count(*) FROM ops.job_log; SELECT phase FROM ops.installation");
        await AsRoleAsync("sonstellation_ops_api", $"UPDATE ops.job SET cancel_requested_at = now() WHERE chain_id = '{chain}'");
        await AsRoleAsync("sonstellation_ops_api", $"""
            INSERT INTO ops.job (id, chain_id, chain_order, kind, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at, payload)
            VALUES (gen_random_uuid(), gen_random_uuid(), 0, 'maintenance', 'queued', '{"{}"}', 0, 0, 0, 'x', now(), '{"{}"}')
            """);
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_api", "UPDATE ops.job SET state = 'succeeded'"));
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_api", "DELETE FROM ops.job"));
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_api", "INSERT INTO ops.job_log (job_id, at, level, message) SELECT id, now(), 'info', 'x' FROM ops.job LIMIT 1"));
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_api", "UPDATE ops.installation SET updated_at = now()"));
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_api", "SELECT * FROM ops.__ef_migrations_history"));

        await AsRoleAsync("sonstellation_ops_worker", "UPDATE ops.job SET state = 'running', lease_until = now() WHERE chain_order = 0");
        await AsRoleAsync("sonstellation_ops_worker", "INSERT INTO ops.job_log (job_id, at, level, message) SELECT id, now(), 'info', 'x' FROM ops.job LIMIT 1");
        await AsRoleAsync("sonstellation_ops_worker", "UPDATE ops.installation SET updated_at = now()");
        await Assert.ThrowsAsync<PostgresException>(() => AsRoleAsync("sonstellation_ops_worker", "DELETE FROM ops.installation"));
    }

    private async Task<IJobLease?> ClaimWithRetriesAsync(string worker)
    {
        for (var i = 0; i < 20; i++)
        {
            if (await Queue.ClaimAsync(worker, Lease, CancellationToken.None) is { } lease) return lease;
            if (await ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE state = 'queued'") == 0) return null;
            await Task.Delay(20);
        }

        return null;
    }

    private static List<NewJob> Chain(DataSource source) => [.. JobChain.Plan([source]).Select(p => new NewJob(p, "{}"))];

    private Task InsertSingleJobChainAsync() => ExecuteAsync("""
        INSERT INTO ops.job (id, chain_id, chain_order, kind, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at, payload)
        VALUES (gen_random_uuid(), gen_random_uuid(), 0, 'maintenance', 'queued', '{}', 0, 0, 0, 'test', now(), '{}')
        """);

    private async Task AsRoleAsync(string role, string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using (var set = new NpgsqlCommand($"SET LOCAL ROLE {role}", connection, tx)) await set.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand(sql, connection, tx)) await command.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private Task<T> ScalarAsync<T>(string sql) => db.ScalarAsync<T>(sql);
}
