using Microsoft.Extensions.Logging;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Wikimedia;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>download</c> job (ADR 0018 §3). MusicBrainz and Discogs: resolve the newest release and store it (a resumed job keeps that
/// release) → free-disk check (rule disk-check-v1) → per file: range-resumed download, SHA-256 against the published list, rename → for
/// MusicBrainz, extract what the pipeline reads. Wikimedia: fetch a snapshot through the Wikimedia API (needs the User-Agent with a contact
/// URL). Each finished step is recorded, so a resumed job skips it; every step can run again safely.
/// </summary>
public sealed partial class DownloadJobRunner(
    SourceDownloader downloader,
    DumpSources sources,
    WorkerOptions options,
    IDiskSpace disk,
    NpgsqlDataSource dataSource,
    TimeProvider time,
    ILoggerFactory loggers,
    WikimediaUserAgentSource userAgent) : IJobRunner
{
    /// <summary>A Wikimedia snapshot of the top 10,000 artists was about 60 MB (2026-12-06); 1 GiB leaves ample room.</summary>
    private const long WikimediaEstimate = WorkerOptions.Gigabyte;

    /// <summary>The markers <c>MusicBrainzDump.Open</c> reads.</summary>
    private static readonly string[] RequiredMarkers = ["TIMESTAMP", "SCHEMA_SEQUENCE"];

    public JobKind Kind => JobKind.Download;

    public Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return lease.Job.Source switch
        {
            DataSource.MusicBrainz => DumpAsync(lease, DataPaths.SourceFolder(DataSource.MusicBrainz), sources.ResolveMusicBrainzAsync, extract: true,
                cancellationToken),
            DataSource.Discogs => DumpAsync(lease, DataPaths.SourceFolder(DataSource.Discogs), sources.ResolveDiscogsAsync, extract: false, cancellationToken),
            DataSource.Wikimedia => WikimediaAsync(lease, cancellationToken),
            _ => throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "A download job needs a source."),
        };
    }

    private async Task DumpAsync(
        IJobLease lease, string folder, Func<CancellationToken, Task<DownloadResult>> resolve, bool extract, CancellationToken cancellationToken)
    {
        var done = lease.Job.CompletedSteps.ToHashSet(StringComparer.Ordinal);
        var release = done.Contains("resolve") ? DownloadResult.FromJson(lease.Job.Result) : null;
        if (release is null)
        {
            await lease.ReportAsync(new JobProgress("resolve"), cancellationToken).ConfigureAwait(false);
            release = await resolve(cancellationToken).ConfigureAwait(false);
            await lease.SetResultAsync(release.ToJson(), cancellationToken).ConfigureAwait(false);
            await lease.StepDoneAsync("resolve", cancellationToken).ConfigureAwait(false);
            await lease.LogAsync(JobLogLevel.Info, $"Release {release.Version}: {string.Join(", ", release.Files.Select(f => $"{f.Name} ({ByteSize.Format(f.Size)})"))}.",
                cancellationToken).ConfigureAwait(false);
        }

        // The release comes back from the job row on a resume: its names become paths, so they are checked again (security review 4.1).
        if (!SafeName().IsMatch(release.Version) || release.Files.Count == 0 || release.Files.Any(f => !SafeName().IsMatch(f.Name)))
        {
            throw new JobFailedException(JobErrorCodes.SourceUnavailable, "The stored release names an unsafe file or folder.");
        }

        var directory = DataPaths.Resolve(options.DataRoot, DataPaths.Relative(folder, release.Version));
        Directory.CreateDirectory(directory);
        var total = release.Files.Sum(f => f.Size);
        var onDisk = release.Files.Sum(f => Math.Max(DataPaths.SizeOf(Path.Combine(directory, f.Name)), DataPaths.SizeOf(Path.Combine(directory, f.Name + ".part"))));
        await lease.ReportAsync(new JobProgress("disk-check", onDisk, total), cancellationToken).ConfigureAwait(false);
        DataPaths.RequireSpace(disk, directory, options.DatabaseDiskPath, DiskCheck.ForDownload(total, extract), onDisk, $"the {folder} download");

        var extracted = done.Contains("extract") && Directory.Exists(Path.Combine(directory, "extracted"));
        long finished = 0;
        foreach (var file in release.Files)
        {
            var step = "fetch:" + file.Name;
            var target = Path.Combine(directory, file.Name);
            if (!done.Contains(step) || !File.Exists(target))
            {
                await FetchAsync(lease, file, target, step, finished, total, cancellationToken).ConfigureAwait(false);
                await lease.StepDoneAsync(step, cancellationToken).ConfigureAwait(false);
            }
            else if (!extracted)
            {
                // A resumed job: the file was verified by an earlier attempt, but it lay on disk while no worker held the job. What is
                // extracted or imported must still be the published file (review 4.1, M2).
                await ReverifyAsync(lease, file, target, finished, total, cancellationToken).ConfigureAwait(false);
            }

            finished += file.Size;
        }

        var path = DataPaths.Relative(folder, release.Version, release.Files[0].Name);
        if (extract)
        {
            path = DataPaths.Relative(folder, release.Version, "extracted");
            if (!extracted)
            {
                await ExtractAsync(lease, directory, release, cancellationToken).ConfigureAwait(false);
                await lease.StepDoneAsync("extract", cancellationToken).ConfigureAwait(false);
            }
        }

        await lease.SetResultAsync((release with { Path = path }).ToJson(), cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done", total, total), cancellationToken).ConfigureAwait(false);
    }

    private async Task FetchAsync(IJobLease lease, DumpFile file, string target, string step, long before, long total, CancellationToken cancellationToken)
    {
        if (file.Size > options.MaxFileBytes || !downloader.IsAllowed(file.Uri))
        {
            // The stored release is re-checked: settings may have changed since it was resolved.
            throw new JobFailedException(downloader.IsAllowed(file.Uri) ? JobErrorCodes.FileTooLarge : JobErrorCodes.HostNotAllowed,
                $"{file.Name} may no longer be downloaded with the current worker settings.");
        }

        if (File.Exists(target))
        {
            // An earlier chain downloaded this release already: verify it instead of fetching it again.
            if (new FileInfo(target).Length == file.Size && ChecksumFile.Matches(file.Sha256, await SourceDownloader.Sha256Async(target,
                    bytes => lease.ReportAsync(new JobProgress("verify:" + file.Name, before + bytes, total), cancellationToken), cancellationToken)
                .ConfigureAwait(false)))
            {
                await lease.LogAsync(JobLogLevel.Info, $"{file.Name} is already here and verified (SHA-256).", cancellationToken).ConfigureAwait(false);
                return;
            }

            File.Delete(target);
        }

        await lease.LogAsync(JobLogLevel.Info, $"Downloading {file.Name}.", cancellationToken).ConfigureAwait(false);
        var part = await downloader.DownloadAsync(file.Uri, target, file.Size,
            bytes => lease.ReportAsync(new JobProgress(step, before + bytes, total), cancellationToken), cancellationToken).ConfigureAwait(false);

        await lease.ReportAsync(new JobProgress("verify:" + file.Name, before, total), cancellationToken).ConfigureAwait(false);
        var sha = await SourceDownloader.Sha256Async(part,
            bytes => lease.ReportAsync(new JobProgress("verify:" + file.Name, before + bytes, total), cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!ChecksumFile.Matches(file.Sha256, sha))
        {
            File.Delete(part);
            File.Delete(part + ".etag");
            throw new JobFailedException(JobErrorCodes.ChecksumMismatch,
                $"{file.Name}: SHA-256 does not match the published checksum; the file was deleted.");
        }

        File.Move(part, target, overwrite: true);
        File.Delete(part + ".etag");
        await lease.LogAsync(JobLogLevel.Info, $"{file.Name} verified (SHA-256).", cancellationToken).ConfigureAwait(false);
    }

    private static async Task ReverifyAsync(IJobLease lease, DumpFile file, string target, long before, long total, CancellationToken cancellationToken)
    {
        var sha = await SourceDownloader.Sha256Async(target,
            bytes => lease.ReportAsync(new JobProgress("verify:" + file.Name, before + bytes, total), cancellationToken), cancellationToken).ConfigureAwait(false);
        if (new FileInfo(target).Length != file.Size || !ChecksumFile.Matches(file.Sha256, sha))
        {
            File.Delete(target);
            throw new JobFailedException(JobErrorCodes.ChecksumMismatch,
                $"{file.Name} changed on disk since it was verified (SHA-256); the file was deleted. Start the update again to download it anew.");
        }

        await lease.LogAsync(JobLogLevel.Info, $"{file.Name} verified again (SHA-256) before it is used.", cancellationToken).ConfigureAwait(false);
    }

    private async Task ExtractAsync(IJobLease lease, string directory, DownloadResult release, CancellationToken cancellationToken)
    {
        var final = Path.Combine(directory, "extracted");
        var staging = Path.Combine(directory, "extracted.part");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        if (Directory.Exists(final)) Directory.Delete(final, recursive: true);
        var compressed = release.Files.Sum(f => f.Size);
        // The extracted tables were 5.4 GiB from 8.3 GiB of archives (2026-12-02): the compressed size bounds them; the import's growth follows.
        DataPaths.RequireSpace(disk, directory, options.DatabaseDiskPath, new DiskDemand(compressed, DiskCheck.DatabaseGrowth(compressed)), 0,
            "extracting the MusicBrainz dump");
        long before = 0;
        long written = 0;
        foreach (var file in release.Files)
        {
            await lease.ReportAsync(new JobProgress("extract:" + file.Name, before, compressed), cancellationToken).ConfigureAwait(false);
            var offset = before;
            written += await MusicBrainzArchive.ExtractAsync(Path.Combine(directory, file.Name), staging, options.MaxExtractedFileBytes,
                options.MaxExtractedBytes - written,
                bytes => lease.ReportAsync(new JobProgress("extract:" + file.Name, offset + bytes, compressed), cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            before += file.Size;
        }

        var missing = MusicBrainzArchive.Tables.Where(t => !File.Exists(Path.Combine(staging, "mbdump", t)))
            .Concat(RequiredMarkers.Where(m => !File.Exists(Path.Combine(staging, m)))).ToList();
        if (missing.Count > 0)
        {
            throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"The MusicBrainz archives lack {string.Join(", ", missing.Take(5))}.");
        }

        // An empty core table would make the import delete what the catalogue projects from it (review 4.1, M2).
        var empty = MusicBrainz.MusicBrainzPipeline.CoreTables.Where(t => new FileInfo(Path.Combine(staging, "mbdump", t)).Length == 0).ToList();
        if (empty.Count > 0)
        {
            throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"The MusicBrainz archives hold empty core tables: {string.Join(", ", empty.Take(5))}.");
        }

        Directory.Move(staging, final);
        await lease.LogAsync(JobLogLevel.Info, $"Extracted {MusicBrainzArchive.Tables.Count} tables ({ByteSize.Format(written)}).", cancellationToken)
            .ConfigureAwait(false);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,199}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex SafeName();

    private async Task WikimediaAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        WikimediaFetchOptions fetchOptions;
        try
        {
            fetchOptions = WikimediaFetchOptions.Create(await userAgent.GetAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException)
        {
            throw new JobFailedException(JobErrorCodes.ConfigurationMissing,
                "Wikimedia needs a contact (Wikimedia policy): enter it on the setup or admin screen, or set Wikimedia__UserAgent.");
        }

        var relative = DataPaths.WikimediaFolder(lease.Job.Id);
        var directory = DataPaths.Resolve(options.DataRoot, relative);
        Directory.CreateDirectory(directory);
        DataPaths.RequireSpace(disk, directory, options.DatabaseDiskPath, DiskCheck.ForDownload(WikimediaEstimate, extracts: false), 0,
            "the Wikimedia snapshot");

        await lease.ReportAsync(new JobProgress("artists"), cancellationToken).ConfigureAwait(false);
        var qids = new List<string>();
        await using (var query = dataSource.CreateCommand(
            "SELECT wikidata_qid FROM catalog.artist WHERE wikidata_qid IS NOT NULL ORDER BY prominence DESC, mbid LIMIT @top"))
        {
            query.Parameters.AddWithValue("top", options.WikimediaTop);
            await using var reader = await query.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) qids.Add(reader.GetString(0));
        }

        await lease.LogAsync(JobLogLevel.Info, $"Fetching Wikidata influences and lead sections for {qids.Count} artists.", cancellationToken)
            .ConfigureAwait(false);
        // ADR 0018 §4 (review 4.1, L3): no automatic redirects; the fetcher checks every hop against the Wikimedia hosts and caps responses.
        using var http = new HttpClient(SourceDownloader.CreateHandler()) { Timeout = TimeSpan.FromSeconds(90) };
        var fetcher = new WikimediaFetcher(http, fetchOptions, time, loggers.CreateLogger<WikimediaFetcher>());
        // Each phase is a step with its own counter (artists asked, pages asked) and a log line with what it found.
        var progress = new WikimediaJobProgress(lease, qids.Count, time);
        var snapshot = await fetcher.FetchAsync(qids, directory, cancellationToken, progress.ReportAsync).ConfigureAwait(false);
        await lease.SetResultAsync(new DownloadResult(snapshot, [], relative).ToJson(), cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done", Rows: qids.Count), cancellationToken).ConfigureAwait(false);
    }
}
