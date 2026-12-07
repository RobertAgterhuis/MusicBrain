namespace Sonstellation.Api.Contracts;

/// <summary>D-50 / ADR 0018: a worker job. Kind download | import | maintenance | update-check, or probe | first-admin (setup, slice 4.2); source musicbrainz | wikimedia | discogs (none for maintenance, update-check and the setup kinds); state queued | running | succeeded | failed | cancelled; step as the worker reports it (e.g. fetch:mbdump.tar.bz2, import:apply, done); errorCode a stable code (disk_space, checksum_mismatch, …), never a message; cancelRequested once an administrator asked to cancel.</summary>
public sealed record JobDto(
    Guid Id,
    Guid ChainId,
    int ChainOrder,
    string Kind,
    string? Source,
    string State,
    string? Step,
    long BytesDone,
    long? BytesTotal,
    long Rows,
    int Attempt,
    string? ErrorCode,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    bool CancelRequested);

/// <summary>A chain of jobs in chain order (rule job-chain-v2). State: failed or cancelled when a job ended so, running while one runs, succeeded when all did, else queued.</summary>
public sealed record JobChainDto(Guid ChainId, string State, string RequestedBy, DateTimeOffset CreatedAt, IReadOnlyList<JobDto> Jobs);

/// <summary>One line of a job's log (the worker keeps the last 500); level info | warning | error.</summary>
public sealed record JobLogLineDto(long Sequence, DateTimeOffset At, string Level, string Message);

/// <summary>A job with its last log lines, oldest first.</summary>
public sealed record JobDetailDto(JobDto Job, IReadOnlyList<JobLogLineDto> Log);
