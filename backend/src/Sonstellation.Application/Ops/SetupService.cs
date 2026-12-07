using System.Text.Json;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>Raised when a setup use case runs after setup completed (rule setup-access-v2): the API answers 404, there is nothing to discover.</summary>
public sealed class SetupClosedException() : Exception("Setup is completed.");

/// <summary>One source as the probe found it: the newest release and its exact compressed size, or a stable error code.</summary>
public sealed record ProbeSource(DataSource Source, string? Version, long? Bytes, string? ErrorCode);

/// <summary>
/// The probe job's result (stored in <c>ops.job.result</c>): what each source weighs and how much room the worker's disks have, measured by the
/// worker itself (only it sees the data and database volumes).
/// </summary>
public sealed record ProbeResult(IReadOnlyList<ProbeSource> Sources, long DataFreeBytes, long? DatabaseFreeBytes, bool SharedDisk, DateTimeOffset CheckedAt)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static ProbeResult? FromJson(string? json) => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ProbeResult>(json, Json);
}

/// <summary>Rule setup-disk-estimate-v1 for one selection of sources: what it writes and whether the free space holds it (rule disk-check-v2).</summary>
public sealed record SetupEstimate(IReadOnlyList<DataSource> Sources, DiskDemand Demand, DiskDecision Decision);

/// <summary>Everything the setup screen shows, read in one call (polled every 2 s).</summary>
public sealed record SetupProgress(
    InstallationPhase Phase,
    JobRecord? Probe,
    ProbeResult? ProbeResult,
    IReadOnlyList<SetupEstimate> Estimates,
    IReadOnlyList<JobRecord> Chain,
    IReadOnlyList<JobLogLine> Log,
    JobRecord? Admin,
    bool WikimediaContactSet,
    bool AnthropicKeySet,
    IReadOnlyList<string> Missing);

public abstract record SetupStart
{
    private SetupStart() { }

    /// <summary>A stable code: <c>musicbrainz_required</c> or <c>wikimedia_contact_missing</c>.</summary>
    public sealed record Invalid(string Code) : SetupStart;

    /// <summary>A data chain is already queued or running (one chain at a time, rule job-chain-v1).</summary>
    public sealed record Busy : SetupStart;

    public sealed record Started(Guid ChainId) : SetupStart;
}

public abstract record SetupAdminRequest
{
    private SetupAdminRequest() { }

    public sealed record Invalid(IReadOnlyList<(string Field, string Code)> Errors) : SetupAdminRequest;

    /// <summary>The first administrator exists already (a first-admin job succeeded).</summary>
    public sealed record AlreadyCreated : SetupAdminRequest;

    /// <summary>A first-admin job is queued or running.</summary>
    public sealed record Busy : SetupAdminRequest;

    public sealed record Queued(Guid JobId) : SetupAdminRequest;
}

