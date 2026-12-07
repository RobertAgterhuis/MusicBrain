using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ports;

// D-50 / ADR 0018: the worker's job queue in schema ops. The API enqueues and reads; only the worker moves a job's state.

/// <summary>A stored job. <see cref="Payload"/> and <see cref="Result"/> are JSON without secrets; an encrypted payload is never read here.</summary>
public sealed record JobRecord(
    Guid Id,
    Guid ChainId,
    int ChainOrder,
    JobKind Kind,
    DataSource? Source,
    JobState State,
    string? Step,
    IReadOnlyList<string> CompletedSteps,
    long BytesDone,
    long? BytesTotal,
    long Rows,
    int Attempt,
    string? ErrorCode,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    DateTimeOffset? LeaseUntil,
    DateTimeOffset? CancelRequestedAt,
    string Payload,
    string? Result);

/// <summary>A job to enqueue. <see cref="EncryptedPayload"/> is output of <see cref="IJobPayloadProtector"/>, wiped when the job finishes.</summary>
public sealed record NewJob(JobPlan Plan, string Payload, byte[]? EncryptedPayload = null);

public enum JobLogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>One line of a job's log (at most <c>500</c> per job are kept).</summary>
public sealed record JobLogLine(long Sequence, DateTimeOffset At, JobLogLevel Level, string Message);

/// <summary>Progress as the worker reports it: a step name, bytes for downloads, rows for imports.</summary>
public sealed record JobProgress(string Step, long BytesDone = 0, long? BytesTotal = null, long Rows = 0);

/// <summary>What a heartbeat found: the lease is still ours, an administrator asked to cancel, or another worker owns the job now.</summary>
public enum LeaseStatus
{
    Held,
    CancelRequested,
    Lost,
}

/// <summary>How a run ended.</summary>
public sealed record JobOutcome(JobState State, string? ErrorCode)
{
    public static JobOutcome Succeeded { get; } = new(JobState.Succeeded, null);

    public static JobOutcome Failed(string errorCode) => new(JobState.Failed, errorCode);

    public static JobOutcome Cancelled(string errorCode) => new(JobState.Cancelled, errorCode);
}

/// <summary>The result of an administrator's cancel request.</summary>
public enum CancelRequest
{
    NotFound,
    AlreadyFinished,
    Requested,
}

/// <summary>The job queue (ADR 0018 §2).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "It is a queue of jobs; ADR 0018 names the port IJobQueue.")]
public interface IJobQueue
{
    /// <summary>Stores a chain of jobs, all queued, in one transaction; returns the chain id. Refused (null) while another chain is unfinished.</summary>
    Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken);

    /// <summary>
    /// Claims the next ready job (every earlier job of its chain succeeded) with <c>FOR UPDATE SKIP LOCKED</c> and a lease: a queued job, or a
    /// running one whose lease expired (a takeover; the attempt goes up). Null when there is nothing to do.
    /// </summary>
    Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>As <see cref="ClaimAsync"/>, only jobs of one lane (rule job-lane-v1).</summary>
    Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken);

    /// <summary>
    /// Stores one control-lane job (rule job-lane-v1) as a chain of its own. Refused (null) while a job of the same kind is queued or running;
    /// the data chain does not block it. With <paramref name="audit"/> the audit row lands in the same transaction as the job, or not at all.
    /// </summary>
    Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken);

    /// <summary>
    /// Rule first-admin-run-v1: wipes the encrypted payload of jobs that have been queued since before <paramref name="queuedBefore"/> (a
    /// password must not lie in the database while no worker comes for it). The job stays queued — only the worker changes a job's state — and
    /// fails with <c>payload_expired</c> when a worker claims it. Returns how many were wiped.
    /// </summary>
    Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken);

    /// <summary>Every job of the chains that still hold a queued or running job of <paramref name="lane"/>, oldest chain first, jobs in chain order.</summary>
    Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken);

    /// <summary>As <see cref="ListRecentAsync"/>, only chains of one lane: the other lane's jobs never push a chain out of the window.</summary>
    Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken);

    /// <summary>The most recently created job of a kind, or null.</summary>
    Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken);

    /// <summary>Whether a data-lane job is queued or running.</summary>
    Task<bool> DataJobsActiveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Worker housekeeping: queued jobs with a cancel request, and queued jobs behind a failed or cancelled one, become cancelled. Returns how
    /// many moved.
    /// </summary>
    Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// API: records an administrator's cancel request, with its audit row in the same transaction (only when it was newly requested); the
    /// worker applies it (only the worker changes a job's state).
    /// </summary>
    Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>
    /// Worker housekeeping (processing register): deletes chains whose jobs are all final and finished before <paramref name="olderThan"/>,
    /// with their log lines. Returns the number of jobs deleted.
    /// </summary>
    Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);

    Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>The jobs of the most recent chains, newest chain first, jobs in chain order.</summary>
    Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken);

    Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken);

    /// <summary>The last <paramref name="lines"/> log lines of a job, oldest first.</summary>
    Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken);
}

