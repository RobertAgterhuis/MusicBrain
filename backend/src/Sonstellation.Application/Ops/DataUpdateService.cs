using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>One source on the admin screen's "Source data" card (slice 4.3, D-53).</summary>
public sealed record SourceStatus(
    DataSource Source,
    string? InstalledVersion,
    DateTimeOffset? InstalledReleasedAt,
    DateTimeOffset? ImportedAt,
    string? AvailableVersion,
    DateTimeOffset? AvailableReleasedAt,
    long? AvailableBytes,
    DateTimeOffset? CheckedAt,
    string? CheckError,
    UpdateAdvice Advice,
    string? LastImportError);

/// <summary>
/// What an update of <see cref="Sources"/> needs on the worker's disks (rule disk-check-v2, summed over the sources), and the decision against
/// the worker's last probe. <see cref="Decision"/> is null when it cannot be made: no fresh probe, or a source whose size is not known yet.
/// </summary>
public sealed record UpdateEstimate(IReadOnlyList<DataSource> Sources, DiskDemand? Demand, long? DownloadBytes, DiskDecision? Decision, TimeSpan? Duration);

/// <summary>A source whose newest import rule delete-guard-v1 refused, and the release it refused (rule large-delete-override-v2).</summary>
public sealed record RefusedImport(DataSource Source, string Version);

/// <summary>Everything the "Source data" card shows.</summary>
public sealed record DataStatus(
    IReadOnlyList<SourceStatus> Sources,
    DiskProbe? Disk,
    bool DiskFresh,
    UpdateEstimate Estimate,
    ScheduleState? Schedule,
    DateTimeOffset? LastCheckAt,
    IReadOnlyList<JobRecord> Chain,
    bool ChainRunning,
    IReadOnlyList<RefusedImport> GuardFailures);

public enum UpdateRequestOutcome
{
    Enqueued,

    /// <summary>Another chain is unfinished (one chain at a time).</summary>
    Busy,

    /// <summary>The disks cannot hold the update (rule disk-check-v2 on the worker's last probe).</summary>
    DiskShort,

    /// <summary>The delete guard may only be lifted after a refused import of a chosen source (rule large-delete-override-v2).</summary>
    OverrideNotAllowed,
}

public sealed record UpdateRequestResult(UpdateRequestOutcome Outcome, Guid? ChainId = null, DiskDecision? Disk = null);

