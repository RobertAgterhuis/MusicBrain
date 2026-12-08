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

    /// <summary>Setup (slice 4.2): the sizes of the newest published files and the free space of the worker's disks, for the estimate.</summary>
    Probe,

    /// <summary>Setup (slice 4.2, D-51): create the first administrator in Keycloak from an encrypted payload.</summary>
    FirstAdmin,

    /// <summary>Slice 4.9 (D-60): create the sign-in account of an invited person in Keycloak with a temporary password from an encrypted payload.</summary>
    InviteAccount,
}

/// <summary>Which worker loop runs a job: the long data chain, or the short control jobs that must not wait hours behind it.</summary>
public enum JobLane
{
    Data,
    Control,
}

/// <summary>
/// Rule <c>job-lane-v1</c> (ADR 0018 "Slice 4.2"): downloads, imports, maintenance and the update check form the data lane (one chain at a time, rule
/// job-chain-v1); the setup's probe and first-admin jobs form the control lane, which the worker runs beside the data lane so the first
/// administrator is created while a download of hours is still running.
/// </summary>
public static class JobLanes
{
    public const string Version = "job-lane-v1";

    public static JobLane Of(JobKind kind) => kind switch
    {
        JobKind.Download or JobKind.Import or JobKind.Maintenance or JobKind.UpdateCheck => JobLane.Data,
        JobKind.Probe or JobKind.FirstAdmin or JobKind.InviteAccount => JobLane.Control,
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown job kind."),
    };

    /// <summary>
    /// Whether a second job of this kind is refused while one is queued or running. The setup's probe and first administrator are; invitations
    /// are not — an administrator invites several people in a row, and each invitation is a job of its own (slice 4.9).
    /// </summary>
    public static bool OneAtATime(JobKind kind) => kind is JobKind.Probe or JobKind.FirstAdmin;

    /// <summary>The kinds of a lane, in declaration order.</summary>
    public static IReadOnlyList<JobKind> Kinds(JobLane lane) => [.. Enum.GetValues<JobKind>().Where(k => Of(k) == lane)];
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

    /// <summary>First admin (slice 4.2): an account with that user name exists and setup did not create it; it is never taken over.</summary>
    public const string UserExists = "user_exists";

    /// <summary>First admin: the identity provider's password policy refused the password.</summary>
    public const string PasswordPolicy = "password_policy";

    /// <summary>First admin: the identity provider could not be reached or answered with an error.</summary>
    public const string IdentityUnavailable = "identity_unavailable";

    /// <summary>First admin: the identity provider refused the worker's setup credentials (a wrong secret, or access already given up).</summary>
    public const string IdentityRefused = "identity_refused";

    /// <summary>First admin: the account is ready, but the worker's own access to the identity provider could not be taken away.</summary>
    public const string SetupAccessNotRevoked = "setup_access_not_revoked";

    /// <summary>First admin: setup is completed; no administrator is created through it any more.</summary>
    public const string SetupClosed = "setup_closed";

    /// <summary>First admin: the job waited longer for a worker than rule first-admin-run-v1 keeps its password; enter the account again.</summary>
    public const string PayloadExpired = "payload_expired";

    /// <summary>Invitation (slice 4.9): the entry was removed, or the person signed in already; nothing is created.</summary>
    public const string InvitationGone = "invitation_gone";

    /// <summary>
    /// Invitation: a sign-in account with this address exists that the installation did not create and whose address the provider has not
    /// verified; it is never linked to the invitation (it could be anybody's).
    /// </summary>
    public const string AccountNotVerified = "account_not_verified";
}
