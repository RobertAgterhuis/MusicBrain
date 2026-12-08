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
    bool AdminCreated,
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

    /// <summary>The first administrator exists already (the account is on record, rule first-admin-run-v1).</summary>
    public sealed record AlreadyCreated : SetupAdminRequest;

    /// <summary>A first-admin job is queued or running.</summary>
    public sealed record Busy : SetupAdminRequest;

    public sealed record Queued(Guid JobId) : SetupAdminRequest;
}

/// <summary>
/// D-49 / D-51 / D-52: the first-run setup's use cases. The API answers them only to a local client while setup is not completed (rule
/// setup-access-v3, checked at the endpoint); every use case checks the phase again here, and every change runs while completion is held out
/// (<see cref="IInstallationStore.WhileOpenAsync"/>), so nothing is written after setup closed. Changes are audited as actor <c>setup</c> (FR-110).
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
        var state = await installation.GetAsync(cancellationToken).ConfigureAwait(false);
        if (state.Phase == InstallationPhase.Completed) throw new SetupClosedException();
        var phase = state.Phase;
        // Rule first-admin-run-v1: the screen polls this while it is open, so a password never waits in the queue for long after its hour,
        // also while the worker is down. (The worker fails such a job with payload_expired when it comes back.)
        await queue.WipeWaitingSecretsAsync(time.GetUtcNow() - FirstAdminRun.PayloadLifetime, cancellationToken).ConfigureAwait(false);
        var adminCreated = state.AdminCreatedAt is not null;
        var probe = await queue.GetLatestAsync(JobKind.Probe, cancellationToken).ConfigureAwait(false);
        var probeResult = probe is { State: JobState.Succeeded } ? ProbeResult.FromJson(probe.Result) : null;
        var download = await queue.GetLatestAsync(JobKind.Download, cancellationToken).ConfigureAwait(false);
        var chain = download is null ? [] : await queue.GetChainAsync(download.ChainId, cancellationToken).ConfigureAwait(false);
        var current = chain.FirstOrDefault(j => j.State == JobState.Running) ?? chain.LastOrDefault(j => j.State != JobState.Queued);
        var log = current is null ? [] : await queue.GetLogAsync(current.Id, LogLines, cancellationToken).ConfigureAwait(false);
        var admin = await queue.GetLatestAsync(JobKind.FirstAdmin, cancellationToken).ConfigureAwait(false);
        var stored = await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var anthropic = await credentials.GetAsync(CredentialKind.Anthropic, cancellationToken).ConfigureAwait(false);
        return new SetupProgress(phase, probe, probeResult, probeResult is null ? [] : Estimates(probeResult), chain, log, admin, adminCreated,
            !string.IsNullOrEmpty(stored?.Settings.WikimediaContact), anthropic is not null,
            await MissingAsync(adminCreated, cancellationToken).ConfigureAwait(false));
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
        var id = Guid.Empty;
        await WhileOpenAsync(async ct =>
        {
            var latest = await queue.GetLatestAsync(JobKind.Probe, ct).ConfigureAwait(false);
            if (latest is { State: JobState.Queued or JobState.Running }
                || (latest is { State: JobState.Succeeded, FinishedAt: { } finished } && time.GetUtcNow() - finished < ProbeFreshFor))
            {
                id = latest.Id;
                return;
            }

            // A concurrent request may have enqueued one first (then this enqueue is refused): the latest probe serves both.
            await queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), Actor.Display, null, ct).ConfigureAwait(false);
            id = (await queue.GetLatestAsync(JobKind.Probe, ct).ConfigureAwait(false))?.Id
                ?? throw new InvalidOperationException("The probe job vanished.");
        }, cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>Starts the data chain (rule job-chain-v1) for the chosen sources; MusicBrainz is required, Wikimedia needs its contact first.</summary>
    public async Task<SetupStart> StartAsync(IReadOnlyCollection<DataSource> sources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        if (!sources.Contains(DataSource.MusicBrainz)) return new SetupStart.Invalid("musicbrainz_required");
        SetupStart result = new SetupStart.Busy();
        await WhileOpenAsync(async ct =>
        {
            if (sources.Contains(DataSource.Wikimedia)
                && string.IsNullOrEmpty((await settings.GetSettingsAsync(ct).ConfigureAwait(false))?.Settings.WikimediaContact))
            {
                result = new SetupStart.Invalid("wikimedia_contact_missing");
                return;
            }

            // in_progress first: from then on rule installation-v2 never adopts this installation, even when the worker restarts mid-import.
            await installation.MarkInProgressAsync(ct).ConfigureAwait(false);
            var payload = new JobPayload().ToJson();
            var chain = await queue.EnqueueChainAsync([.. JobChain.Plan(sources).Select(p => new NewJob(p, payload))], Actor.Display, ct)
                .ConfigureAwait(false);
            if (chain is { } id) result = new SetupStart.Started(id);
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Stores the Wikimedia contact as an admin setting (audited as actor setup). False when it breaks rule wikimedia-contact-v1.</summary>
    public async Task<bool> SetWikimediaContactAsync(string? contact, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        if (!WikimediaContact.IsValid(contact)) return false;
        await WhileOpenAsync(async ct =>
        {
            for (var attempt = 0; ; attempt++)
            {
                var current = await settings.GetSettingsAsync(ct).ConfigureAwait(false) ?? new StoredSettings(AdminSettings.Defaults, 0, null, null);
                var proposed = current.Settings with { WikimediaContact = contact!.Trim() };
                var changes = AdminSettings.Diff(current.Settings, proposed);
                if (changes.Count == 0) return;
                var at = time.GetUtcNow();
                var saved = await settings.SaveSettingsAsync(proposed, current.Version, Actor, at,
                    [.. changes.Select(c => AuditEntry.Setting(ids.NewId(), at, Actor, c))], ct).ConfigureAwait(false);
                if (saved is not null) return;
                // Someone saved in between (only another setup tab can): read again and apply on top, a few times.
                if (attempt == 2) throw new InvalidOperationException("The settings kept changing while setup saved the Wikimedia contact.");
            }
        }, cancellationToken).ConfigureAwait(false);
        return true;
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
        var changed = false;
        await WhileOpenAsync(async ct =>
        {
            if (secret.Equals(await credentials.GetAsync(kind, ct).ConfigureAwait(false))) return;
            await credentials.SetAsync(kind, secret, AuditEntry.Credential(ids.NewId(), time.GetUtcNow(), Actor, kind, cleared: false), ct)
                .ConfigureAwait(false);
            changed = true;
        }, cancellationToken).ConfigureAwait(false);
        return changed;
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
        SetupAdminRequest result = new SetupAdminRequest.Busy();
        await WhileOpenAsync(async ct =>
        {
            // The record decides, not the last job's state (rule first-admin-run-v1): an account that exists is never made twice, also when
            // its job failed afterwards. Giving up the worker's access is then the worker's own business (SetupAccessRevoker).
            if ((await installation.GetAsync(ct).ConfigureAwait(false)).AdminCreatedAt is not null)
            {
                result = new SetupAdminRequest.AlreadyCreated();
                return;
            }

            if (await queue.GetLatestAsync(JobKind.FirstAdmin, ct).ConfigureAwait(false) is { State: JobState.Queued or JobState.Running }) return;
            var secret = protector.Protect(FirstAdminPurpose, new FirstAdminPayload(FirstAdminRules.Normalise(email!), password!).ToJson());
            var chain = await queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", secret), Actor.Display,
                AuditEntry.FirstAdminRequested(ids.NewId(), time.GetUtcNow(), Actor), ct).ConfigureAwait(false);
            if (chain is null) return;
            var job = await queue.GetLatestAsync(JobKind.FirstAdmin, ct).ConfigureAwait(false);
            result = new SetupAdminRequest.Queued(job?.Id ?? throw new InvalidOperationException("The first-admin job vanished."));
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Rule setup-finish-v2 (D-56): completes setup for good, or names what is missing. What is missing is judged while no change runs and none
    /// can start (the store's exclusive side of <see cref="IInstallationStore.WhileOpenAsync"/>), and the completion is audited with it.
    /// Finishing touches no job: what is left of the chain (Wikimedia, Discogs, maintenance) goes on in its order, and the admin screen shows it.
    /// </summary>
    public async Task<IReadOnlyList<string>> FinishAsync(CancellationToken cancellationToken)
    {
        await RequireOpenAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> missing = [];
        await installation.CompleteAsync(async ct =>
        {
            var state = await installation.GetAsync(ct).ConfigureAwait(false);
            missing = await MissingAsync(state.AdminCreatedAt is not null, ct).ConfigureAwait(false);
            return missing.Count == 0;
        }, AuditEntry.SetupFinished(ids.NewId(), time.GetUtcNow(), Actor), cancellationToken).ConfigureAwait(false);
        return missing;
    }

    private async Task<IReadOnlyList<string>> MissingAsync(bool adminCreated, CancellationToken cancellationToken)
    {
        var unfinished = await queue.ListUnfinishedAsync(JobLane.Data, cancellationToken).ConfigureAwait(false);
        return SetupFinish.Missing(
            await installation.CatalogueImportedAsync(cancellationToken).ConfigureAwait(false),
            unfinished.Any(j => SetupFinish.Holds(j.Kind, j.Source, j.State)),
            adminCreated);
    }

    private async Task<InstallationPhase> RequireOpenAsync(CancellationToken cancellationToken)
    {
        var phase = await GetPhaseAsync(cancellationToken).ConfigureAwait(false);
        return phase == InstallationPhase.Completed ? throw new SetupClosedException() : phase;
    }

    private async Task WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        if (!await installation.WhileOpenAsync(change, cancellationToken).ConfigureAwait(false)) throw new SetupClosedException();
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
