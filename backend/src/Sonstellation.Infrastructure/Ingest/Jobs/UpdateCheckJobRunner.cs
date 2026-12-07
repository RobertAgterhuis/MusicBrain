using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>update-check</c> job (slice 4.3, D-53): per source with versioned dumps, the newest published release and its size, resolved the way
/// a download resolves it (MusicBrainz <c>LATEST</c> + <c>SHA256SUMS</c>, the newest Discogs month listing both its releases dump and its
/// checksum file; sizes from HEAD; only hosts on the allow-list). Nothing is downloaded. A source that cannot be reached keeps its last good
/// answer and gets an error code; the job itself still succeeds, so a network outage never shows up as a failed chain. Wikimedia has no
/// versioned dump: the admin screen advises a refresh by age (rule source-release-v1).
/// </summary>
public sealed partial class UpdateCheckJobRunner(DumpSources sources, IOpsStatusStore status, TimeProvider time, ILogger<UpdateCheckJobRunner> logger)
    : IJobRunner
{
    public JobKind Kind => JobKind.UpdateCheck;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await CheckAsync(lease, DataSource.MusicBrainz, sources.ResolveMusicBrainzAsync, cancellationToken).ConfigureAwait(false);
        await CheckAsync(lease, DataSource.Discogs, sources.ResolveDiscogsAsync, cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done"), cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckAsync(IJobLease lease, DataSource source, Func<CancellationToken, Task<DownloadResult>> resolve, CancellationToken cancellationToken)
    {
        await lease.ReportAsync(new JobProgress("check:" + source.Name()), cancellationToken).ConfigureAwait(false);
        string? error;
        try
        {
            var release = await resolve(cancellationToken).ConfigureAwait(false);
            var bytes = release.Files.Sum(f => f.Size);
            var now = time.GetUtcNow();
            await status.SaveSourceCheckAsync(new SourceCheck(source, release.Version, bytes, now, now, null), cancellationToken).ConfigureAwait(false);
            await lease.LogAsync(JobLogLevel.Info, $"{source}: newest release {release.Version} ({DataPaths.Gib(bytes)} GiB).", cancellationToken)
                .ConfigureAwait(false);
            return;
        }
        catch (JobFailedException failed)
        {
            error = failed.ErrorCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // A cut connection or the 1-minute timeout of a small request: the source is unreachable now, which is not a failed job.
            LogUnreachable(logger, ex, source);
            error = JobErrorCodes.SourceUnavailable;
        }

        await status.SaveSourceCheckAsync(new SourceCheck(source, null, null, null, time.GetUtcNow(), error), cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Warning, $"{source}: the check failed ({error}); the last good answer is kept.", cancellationToken)
            .ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Update check: {Source} could not be reached")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, DataSource source);
}