/// <summary>
/// A claimed job. Every write is fenced by the lease (worker id and attempt): after a takeover the old holder's writes change nothing and
/// fail with <see cref="LeaseLostException"/>. Disposing releases the job lock that keeps a second process from running the same job.
/// </summary>
public interface IJobLease : IAsyncDisposable
{
    JobRecord Job { get; }

    /// <summary>Renews the lease; tells whether to go on.</summary>
    Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken);

    Task ReportAsync(JobProgress progress, CancellationToken cancellationToken);

    /// <summary>Records a finished step; a resumed run skips it (steps are idempotent, ADR 0014).</summary>
    Task StepDoneAsync(string stepName, CancellationToken cancellationToken);

    /// <summary>Stores the job's result (JSON without secrets) for the next job of the chain, e.g. the downloaded path.</summary>
    Task SetResultAsync(string result, CancellationToken cancellationToken);

    Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken);

    /// <summary>The encrypted payload (fenced by the lease), or null when the job has none; it is wiped when the job ends.</summary>
    Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken);

    /// <summary>Ends the run; the encrypted payload is wiped in the same transaction. A failure or cancel also cancels the queued rest of the chain.</summary>
    Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken);

    /// <summary>Graceful shutdown: running → queued, so the next worker resumes at the last finished step without waiting for the lease.</summary>
    Task ReleaseAsync(CancellationToken cancellationToken);
}

/// <summary>Raised by a fenced write when another worker owns the job now.</summary>
public sealed class LeaseLostException(Guid jobId) : Exception($"Job {jobId}: the lease is held by another worker.");

/// <summary>
/// Files a job leaves behind (review 4.1, M4). Called while the job is still held, just before its outcome is written — succeeded, failed, or
/// cancelled by an administrator; never on a shutdown release or a lost lease, whose files the next holder resumes. The processor ignores its
/// errors: clean-up never changes how a job ends.
/// </summary>
public interface IJobCleanup
{
    Task BeforeEndAsync(IJobLease lease, JobOutcome outcome, CancellationToken cancellationToken);
}

/// <summary>A job runner per kind (ADR 0018 §3).</summary>
public interface IJobRunner
{
    JobKind Kind { get; }

    Task RunAsync(IJobLease lease, CancellationToken cancellationToken);
}

/// <summary>Raised by a runner to end the job as failed with a stable code; <see cref="Exception.Message"/> goes to the job log, so it is our own text.</summary>
public sealed class JobFailedException(string errorCode, string message) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}

/// <summary>Free bytes on the file system holding a path, and which file system that is (rule disk-check-v2).</summary>
public interface IDiskSpace
{
    long FreeBytes(string path);

    /// <summary>An identity of the file system holding <paramref name="path"/>; two paths with the same identity share their free space. Null when unknown.</summary>
    string? FileSystemId(string path);

    /// <summary>The size of the file system holding <paramref name="path"/> (for the admin screen); null when unknown.</summary>
    long? TotalBytes(string path) => null;
}

/// <summary>Encrypts a job payload that holds a secret (ADR 0018 §5: the first admin's password), with a purpose per job kind.</summary>
public interface IJobPayloadProtector
{
    byte[] Protect(string purpose, string plaintext);

    string Unprotect(string purpose, byte[] ciphertext);
}

/// <summary>Database maintenance after an import (D-54, slice 4.4): VACUUM (ANALYZE) of the catalogue, REINDEX above a bloat threshold.</summary>
public interface IDatabaseMaintenance
{
    Task RunAsync(IJobLease lease, CancellationToken cancellationToken);
}

/// <summary>
/// The installation row (ADR 0018 §2): its phase, when setup completed, whether it was adopted (rule installation-v2), and when the first
/// administrator's account was ready (rule first-admin-run-v1; null until then).
/// </summary>
public sealed record InstallationState(InstallationPhase Phase, DateTimeOffset? CompletedAt, bool Adopted, DateTimeOffset? AdminCreatedAt);

/// <summary>D-49 / ADR 0018 §2, §6: the installation's setup phase. Forward only (rule installation-v2; the database enforces it as well).</summary>
public interface IInstallationStore
{
    Task<InstallationState> GetAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="change"/> while setup is not completed and keeps it from completing until the change is done (several changes may
    /// run side by side; a completion waits for them). False, and nothing run, when setup is completed.
    /// </summary>
    Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken);

    /// <summary>not_started → in_progress (a setup chain starts). Staying in a later phase is harmless.</summary>
    Task MarkInProgressAsync(CancellationToken cancellationToken);

    /// <summary>
    /// → completed with <paramref name="audit"/> in the same transaction, when <paramref name="ready"/> says so (rule setup-finish-v1), asked
    /// while no change runs and none can start. True when setup is completed afterwards; an installation already completed is not asked and
    /// not audited again.
    /// </summary>
    Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>Rule first-admin-run-v1: records that the first administrator's account is ready. Once; the first moment stays.</summary>
    Task RecordAdminCreatedAsync(CancellationToken cancellationToken);

