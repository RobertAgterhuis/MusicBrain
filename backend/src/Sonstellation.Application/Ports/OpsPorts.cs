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
    /// the data chain does not block it.
    /// </summary>
    Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, CancellationToken cancellationToken);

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
}

/// <summary>Encrypts a job payload that holds a secret (ADR 0018 §5: the first admin's password), with a purpose per job kind.</summary>
public interface IJobPayloadProtector
{
    byte[] Protect(string purpose, string plaintext);

    string Unprotect(string purpose, byte[] ciphertext);
}

/// <summary>Database maintenance after an import (D-54). Slice 4.1 has the interface only; 4.4 fills it (ANALYZE, REINDEX above a bloat threshold).</summary>
public interface IDatabaseMaintenance
{
    Task RunAsync(IJobLease lease, CancellationToken cancellationToken);
}

/// <summary>The installation row (ADR 0018 §2): its phase, when setup completed, and whether it was adopted (rule installation-v2).</summary>
public sealed record InstallationState(InstallationPhase Phase, DateTimeOffset? CompletedAt, bool Adopted);

/// <summary>D-49 / ADR 0018 §2, §6: the installation's setup phase. Forward only (rule installation-v2; the database enforces it as well).</summary>
public interface IInstallationStore
{
    Task<InstallationState> GetAsync(CancellationToken cancellationToken);

    /// <summary>not_started → in_progress (a setup chain starts). Staying in a later phase is harmless.</summary>
    Task MarkInProgressAsync(CancellationToken cancellationToken);

    /// <summary>→ completed (setup-finish-v1 holds). Idempotent.</summary>
    Task CompleteAsync(CancellationToken cancellationToken);

    /// <summary>Rule installation-v2: completes a not-started installation whose catalogue already holds a MusicBrainz import; true when it did now.</summary>
    Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken);

    /// <summary>Whether a MusicBrainz import has ever completed (the catalogue is there).</summary>
    Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken);
}