/// <summary>
/// D-49 / D-51 / D-52: the first-run setup's use cases. The API answers them only to a local client while setup is not completed (rule
/// setup-access-v2, checked at the endpoint); every use case checks the phase again here. Changes are audited as actor <c>setup</c> (FR-110).
/// </summary>
public sealed class SetupService(
    IInstallationStore installation,
    IJobQueue queue,
    IAdminStore settings,
    ICredentialStore credentials,
    IJobPayloadProtector protector,
    IIdGenerator ids,
    TimeProvider time)
{
    /// <summary>Data Protection purpose of the first admin's payload (ADR 0018 §5).</summary>
    public const string FirstAdminPurpose = "setup.first-admin";

    /// <summary>Who setup's changes are audited as: there is no signed-in person yet.</summary>
    public static readonly Actor Actor = new("setup", "setup");

    /// <summary>
    /// A probe younger than this is reused rather than run again: repeated clicks and several tabs cost the sources one round of HEAD requests,
    /// while "Measure again" after freeing space really measures again. The setup screen measures by itself when its probe is ten minutes old.
    /// </summary>
    public static readonly TimeSpan ProbeFreshFor = TimeSpan.FromSeconds(30);

    public const int LogLines = 8;

    public async Task<InstallationPhase> GetPhaseAsync(CancellationToken cancellationToken) =>
        (await installation.GetAsync(cancellationToken).ConfigureAwait(false)).Phase;

    public async Task<SetupProgress> GetProgressAsync(CancellationToken cancellationToken)
    {
        var phase = await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        var probe = await queue.GetLatestAsync(JobKind.Probe, cancellationToken).ConfigureAwait(false);
        var probeResult = probe is { State: JobState.Succeeded } ? ProbeResult.FromJson(probe.Result) : null;
        var download = await queue.GetLatestAsync(JobKind.Download, cancellationToken).ConfigureAwait(false);
        var chain = download is null ? [] : await queue.GetChainAsync(download.ChainId, cancellationToken).ConfigureAwait(false);
        var current = chain.FirstOrDefault(j => j.State == JobState.Running) ?? chain.LastOrDefault(j => j.State != JobState.Queued);
        var log = current is null ? [] : await queue.GetLogAsync(current.Id, LogLines, cancellationToken).ConfigureAwait(false);
        var admin = await queue.GetLatestAsync(JobKind.FirstAdmin, cancellationToken).ConfigureAwait(false);
        var stored = await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var anthropic = await credentials.GetAsync(CredentialKind.Anthropic, cancellationToken).ConfigureAwait(false);
        return new SetupProgress(phase, probe, probeResult, probeResult is null ? [] : Estimates(probeResult), chain, log, admin,
            !string.IsNullOrEmpty(stored?.Settings.WikimediaContact), anthropic is not null, await MissingAsync(admin, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Rule setup-disk-estimate-v1 for every selection setup offers: MusicBrainz always, Wikimedia and Discogs each optional. A source the probe
    /// could not size is left out of the selections that name it.
    /// </summary>
    public static IReadOnlyList<SetupEstimate> Estimates(ProbeResult probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var sizes = probe.Sources.Where(s => s.Bytes is not null).ToDictionary(s => s.Source, s => new SourceSize(s.Source, s.Bytes!.Value));
        if (!sizes.ContainsKey(DataSource.MusicBrainz)) return [];
        var spaces = new DiskSpaces(probe.DataFreeBytes, probe.DatabaseFreeBytes, probe.SharedDisk);
        var list = new List<SetupEstimate>();
        foreach (var wikimedia in new[] { false, true })
        {
            foreach (var discogs in new[] { false, true })
            {
                var selected = new List<DataSource> { DataSource.MusicBrainz };
                if (wikimedia) selected.Add(DataSource.Wikimedia);
                if (discogs) selected.Add(DataSource.Discogs);
                if (!selected.All(sizes.ContainsKey)) continue;
                var demand = SetupDiskEstimate.Demand(selected.Select(s => sizes[s]));
                list.Add(new SetupEstimate(selected, demand, DiskCheck.Decide(demand, spaces)));
            }
        }

        return list;
    }

    /// <summary>Starts a probe of the sources and disks, or returns the one that is running or fresh.</summary>
    public async Task<Guid> RequestProbeAsync(CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        var latest = await queue.GetLatestAsync(JobKind.Probe, cancellationToken).ConfigureAwait(false);
        if (latest is { State: JobState.Queued or JobState.Running }
            || (latest is { State: JobState.Succeeded, FinishedAt: { } finished } && time.GetUtcNow() - finished < ProbeFreshFor))
        {
            return latest.Id;
        }

        // A concurrent request may have enqueued one first (then this enqueue is refused): the latest probe serves both.
        await queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), Actor.Display, cancellationToken).ConfigureAwait(false);
        return (await queue.GetLatestAsync(JobKind.Probe, cancellationToken).ConfigureAwait(false))?.Id
            ?? throw new InvalidOperationException("The probe job vanished.");
    }

    /// <summary>Starts the data chain (rule job-chain-v1) for the chosen sources; MusicBrainz is required, Wikimedia needs its contact first.</summary>
    public async Task<SetupStart> StartAsync(IReadOnlyCollection<DataSource> sources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        if (!sources.Contains(DataSource.MusicBrainz)) return new SetupStart.Invalid("musicbrainz_required");
        if (sources.Contains(DataSource.Wikimedia)
            && string.IsNullOrEmpty((await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings.WikimediaContact))
        {
            return new SetupStart.Invalid("wikimedia_contact_missing");
        }

        // in_progress first: from then on rule installation-v2 never adopts this installation, even when the worker restarts mid-import.
        await installation.MarkInProgressAsync(cancellationToken).ConfigureAwait(false);
        var payload = new JobPayload().ToJson();
        var chain = await queue.EnqueueChainAsync([.. JobChain.Plan(sources).Select(p => new NewJob(p, payload))], Actor.Display, cancellationToken)
            .ConfigureAwait(false);
        return chain is { } id ? new SetupStart.Started(id) : new SetupStart.Busy();
    }

    /// <summary>Stores the Wikimedia contact as an admin setting (audited as actor setup). False when it breaks rule wikimedia-contact-v1.</summary>
    public async Task<bool> SetWikimediaContactAsync(string? contact, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        if (!WikimediaContact.IsValid(contact)) return false;
        for (var attempt = 0; ; attempt++)
        {
            var current = await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false) ?? new StoredSettings(AdminSettings.Defaults, 0, null, null);
            var proposed = current.Settings with { WikimediaContact = contact!.Trim() };
            var changes = AdminSettings.Diff(current.Settings, proposed);
            if (changes.Count == 0) return true;
            var at = time.GetUtcNow();
            var saved = await settings.SaveSettingsAsync(proposed, current.Version, Actor, at,
                [.. changes.Select(c => AuditEntry.Setting(ids.NewId(), at, Actor, c))], cancellationToken).ConfigureAwait(false);
            if (saved is not null) return true;
            // Someone saved in between (only another setup tab can): read again and apply on top, a few times.
            if (attempt == 2) throw new InvalidOperationException("The settings kept changing while setup saved the Wikimedia contact.");
        }
    }

    /// <summary>
    /// Stores an external-service key, write-only and encrypted (ADR 0009), audited as actor setup. Only the Anthropic key is asked for during
    /// setup: the OpenAI-compatible provider also needs its base URL, models and allowed hosts, which belong on the admin screen. An empty value
    /// is a skip. Returns whether anything changed.
    /// </summary>
    public async Task<bool> SetKeyAsync(CredentialKind kind, string? value, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        if (kind != CredentialKind.Anthropic) throw new ArgumentOutOfRangeException(nameof(kind), kind, "Setup asks only for the Anthropic key.");
        if (string.IsNullOrWhiteSpace(value)) return false;
        var secret = Secret.Create(value);
        if (secret.Equals(await credentials.GetAsync(kind, cancellationToken).ConfigureAwait(false))) return false;
        await credentials.SetAsync(kind, secret, AuditEntry.Credential(ids.NewId(), time.GetUtcNow(), Actor, kind, cleared: false), cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// D-51: queues the first-admin job with e-mail and password encrypted (purpose <see cref="FirstAdminPurpose"/>); the worker creates the account
    /// in the identity provider and wipes the payload when the job ends.
    /// </summary>
    public async Task<SetupAdminRequest> CreateAdminAsync(string? email, string? password, string? confirmation, CancellationToken cancellationToken)
    {
        var errors = FirstAdminRules.Validate(email, password, confirmation);
        if (errors.Count > 0) return new SetupAdminRequest.Invalid(errors);
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        var latest = await queue.GetLatestAsync(JobKind.FirstAdmin, cancellationToken).ConfigureAwait(false);
        if (latest is { State: JobState.Succeeded }) return new SetupAdminRequest.AlreadyCreated();
        if (latest is { State: JobState.Queued or JobState.Running }) return new SetupAdminRequest.Busy();
        var secret = protector.Protect(FirstAdminPurpose, new FirstAdminPayload(FirstAdminRules.Normalise(email!), password!).ToJson());
        var chain = await queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", secret), Actor.Display, cancellationToken)
            .ConfigureAwait(false);
        if (chain is null) return new SetupAdminRequest.Busy();
        var job = await queue.GetLatestAsync(JobKind.FirstAdmin, cancellationToken).ConfigureAwait(false);
        return new SetupAdminRequest.Queued(job?.Id ?? throw new InvalidOperationException("The first-admin job vanished."));
    }

    /// <summary>Rule setup-finish-v1: completes setup for good, or names what is missing.</summary>
    public async Task<IReadOnlyList<string>> FinishAsync(CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        var missing = await MissingAsync(await queue.GetLatestAsync(JobKind.FirstAdmin, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);
        if (missing.Count == 0) await installation.CompleteAsync(cancellationToken).ConfigureAwait(false);
        return missing;
    }

    private async Task<IReadOnlyList<string>> MissingAsync(JobRecord? admin, CancellationToken cancellationToken) => SetupFinish.Missing(
        await installation.CatalogueImportedAsync(cancellationToken).ConfigureAwait(false),
        await queue.DataJobsActiveAsync(cancellationToken).ConfigureAwait(false),
        admin is { State: JobState.Succeeded });

    private async Task<InstallationPhase> RequireOpenAsync(CancellationToken cancellationToken)
    {
        var phase = await GetPhaseAsync(cancellationToken).ConfigureAwait(false);
        return phase == InstallationPhase.Completed ? throw new SetupClosedException() : phase;
    }
}

/// <summary>The first-admin job's secret payload; only ever stored encrypted (ADR 0018 §5).</summary>
public sealed record FirstAdminPayload(string Email, string Password)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static FirstAdminPayload FromJson(string json) =>
        JsonSerializer.Deserialize<FirstAdminPayload>(json, Json) is { Email.Length: > 0, Password.Length: > 0 } payload ? payload
            : throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The first-admin payload is incomplete.");

    /// <summary>Never print the password, not even in a debugger or a log of the record.</summary>
    public override string ToString() => $"FirstAdminPayload {{ Email = {Email}, Password = *** }}";
}

/// <summary>
/// Remembers that setup is completed (it never goes back, rule installation-v2), so every request after completion costs no database read;
/// before that, each check reads the row.
/// </summary>
public sealed class InstallationPhaseCache(IInstallationStore installation)
{
    private volatile bool _completed;

    public async Task<InstallationPhase> GetAsync(CancellationToken cancellationToken)
    {
        if (_completed) return InstallationPhase.Completed;
        var phase = (await installation.GetAsync(cancellationToken).ConfigureAwait(false)).Phase;
        if (phase == InstallationPhase.Completed) _completed = true;
        return phase;
    }
}
