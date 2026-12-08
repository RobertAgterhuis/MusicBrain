using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>D-56: which sources are still being added, for every visitor — names only, nothing before setup completed, kept for five seconds.</summary>
public sealed class DataAdditionsReaderTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly Installation _installation = new();
    private readonly Queue _queue = new();
    private readonly Status _status = new();

    private DataAdditionsReader Reader() => new(new InstallationPhaseCache(_installation), _queue, _status, _time);

    private static JobRecord Job(int order, JobKind kind, DataSource? source, JobState state) => new(Guid.NewGuid(), Guid.Empty, order, kind, source, state,
        null, [], 0, null, 0, 0, null, "setup", DateTimeOffset.UnixEpoch, null, null, null, null, "{}", null);

    private void SetupChain(JobState wikimedia, JobState discogs)
    {
        _queue.Unfinished =
        [
            Job(0, JobKind.Download, DataSource.MusicBrainz, JobState.Succeeded), Job(1, JobKind.Import, DataSource.MusicBrainz, JobState.Succeeded),
            Job(2, JobKind.Download, DataSource.Wikimedia, wikimedia), Job(3, JobKind.Import, DataSource.Wikimedia, wikimedia),
            Job(4, JobKind.Download, DataSource.Discogs, discogs), Job(5, JobKind.Import, DataSource.Discogs, discogs),
            Job(6, JobKind.Maintenance, null, JobState.Queued),
        ];
        _status.Installed = [new InstalledRelease(DataSource.MusicBrainz, "v", DateTimeOffset.UnixEpoch)];
    }

    [Fact]
    public async Task Before_setup_is_completed_nothing_is_told_and_nothing_is_read()
    {
        _installation.Phase = InstallationPhase.InProgress;
        SetupChain(JobState.Running, JobState.Queued);

        Assert.Empty(await Reader().GetAsync(default));
        Assert.Equal(0, _queue.Reads);
    }

    [Fact]
    public async Task After_finish_the_sources_of_the_running_chain_that_were_never_imported_are_named_the_moment_setup_completes()
    {
        _installation.Phase = InstallationPhase.InProgress;
        SetupChain(JobState.Running, JobState.Queued);
        var reader = Reader();
        Assert.Empty(await reader.GetAsync(default));

        // The answer from before completion is not kept: the first page after Finish already shows the notice.
        _installation.Phase = InstallationPhase.Completed;
        Assert.Equal([DataSource.Wikimedia, DataSource.Discogs], await reader.GetAsync(default));
    }

    [Fact]
    public async Task The_answer_is_kept_for_five_seconds_and_then_read_again()
    {
        _installation.Phase = InstallationPhase.Completed;
        SetupChain(JobState.Running, JobState.Queued);
        var reader = Reader();
        Assert.Equal([DataSource.Wikimedia, DataSource.Discogs], await reader.GetAsync(default));

        SetupChain(JobState.Succeeded, JobState.Running);
        _status.Installed = [.. _status.Installed, new InstalledRelease(DataSource.Wikimedia, "v", DateTimeOffset.UnixEpoch)];
        _time.Advance(DataAdditionsReader.MaxAge - TimeSpan.FromMilliseconds(1));
        Assert.Equal([DataSource.Wikimedia, DataSource.Discogs], await reader.GetAsync(default));
        Assert.Equal(1, _queue.Reads);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([DataSource.Discogs], await reader.GetAsync(default));
        Assert.Equal(2, _queue.Reads);
    }

    [Fact]
    public async Task An_idle_queue_answers_without_reading_the_installed_releases_and_an_update_of_an_installed_source_is_no_addition()
    {
        _installation.Phase = InstallationPhase.Completed;
        var reader = Reader();
        Assert.Empty(await reader.GetAsync(default));
        Assert.Equal(0, _status.Reads);

        _time.Advance(DataAdditionsReader.MaxAge);
        _queue.Unfinished = [Job(0, JobKind.Download, DataSource.Discogs, JobState.Running), Job(1, JobKind.Import, DataSource.Discogs, JobState.Queued)];
        _status.Installed = [new InstalledRelease(DataSource.Discogs, "20261201", DateTimeOffset.UnixEpoch)];
        Assert.Empty(await reader.GetAsync(default));
        Assert.Equal(1, _status.Reads);
    }

    [Fact]
    public async Task Callers_at_the_same_moment_share_one_read_and_one_that_gives_up_does_not_stop_the_others()
    {
        _installation.Phase = InstallationPhase.Completed;
        SetupChain(JobState.Running, JobState.Queued);
        _queue.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Reader();
        using var impatient = new CancellationTokenSource();

        var first = reader.GetAsync(impatient.Token);
        var second = reader.GetAsync(default);
        await impatient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        _queue.Gate.SetResult();

        Assert.Equal([DataSource.Wikimedia, DataSource.Discogs], await second);
        Assert.Equal(1, _queue.Reads);
    }

    private sealed class Installation : IInstallationStore
    {
        public InstallationPhase Phase { get; set; }

        public Task<InstallationState> GetAsync(CancellationToken cancellationToken) => Task.FromResult(new InstallationState(Phase, null, false, null));

        public Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkInProgressAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, AuditEntry audit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RecordAdminCreatedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Queue : IJobQueue
    {
        public IReadOnlyList<JobRecord> Unfinished { get; set; } = [];
        public int Reads { get; private set; }
        public TaskCompletionSource? Gate { get; set; }

        public async Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken)
        {
            Assert.Equal(JobLane.Data, lane);
            Reads++;
            if (Gate is not null) await Gate.Task;
            return Unfinished;
        }

        public Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Status : IOpsStatusStore
    {
        public IReadOnlyList<InstalledRelease> Installed { get; set; } = [];
        public int Reads { get; private set; }

        public Task<IReadOnlyList<InstalledRelease>> GetInstalledAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Installed);
        }

        public Task SaveSourceCheckAsync(SourceCheck check, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SourceCheck>> GetSourceChecksAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SaveDiskProbeAsync(DiskProbe probe, string workerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DiskProbe?> GetDiskProbeAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetDatabaseBytesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
