namespace Sonstellation.Domain.Ops;

/// <summary>D-50 / ADR 0018: what a worker job does.</summary>
public enum JobKind
{
    /// <summary>Fetch a source's published files to the data volume (free-disk check, range resume, checksum).</summary>
    Download,

    /// <summary>Run an existing ingest pipeline on downloaded files (ADR 0014).</summary>
    Import,

    /// <summary>Database maintenance after an import, or on an administrator's request (D-54, slice 4.4).</summary>
    Maintenance,

    /// <summary>Compare the installed source releases with the newest published ones (D-53, slice 4.3); reads, never downloads a dump.</summary>
    UpdateCheck,
}

/// <summary>The external sources a chain downloads and imports, in chain order (ADR 0018 §3).</summary>
public enum DataSource
{
    MusicBrainz,
    Wikimedia,
    Discogs,
}

/// <summary>Kit rule 17: the persisted states of a job.</summary>
public enum JobState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>
/// Rule <c>job-state-v1</c> (ADR 0018 §2, kit rule 17): the allowed transitions of a job. A running job goes back to queued only when its
/// worker releases it on a graceful shutdown; a worker that takes over an expired lease moves running → running (a new attempt).
/// Succeeded, failed and cancelled are final.
/// </summary>
public static class JobStates
{
    public const string Version = "job-state-v1";

    public static bool CanMove(JobState from, JobState to) => (from, to) switch
    {
        (JobState.Queued, JobState.Running) => true,
        (JobState.Queued, JobState.Cancelled) => true,
        (JobState.Running, JobState.Running) => true,
        (JobState.Running, JobState.Queued) => true,
        (JobState.Running, JobState.Succeeded) => true,
        (JobState.Running, JobState.Failed) => true,
        (JobState.Running, JobState.Cancelled) => true,
        _ => false,
    };

    public static bool IsFinal(JobState state) => state is JobState.Succeeded or JobState.Failed or JobState.Cancelled;
}

/// <summary>One job of a chain, before it is stored.</summary>
public sealed record JobPlan(int Order, JobKind Kind, DataSource? Source);

/// <summary>
/// Rule <c>job-chain-v2</c> (ADR 0018 §3): a setup or update run is a chain in a fixed order — MusicBrainz → Wikimedia → Discogs → maintenance;
/// per source a download, then its import. Wikimedia comes after the MusicBrainz import because its fetch reads the imported artists.
/// A job may start only when every earlier job of its chain has succeeded; once one fails or is cancelled, the later ones are cancelled.
/// v2 (slices 4.3, 4.4) adds the chains of one job: a maintenance run and an update check, which need no source.
/// </summary>
public static class JobChain
{
    public const string Version = "job-chain-v2";

    private static readonly DataSource[] SourceOrder = [DataSource.MusicBrainz, DataSource.Wikimedia, DataSource.Discogs];

    /// <summary>The chain for the given sources (duplicates ignored, order fixed), ending with maintenance. Empty input → empty chain.</summary>
    public static IReadOnlyList<JobPlan> Plan(IEnumerable<DataSource> sources)
    {
        // A null input throws ArgumentNullException from LINQ itself.
        var wanted = sources.ToHashSet();
        var plan = new List<JobPlan>();
        foreach (var source in SourceOrder.Where(wanted.Contains))
        {
            plan.Add(new JobPlan(plan.Count, JobKind.Download, source));
            plan.Add(new JobPlan(plan.Count, JobKind.Import, source));
        }

        if (plan.Count > 0) plan.Add(new JobPlan(plan.Count, JobKind.Maintenance, null));
        return plan;
    }

    /// <summary>A chain of one job that needs no source: maintenance or an update check. A download or an import always belongs to a source chain.</summary>
    public static IReadOnlyList<JobPlan> Alone(JobKind kind) => kind is JobKind.Maintenance or JobKind.UpdateCheck
        ? [new JobPlan(0, kind, null)]
        : throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only maintenance and update checks run alone.");

    /// <summary>Whether a job may start: every earlier job of the chain has succeeded.</summary>
    public static bool IsReady(IEnumerable<JobState> earlier)
    {
        return earlier.All(s => s == JobState.Succeeded);
    }

    /// <summary>Whether a queued job can never start: an earlier job of its chain failed or was cancelled.</summary>
    public static bool IsBlocked(IEnumerable<JobState> earlier)
    {
        return earlier.Any(s => s is JobState.Failed or JobState.Cancelled);
    }
}

/// <summary>
/// The stable error codes a job ends with (ADR 0018). The API shows only these, never an exception message: a message can carry a path, a
/// host or a server's text.
/// </summary>
public static class JobErrorCodes
{
    public const string DiskSpace = "disk_space";
    public const string ChecksumMismatch = "checksum_mismatch";
    public const string ChecksumMissing = "checksum_missing";
    public const string HostNotAllowed = "host_not_allowed";
    public const string FileTooLarge = "file_too_large";
    public const string SourceUnavailable = "source_unavailable";

    /// <summary>An update check of one source ended in an error nobody foresaw; the other sources were still checked (slice 4.3).</summary>
    public const string CheckFailed = "check_failed";
    public const string ArchiveInvalid = "archive_invalid";
    public const string ImportFailed = "import_failed";

    /// <summary>Rule delete-guard-v1: the import would delete more than 5 % of the artists or relations; rolled back (override: allowLargeDelete).</summary>
    public const string DeleteGuard = "delete_guard";
    public const string ConfigurationMissing = "configuration_missing";
    public const string CancelledByAdmin = "cancelled_by_admin";
    public const string EarlierJobFailed = "earlier_job_failed";
    public const string Unexpected = "unexpected";
}