    /// <summary>Rule installation-v2: completes a not-started installation whose catalogue already holds a MusicBrainz import; true when it did now.</summary>
    Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken);

    /// <summary>Whether a MusicBrainz import has ever completed (the catalogue is there).</summary>
    Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken);
}

/// <summary>How a scheduled enqueue went (rule update-check-schedule-v1).</summary>
public enum ScheduledEnqueue
{
    /// <summary>Not due yet, or another worker holds the schedule right now.</summary>
    NotDue,

    /// <summary>Setup is not complete: nothing is scheduled before it (D-49).</summary>
    SetupIncomplete,

    /// <summary>Another chain is unfinished; the schedule moved on by the retry delay.</summary>
    Busy,

    Enqueued,
}

/// <summary>A schedule row of <c>ops.schedule</c>: when it runs next and when it last enqueued.</summary>
public sealed record ScheduleState(string Name, DateTimeOffset NextRunAt, DateTimeOffset? LastRunAt);

/// <summary>
/// The jobs the API and the worker enqueue with more than a bare chain (slices 4.3, 4.4): an audited chain, a scheduled chain, and the
/// newest finished jobs per kind and source for the admin screen.
/// </summary>
public interface IJobHistory
{
    /// <summary>
    /// Like <see cref="IJobQueue.EnqueueChainAsync"/>, with the administrator's audit row written in the same transaction (FR-110); null (and no
    /// audit row) while another chain is unfinished.
    /// </summary>
    Task<Guid?> EnqueueAuditedChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>
    /// The worker's schedule (rule update-check-schedule-v1), in one transaction: when <paramref name="schedule"/> is due and setup is complete,
    /// enqueue <paramref name="job"/> as a chain of one and move the schedule <paramref name="interval"/> on; when another chain is unfinished, move
    /// it <paramref name="retry"/> on instead. Two workers never enqueue the same run (the schedule row is locked, others skip it).
    /// </summary>
    Task<ScheduledEnqueue> EnqueueIfDueAsync(string schedule, NewJob job, string requestedBy, TimeSpan interval, TimeSpan retry,
        CancellationToken cancellationToken);

    Task<ScheduleState?> GetScheduleAsync(string schedule, CancellationToken cancellationToken);

    /// <summary>
    /// Per kind and source, the newest job that ran and ended (succeeded, failed, or cancelled while running; a job cancelled before it started
    /// is skipped); with <paramref name="succeededOnly"/>, the newest that succeeded.
    /// </summary>
    Task<IReadOnlyList<JobRecord>> LatestFinishedAsync(bool succeededOnly, CancellationToken cancellationToken);
}

/// <summary>The newest published release of a source, as an update check last saw it. On a failed check the last good answer is kept.</summary>
public sealed record SourceCheck(
    DataSource Source,
    string? AvailableVersion,
    long? AvailableBytes,
    DateTimeOffset? AvailableSeenAt,
    DateTimeOffset CheckedAt,
    string? ErrorCode);

/// <summary>What the last completed import of a source applied (<c>ingest.import_run</c>): its release as the pipeline recorded it, and when.</summary>
public sealed record InstalledRelease(DataSource Source, string SourceVersion, DateTimeOffset ImportedAt);

/// <summary>
/// The worker's last look at its disks (the API cannot see them): free and total bytes of the data folder's and the database's file systems,
/// whether they are one (rule disk-check-v2), and whether they live on a virtual disk that only grows (Docker Desktop, WSL 2: ADR 0018 M3).
/// </summary>
public sealed record DiskProbe(
    DateTimeOffset ProbedAt,
    long DataFreeBytes,
    long? DataTotalBytes,
    long? DatabaseFreeBytes,
    long? DatabaseTotalBytes,
    bool Shared,
    bool VirtualDisk);

/// <summary>The worker measures its disks for <see cref="DiskProbe"/>.</summary>
public interface IWorkerDiskProbe
{
    DiskProbe Probe(DateTimeOffset at);
}

/// <summary>Source and disk status for the admin screen (slices 4.3, 4.4): written by the worker, read by the API.</summary>
public interface IOpsStatusStore
{
    /// <summary>Stores a check; with an error code the last good available release stays as it was.</summary>
    Task SaveSourceCheckAsync(SourceCheck check, CancellationToken cancellationToken);

    Task<IReadOnlyList<SourceCheck>> GetSourceChecksAsync(CancellationToken cancellationToken);

    /// <summary>Per source, the newest completed import.</summary>
    Task<IReadOnlyList<InstalledRelease>> GetInstalledAsync(CancellationToken cancellationToken);

    Task SaveDiskProbeAsync(DiskProbe probe, string workerId, CancellationToken cancellationToken);

    Task<DiskProbe?> GetDiskProbeAsync(CancellationToken cancellationToken);

    /// <summary>The size of the database on disk (<c>pg_database_size</c>).</summary>
    Task<long> GetDatabaseBytesAsync(CancellationToken cancellationToken);
}
