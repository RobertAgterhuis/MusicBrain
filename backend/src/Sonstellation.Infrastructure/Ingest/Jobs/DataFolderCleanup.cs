using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// Review 4.1, M4 (ADR 0018, "Data folder clean-up"): the worker's data volume would otherwise grow by a full release per update.
/// <list type="bullet">
/// <item>After an import of the chain's own download succeeds: older releases of that source go (<c>musicbrainz/&lt;older&gt;/</c>,
/// <c>discogs/&lt;older&gt;/</c>), the current release's <c>extracted/</c> folder goes (its archive stays, enough to resume or import again),
/// and a Wikimedia snapshot goes (it is fetched anew each time).</item>
/// <item>When a download fails or an administrator cancels it: its <c>.part</c> files (and the half-written extraction or Wikimedia snapshot).</item>
/// <item>At worker start: <c>.part</c> files that no unfinished chain's download will resume.</item>
/// </list>
/// Every delete goes through <see cref="DataPaths.Delete"/> (never outside the data folder) and is written to the job's log.
/// </summary>
public sealed partial class DataFolderCleanup(WorkerOptions options, IJobQueue queue, ILogger<DataFolderCleanup> logger) : IJobCleanup
{
    private static readonly DataSource[] Dumps = [DataSource.MusicBrainz, DataSource.Discogs];

    public async Task BeforeEndAsync(IJobLease lease, JobOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(outcome);
        var job = lease.Job;
        if (job.Source is not { } source) return;
        if (outcome.State == JobState.Succeeded && job.Kind == JobKind.Import)
        {
            await AfterImportAsync(lease, source, cancellationToken).ConfigureAwait(false);
        }
        else if (outcome.State is JobState.Failed or JobState.Cancelled && job.Kind == JobKind.Download)
        {
            await AfterFailedDownloadAsync(lease, source, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>At worker start: deletes <c>.part</c> files (and half-done extractions) in release folders no unfinished chain downloads to.</summary>
    public async Task<int> RemoveOrphanPartsAsync(CancellationToken cancellationToken)
    {
        // Every unfinished data chain, asked for as such: a window of "the most recent chains" fills up with the setup screen's probes
        // (control lane) and would let a running download's partial file look orphaned.
        var owned = new HashSet<string>(StringComparer.Ordinal);
        var unfinished = await queue.ListUnfinishedAsync(JobLane.Data, cancellationToken).ConfigureAwait(false);
        foreach (var chain in unfinished.GroupBy(j => j.ChainId))
        {
            foreach (var job in chain)
            {
                if (job.Kind == JobKind.Download && job.Source is { } source && DownloadResult.FromJson(job.Result) is { } release)
                {
                    owned.Add(DataPaths.Relative(DataPaths.SourceFolder(source), release.Version));
                }
            }
        }

        var removed = 0;
        foreach (var source in Dumps)
        {
            foreach (var release in Releases(source))
            {
                var relative = DataPaths.Relative(DataPaths.SourceFolder(source), release);
                if (owned.Contains(relative)) continue;
                foreach (var part in PartsOf(relative))
                {
                    if (DataPaths.Delete(options.DataRoot, part))
                    {
                        removed++;
                        LogOrphanRemoved(logger, part);
                    }
                }
            }
        }

        return removed;
    }

    private async Task AfterImportAsync(IJobLease lease, DataSource source, CancellationToken cancellationToken)
    {
        // Only files of the chain's own download: a payload path (development, tests) names files the worker did not fetch.
        if (JobPayload.FromJson(lease.Job.Payload).Path is { Length: > 0 }) return;
        if (await ImportJobRunner.ChainDownloadAsync(queue, lease.Job, cancellationToken).ConfigureAwait(false) is not { Result: { } release } download)
        {
            return;
        }

        if (source == DataSource.Wikimedia)
        {
            await DeleteAsync(lease, DataPaths.WikimediaFolder(download.Job.Id), "the imported Wikimedia snapshot", cancellationToken).ConfigureAwait(false);
            return;
        }

        var folder = DataPaths.SourceFolder(source);
        foreach (var older in Releases(source).Where(r => string.CompareOrdinal(r, release.Version) < 0))
        {
            await DeleteAsync(lease, DataPaths.Relative(folder, older), "an older release", cancellationToken).ConfigureAwait(false);
        }

        await DeleteAsync(lease, DataPaths.Relative(folder, release.Version, "extracted"), "the extracted tables (the archive is kept)", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task AfterFailedDownloadAsync(IJobLease lease, DataSource source, CancellationToken cancellationToken)
    {
        if (source == DataSource.Wikimedia)
        {
            await DeleteAsync(lease, DataPaths.WikimediaFolder(lease.Job.Id), "the unfinished Wikimedia snapshot", cancellationToken).ConfigureAwait(false);
            return;
        }

        // The lease holds the job as claimed; the release was resolved (and stored) after that, so read the row again.
        // The stored release may be unsafe (it comes back from the job row); DataPaths.Resolve refuses anything outside the data folder.
        var current = await queue.GetAsync(lease.Job.Id, cancellationToken).ConfigureAwait(false);
        if (DownloadResult.FromJson(current?.Result) is not { } release || !ReleaseName().IsMatch(release.Version)) return;
        foreach (var part in PartsOf(DataPaths.Relative(DataPaths.SourceFolder(source), release.Version)))
        {
            await DeleteAsync(lease, part, "a partial file of this download", cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DeleteAsync(IJobLease lease, string relative, string what, CancellationToken cancellationToken)
    {
        if (!File.Exists(DataPaths.Resolve(options.DataRoot, relative)) && !Directory.Exists(DataPaths.Resolve(options.DataRoot, relative))) return;
        // Logged first: a lost lease stops the clean-up before it deletes what the next holder resumes.
        await lease.LogAsync(JobLogLevel.Info, $"Deleting {what}: {relative}.", cancellationToken).ConfigureAwait(false);
        DataPaths.Delete(options.DataRoot, relative);
    }

    /// <summary>Release folders of a source (names like <c>20261205-002220</c> or <c>20261201</c>; anything else is left alone).</summary>
    private List<string> Releases(DataSource source)
    {
        var folder = DataPaths.Resolve(options.DataRoot, DataPaths.SourceFolder(source));
        return Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder).Select(Path.GetFileName).OfType<string>().Where(n => ReleaseName().IsMatch(n))
                .Order(StringComparer.Ordinal).ToList()
            : [];
    }

    /// <summary>The partial files of a release folder: downloads in progress, their ETags, and a half-done extraction.</summary>
    private List<string> PartsOf(string releaseRelative)
    {
        var folder = DataPaths.Resolve(options.DataRoot, releaseRelative);
        if (!Directory.Exists(folder)) return [];
        var files = Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>()
            .Where(n => n.EndsWith(".part", StringComparison.Ordinal) || n.EndsWith(".part.etag", StringComparison.Ordinal));
        var staging = Directory.Exists(Path.Combine(folder, "extracted.part")) ? ["extracted.part"] : Array.Empty<string>();
        return [.. files.Concat(staging).Order(StringComparer.Ordinal).Select(n => DataPaths.Relative(releaseRelative, n))];
    }

    [GeneratedRegex(@"\A[0-9]{8}(-[0-9]{6})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseName();

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker start: removed {Path}, a partial file no unfinished job resumes")]
    private static partial void LogOrphanRemoved(ILogger logger, string path);
}
