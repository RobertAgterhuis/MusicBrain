using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>probe</c> job (slice 4.2, control lane): what the setup screen's disk check needs, measured where it matters. The newest MusicBrainz
/// and Discogs releases are resolved exactly as a download would (published checksum list, then HEAD for each file's length, same allow-list,
/// no redirects), and the free space is read on the worker's data folder and database disk. Wikimedia has no file to size: its fixed estimate
/// (rule setup-disk-estimate-v1). A source that cannot be reached is reported with its code; the probe itself still succeeds, so the screen can
/// say which source is unavailable.
/// </summary>
public sealed class ProbeJobRunner(DumpSources sources, WorkerOptions options, IDiskSpace disk, TimeProvider time) : IJobRunner
{
    public JobKind Kind => JobKind.Probe;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await lease.ReportAsync(new JobProgress("musicbrainz"), cancellationToken).ConfigureAwait(false);
        var musicBrainz = await SizeAsync(DataSource.MusicBrainz, sources.ResolveMusicBrainzAsync, lease, cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("discogs"), cancellationToken).ConfigureAwait(false);
        var discogs = await SizeAsync(DataSource.Discogs, sources.ResolveDiscogsAsync, lease, cancellationToken).ConfigureAwait(false);
        var wikimedia = new ProbeSource(DataSource.Wikimedia, null, SetupDiskEstimate.WikimediaBytes, null);

        await lease.ReportAsync(new JobProgress("disk"), cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(options.DataRoot);
        var dataFree = Math.Max(0, disk.FreeBytes(options.DataRoot));
        long? databaseFree = options.DatabaseDiskPath is null ? null : Math.Max(0, disk.FreeBytes(options.DatabaseDiskPath));
        var shared = options.DatabaseDiskPath is null || DataPaths.SameFileSystem(disk, options.DataRoot, options.DatabaseDiskPath);

        var result = new ProbeResult([musicBrainz, discogs, wikimedia], dataFree, databaseFree, shared, time.GetUtcNow());
        await lease.SetResultAsync(result.ToJson(), cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Info,
            $"Free space: {dataFree / WorkerOptions.Gigabyte} GiB on the data disk" + (databaseFree is { } db && !shared ? $", {db / WorkerOptions.Gigabyte} GiB on the database disk." : "."),
            cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done"), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ProbeSource> SizeAsync(
        DataSource source, Func<CancellationToken, Task<DownloadResult>> resolve, IJobLease lease, CancellationToken cancellationToken)
    {
        try
        {
            var release = await resolve(cancellationToken).ConfigureAwait(false);
            return new ProbeSource(source, release.Version, release.Files.Sum(f => f.Size), null);
        }
        catch (JobFailedException failed)
        {
            await lease.LogAsync(JobLogLevel.Warning, $"{source}: {failed.Message}", cancellationToken).ConfigureAwait(false);
            return new ProbeSource(source, null, null, failed.ErrorCode);
        }
    }
}