/// <summary>
/// Slice 4.3 (D-53: notify, the administrator clicks): the status of each source — installed against published (rule source-release-v2) —, the
/// disk an update needs, and the three administrator actions: update now, check now, and their progress through the job chain. Admin only
/// (ADR 0004 §5, checked again here); every action is audited in the transaction that enqueues it (FR-110).
/// </summary>
public sealed class DataUpdateService(
    IJobQueue queue, IJobHistory history, IOpsStatusStore status, ICallerAccess access, IIdGenerator ids, TimeProvider time)
{
    /// <summary>A probe older than this means the worker is not running: its numbers are shown but nothing is refused on them.</summary>
    public static readonly TimeSpan ProbeFreshFor = TimeSpan.FromMinutes(5);

    public static readonly IReadOnlyList<DataSource> Sources = [DataSource.MusicBrainz, DataSource.Wikimedia, DataSource.Discogs];

    /// <summary>The card's data; the estimate is for <paramref name="chosen"/>, or, when none are named, for every source with an update available.</summary>
    public async Task<DataStatus> GetAsync(IReadOnlyCollection<DataSource>? chosen, CancellationToken cancellationToken)
    {
        await access.RequireAsync(AccessRight.RunDataUpdates, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var installed = (await status.GetInstalledAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(i => i.Source);
        var checks = (await status.GetSourceChecksAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(c => c.Source);
        var finished = await history.LatestFinishedAsync(succeededOnly: false, cancellationToken).ConfigureAwait(false);
        var succeeded = await history.LatestFinishedAsync(succeededOnly: true, cancellationToken).ConfigureAwait(false);
        var guardFailures = GuardFailures(finished);
        var sources = Sources.Select(s => Describe(s, installed.GetValueOrDefault(s), checks.GetValueOrDefault(s), finished, now)).ToList();

        var disk = await status.GetDiskProbeAsync(cancellationToken).ConfigureAwait(false);
        var fresh = disk is not null && now - disk.ProbedAt <= ProbeFreshFor;
        var wanted = chosen is { Count: > 0 } ? Sources.Where(chosen.Contains).ToList()
            : sources.Where(s => s.Advice == UpdateAdvice.UpdateAvailable).Select(s => s.Source).ToList();
        var estimate = Estimate(wanted, sources, fresh ? disk : null, succeeded);

        // The data lane only: a probe or first-admin job (control lane) is neither a running chain nor may it hide one.
        var recent = await queue.ListRecentInLaneAsync(1, JobLane.Data, cancellationToken).ConfigureAwait(false);
        var running = recent.Any(j => j.State is JobState.Queued or JobState.Running);
        var lastCheck = finished.Where(j => j.Kind == JobKind.UpdateCheck).Select(j => j.FinishedAt).Max();
        var schedule = await history.GetScheduleAsync(UpdateSchedule.Name, cancellationToken).ConfigureAwait(false);
        return new DataStatus(sources, disk, fresh, estimate, schedule, lastCheck, recent, running,
            [.. Sources.Where(guardFailures.ContainsKey).Select(s => new RefusedImport(s, guardFailures[s]))]);
    }

    /// <summary>
    /// Enqueues the update of <paramref name="sources"/>: rule job-chain-v2 (download → import per source, then maintenance). Refused while a
    /// chain runs, when the worker's last fresh probe shows too little disk, or when the delete guard is to be lifted without a refused import.
    /// A lift is bound to the release that was refused: the import honours it only for that release (rule large-delete-override-v2).
    /// </summary>
    public async Task<UpdateRequestResult> RequestUpdateAsync(IReadOnlyCollection<DataSource> sources, bool allowLargeDelete, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.RunDataUpdates, cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0) throw new ArgumentException("Name at least one source.", nameof(sources));
        var current = await GetAsync(sources, cancellationToken).ConfigureAwait(false);
        var guardFailures = current.GuardFailures.ToDictionary(r => r.Source, r => r.Version);
        if (!LargeDeleteOverride.IsValid(allowLargeDelete, sources, guardFailures)) return new UpdateRequestResult(UpdateRequestOutcome.OverrideNotAllowed);
        if (current.ChainRunning) return new UpdateRequestResult(UpdateRequestOutcome.Busy);
        if (current.Estimate.Decision is { Allowed: false } shortfall) return new UpdateRequestResult(UpdateRequestOutcome.DiskShort, Disk: shortfall);

        var plan = JobChain.Plan(sources);
        var lifted = Sources.Where(sources.Contains)
            .Select(s => (Source: s, Version: LargeDeleteOverride.ForVersion(s, allowLargeDelete, guardFailures)))
            .Where(l => l.Version is not null).ToDictionary(l => l.Source, l => l.Version!);
        var jobs = plan.Select(p => new NewJob(p, p.Kind == JobKind.Import && p.Source is { } source && lifted.TryGetValue(source, out var version)
            ? new JobPayload(AllowLargeDelete: true, ForVersion: version).ToJson()
            : new JobPayload().ToJson())).ToList();
        var audit = AuditEntry.DataUpdateRequested(ids.NewId(), time.GetUtcNow(), actor, Sources.Where(sources.Contains).Select(WireName),
            Sources.Where(lifted.ContainsKey).Select(s => WireName(s) + "@" + lifted[s]));
        var chain = await history.EnqueueAuditedChainAsync(jobs, actor.Display, audit, cancellationToken).ConfigureAwait(false);
        return chain is { } id ? new UpdateRequestResult(UpdateRequestOutcome.Enqueued, id) : new UpdateRequestResult(UpdateRequestOutcome.Busy);
    }

    /// <summary>Enqueues an update check now (a chain of one); null while another chain is unfinished.</summary>
    public async Task<Guid?> CheckNowAsync(CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.RunDataUpdates, cancellationToken).ConfigureAwait(false);
        return await history.EnqueueAuditedChainAsync([new NewJob(JobChain.Alone(JobKind.UpdateCheck)[0], "{}")], actor.Display,
            AuditEntry.UpdateCheckRequested(ids.NewId(), time.GetUtcNow(), actor), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The sources whose newest finished import was refused by rule delete-guard-v1, with the release it refused: only they may have the guard
    /// lifted, and only for that release. A refusal that recorded no release (an import from a path, without a download) offers no override.
    /// </summary>
    internal static Dictionary<DataSource, string> GuardFailures(IEnumerable<JobRecord> finished) =>
        finished.Where(j => j is { Kind: JobKind.Import, State: JobState.Failed, ErrorCode: JobErrorCodes.DeleteGuard, Source: not null })
            .Select(j => (Source: j.Source!.Value, Refusal: ImportRefusal.FromJson(j.Result)))
            .Where(r => r.Refusal is not null)
            .ToDictionary(r => r.Source, r => r.Refusal!.RefusedVersion);

    private static SourceStatus Describe(DataSource source, InstalledRelease? installed, SourceCheck? check, IEnumerable<JobRecord> finished, DateTimeOffset now)
    {
        // Wikimedia has no release names: its "installed" date is when its texts were last fetched and imported.
        var installedAt = source == DataSource.Wikimedia ? installed?.ImportedAt : SourceReleases.ReleasedAt(source, installed?.SourceVersion);
        var availableAt = SourceReleases.ReleasedAt(source, check?.AvailableVersion);
        var lastImport = finished.FirstOrDefault(j => j.Kind == JobKind.Import && j.Source == source);
        return new SourceStatus(source, installed?.SourceVersion, installedAt, installed?.ImportedAt, check?.AvailableVersion, availableAt,
            check?.AvailableBytes, check?.CheckedAt, check?.ErrorCode, SourceReleases.Advise(source, installed is not null, installedAt, availableAt, now),
            lastImport is { State: JobState.Failed } ? lastImport.ErrorCode : null);
    }

    private static UpdateEstimate Estimate(List<DataSource> wanted, List<SourceStatus> sources, DiskProbe? disk, IReadOnlyList<JobRecord> succeeded)
    {
        var sizes = wanted.Select(s => s == DataSource.Wikimedia ? DiskCheck.WikimediaSnapshotEstimate : sources.Single(x => x.Source == s).AvailableBytes).ToList();
        if (wanted.Count == 0 || sizes.Any(b => b is null)) return new UpdateEstimate(wanted, null, null, null, null);
        var demand = DiskCheck.Sum(wanted.Select((s, i) => DiskCheck.ForSource(s, sizes[i]!.Value)));
        var download = sizes.Sum(b => b!.Value);
        var decision = disk is null ? null : DiskCheck.Decide(demand, new DiskSpaces(disk.DataFreeBytes, disk.DatabaseFreeBytes, disk.Shared));
        return new UpdateEstimate(wanted, demand, download, decision, Duration(wanted, succeeded));
    }

    /// <summary>How long the same update took last time: the newest succeeded download and import per source, plus maintenance; null without that history.</summary>
    private static TimeSpan? Duration(List<DataSource> wanted, IReadOnlyList<JobRecord> succeeded)
    {
        var parts = wanted.SelectMany(s => new[] { JobKind.Download, JobKind.Import }.Select(k => succeeded.FirstOrDefault(j => j.Kind == k && j.Source == s)))
            .Append(succeeded.FirstOrDefault(j => j.Kind == JobKind.Maintenance)).ToList();
        if (parts.Any(j => j?.StartedAt is null || j.FinishedAt is null)) return null;
        return parts.Aggregate(TimeSpan.Zero, (total, j) => total + (j!.FinishedAt!.Value - j.StartedAt!.Value));
    }

    private static string WireName(DataSource source) => source.ToString().ToLowerInvariant();
}
