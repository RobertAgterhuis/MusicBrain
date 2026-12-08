using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>update-check</c> job (slice 4.3, D-53): per source with versioned dumps, the newest published release and its size, resolved the way
/// a download resolves it (MusicBrainz <c>LATEST</c> + <c>SHA256SUMS</c>, the newest Discogs month listing both its releases dump and its
/// checksum file; sizes from HEAD; only hosts on the allow-list). Nothing is downloaded. A source that cannot be reached keeps its last good
/// answer and gets an error code; so does a source whose check fails in any other way (<c>check_failed</c>), and the next source is still
/// checked. The job itself still succeeds, so a network outage never shows up as a failed chain. Wikimedia has no
/// versioned dump: the admin screen advises a refresh by age (rule source-release-v2).
/// </summary>
public sealed partial class UpdateCheckJobRunner : IJobRunner
{
    private readonly IReadOnlyList<(DataSource Source, Func<CancellationToken, Task<DownloadResult>> Resolve)> _checks;
    private readonly IOpsStatusStore _status;
    private readonly TimeProvider _time;
    private readonly ILogger<UpdateCheckJobRunner> _logger;

    public UpdateCheckJobRunner(DumpSources sources, IOpsStatusStore status, TimeProvider time, ILogger<UpdateCheckJobRunner> logger)
        : this([(DataSource.MusicBrainz, Require(sources).ResolveMusicBrainzAsync), (DataSource.Discogs, sources.ResolveDiscogsAsync)], status, time, logger)
    {
    }

    /// <summary>The checks to run, in order (tests replace how a source is resolved).</summary>
    internal UpdateCheckJobRunner(
        IReadOnlyList<(DataSource Source, Func<CancellationToken, Task<DownloadResult>> Resolve)> checks, IOpsStatusStore status, TimeProvider time,
        ILogger<UpdateCheckJobRunner> logger)
    {
        (_checks, _status, _time, _logger) = (checks, status, time, logger);
    }

    public JobKind Kind => JobKind.UpdateCheck;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        foreach (var (source, resolve) in _checks) await CheckAsync(lease, source, resolve, cancellationToken).ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done"), cancellationToken).ConfigureAwait(false);
    }

    private static DumpSources Require(DumpSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return sources;
    }

    private async Task CheckAsync(IJobLease lease, DataSource source, Func<CancellationToken, Task<DownloadResult>> resolve, CancellationToken cancellationToken)
    {
        await lease.ReportAsync(new JobProgress("check:" + source.Name()), cancellationToken).ConfigureAwait(false);
        string? error;
        try
        {
            var release = await resolve(cancellationToken).ConfigureAwait(false);
            var bytes = release.Files.Sum(f => f.Size);
            var now = _time.GetUtcNow();
            await _status.SaveSourceCheckAsync(new SourceCheck(source, release.Version, bytes, now, now, null), cancellationToken).ConfigureAwait(false);
            await lease.LogAsync(JobLogLevel.Info, $"{source}: newest release {release.Version} ({ByteSize.Format(bytes)}).", cancellationToken)
                .ConfigureAwait(false);
            return;
        }
        catch (LeaseLostException)
        {
            throw; // another worker owns the job now
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // the job itself is cancelled or the worker stops
        }
        catch (JobFailedException failed)
        {
            error = failed.ErrorCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // A cut connection or the 1-minute timeout of a small request: the source is unreachable now, which is not a failed job.
            LogUnreachable(_logger, ex, source);
            error = JobErrorCodes.SourceUnavailable;
        }
#pragma warning disable CA1031 // One source's unforeseen error must not stop the check of the next (review 4.3, L4); it is logged with its stack.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(_logger, ex, source);
            error = JobErrorCodes.CheckFailed;
        }

        await _status.SaveSourceCheckAsync(new SourceCheck(source, null, null, null, _time.GetUtcNow(), error), cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Warning, $"{source}: the check failed ({error}); the last good answer is kept.", cancellationToken)
            .ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Update check: {Source} could not be reached")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, DataSource source);

    [LoggerMessage(Level = LogLevel.Error, Message = "Update check: the check of {Source} failed unexpectedly")]
    private static partial void LogFailed(ILogger logger, Exception exception, DataSource source);
}
