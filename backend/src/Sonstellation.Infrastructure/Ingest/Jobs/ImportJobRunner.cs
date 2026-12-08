using Microsoft.Extensions.Logging;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Discogs;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>import</c> job (ADR 0018 §3): runs the existing pipeline of its source (ADR 0014; unchanged) on the files of the chain's download, or
/// on the payload's path. The pipelines are idempotent, so a resumed import simply runs again. While it runs, the pipeline's own stage
/// (<c>ingest.import_run.stage</c>) is shown as the job's step, with the bytes read of the bytes to read while the pipeline reads its files
/// (<see cref="ImportMeter"/>) and without a total in the set-based stages; when it is done, the rows changed.
/// </summary>
public sealed partial class ImportJobRunner(
    IJobQueue queue,
    WorkerOptions options,
    IDiskSpace disk,
    NpgsqlDataSource dataSource,
    MusicBrainzPipeline musicBrainz,
    WikimediaPipeline wikimedia,
    DiscogsPipeline discogs,
    ILogger<ImportJobRunner> logger) : IJobRunner
{
    /// <summary>How often the job row gets the pipeline's stage and bytes read: often enough for a moving bar, one small query and update each time.</summary>
    internal static TimeSpan StagePollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The running pipeline's stage. The table lives in schema <c>ingest</c> (4.1 asked <c>catalog</c>, and the error was swallowed).</summary>
    internal const string StageQuery =
        "SELECT stage FROM ingest.import_run WHERE source = @s AND state = 'Processing' ORDER BY requested_at DESC LIMIT 1";

    public JobKind Kind => JobKind.Import;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var job = lease.Job;
        var source = job.Source ?? throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "An import job needs a source.");
        var payload = JobPayload.FromJson(job.Payload);
        var (path, version) = await InputAsync(job, payload, cancellationToken).ConfigureAwait(false);
        var input = DataPaths.Resolve(options.DataRoot, path);
        if (!File.Exists(input) && !Directory.Exists(input))
        {
            throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The files to import are not in the data folder.");
        }

        if (options.DatabaseDiskPath is null)
        {
            await lease.LogAsync(JobLogLevel.Warning,
                "Worker__DatabaseDiskPath is not set: the database's growth is counted against the data folder's disk instead.", cancellationToken)
                .ConfigureAwait(false);
        }

        DataPaths.RequireSpace(disk, options.DataRoot, options.DatabaseDiskPath, DiskCheck.ForImport(DataPaths.SizeOf(input)), 0,
            $"the {source.Name()} import");
        // Rule large-delete-override-v2: the lift counts only for the release the administrator saw refused.
        var meter = new ImportMeter();
        var importOptions = new ImportOptions(AllowLargeDelete: LargeDeleteOverride.Honours(payload.AllowLargeDelete, payload.ForVersion, version))
        {
            Meter = meter,
        };
        if (importOptions.AllowLargeDelete)
        {
            await lease.LogAsync(JobLogLevel.Warning,
                $"An administrator allowed this import of release {version} to delete more than {DeleteGuard.Version} permits.", cancellationToken)
                .ConfigureAwait(false);
        }
        else if (payload.AllowLargeDelete == true)
        {
            await lease.LogAsync(JobLogLevel.Warning,
                $"The permission to delete more than {DeleteGuard.Version} permits was given for release {payload.ForVersion ?? "(none)"}; "
                + $"this import is of {version ?? "(unknown)"}, so the guard applies.", cancellationToken).ConfigureAwait(false);
        }

        await lease.ReportAsync(new JobProgress("import"), cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Info, $"Importing {source.Name()}.", cancellationToken).ConfigureAwait(false);
        using var polling = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stages = PollStagesAsync(lease, PipelineSource(source), meter, polling.Token);
        MusicBrainz.ImportResult result;
        try
        {
            result = source switch
            {
                DataSource.MusicBrainz => await musicBrainz.RunAsync(input, importOptions, cancellationToken).ConfigureAwait(false),
                DataSource.Wikimedia => await wikimedia.RunAsync(input, importOptions, cancellationToken).ConfigureAwait(false),
                _ => await discogs.RunAsync(input, importOptions, cancellationToken).ConfigureAwait(false),
            };
        }
        catch (LargeDeleteRefusedException refused)
        {
            // The refused release is the job's result: an administrator's override is bound to it (rule large-delete-override-v2).
            if (version is not null) await lease.SetResultAsync(new ImportRefusal(version).ToJson(), cancellationToken).ConfigureAwait(false);
            throw new JobFailedException(JobErrorCodes.DeleteGuard, refused.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not JobFailedException and not LeaseLostException)
        {
            LogFailed(logger, ex, job.Id, source);
            throw new JobFailedException(JobErrorCodes.ImportFailed, $"The {source.Name()} import failed ({ex.GetType().Name}); see the worker's log.");
        }
        finally
        {
            await polling.CancelAsync().ConfigureAwait(false);
            await stages.ConfigureAwait(false);
        }

        var rows = result.Counts.Sum(c => c.Inserted + c.Updated + c.Deleted);
        await lease.ReportAsync(new JobProgress("done", Rows: rows), cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Info,
            $"Import run {result.RunId} {result.State}, data version {result.DataVersion}: "
            + string.Join("; ", result.Counts.Select(c => $"{c.Target}{(c.Scope is null ? "" : $"[{c.Scope}]")} +{c.Inserted} ~{c.Updated} -{c.Deleted}")),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What to import and which release it is: the payload's path (a release nobody recorded: null), else the path and release the chain's
    /// download of the same source stored.
    /// </summary>
    private async Task<(string Path, string? Version)> InputAsync(JobRecord job, JobPayload payload, CancellationToken cancellationToken)
    {
        if (payload.Path is { Length: > 0 } path) return (path, null);
        var download = (await ChainDownloadAsync(queue, job, cancellationToken).ConfigureAwait(false))?.Result;
        return download?.Path is { } stored
            ? (stored, download.Version)
            : throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "No finished download of this source in the chain.");
    }

    /// <summary>The succeeded download of the same source earlier in the job's chain, with its stored release; null when there is none.</summary>
    internal static async Task<(JobRecord Job, DownloadResult? Result)?> ChainDownloadAsync(IJobQueue queue, JobRecord job, CancellationToken cancellationToken)
    {
        var chain = await queue.GetChainAsync(job.ChainId, cancellationToken).ConfigureAwait(false);
        var download = chain.LastOrDefault(j => j.ChainOrder < job.ChainOrder && j.Kind == JobKind.Download && j.Source == job.Source
                                                && j.State == JobState.Succeeded);
        return download is null ? null : (download, DownloadResult.FromJson(download.Result));
    }

    private static string PipelineSource(DataSource source) => source switch
    {
        DataSource.MusicBrainz => MusicBrainzPipeline.SourceName,
        DataSource.Wikimedia => WikimediaPipeline.SourceName,
        _ => DiscogsPipeline.SourceName,
    };

    /// <summary>
    /// The one reporter of a running import, on its own clock: the pipeline's stage from the database and, while the pipeline reads its
    /// files, the bytes read from the <paramref name="meter"/>. One report at a time, in order; the pipeline never waits for it.
    /// </summary>
    private async Task PollStagesAsync(IJobLease lease, string source, ImportMeter meter, CancellationToken cancellationToken)
    {
        JobProgress? last = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(StagePollInterval, cancellationToken).ConfigureAwait(false);
                await using var command = dataSource.CreateCommand(StageQuery);
                command.Parameters.AddWithValue("s", source);
                var stage = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
                if (NextReport(stage, meter.Reading, last) is not { } next) continue;
                await lease.ReportAsync(next, cancellationToken).ConfigureAwait(false);
                if (next.Step != last?.Step)
                {
                    await lease.LogAsync(JobLogLevel.Info, $"Import stage: {stage}.", cancellationToken).ConfigureAwait(false);
                }

                last = next;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or LeaseLostException or NpgsqlException)
        {
            // Progress only; the import itself decides how the job ends.
        }
    }

    /// <summary>
    /// What to report now, or null when nothing changed since <paramref name="last"/>: the step <c>import:&lt;stage&gt;</c> with the bytes read
    /// of the bytes to read while the pipeline reads its files, and without a total (no percentage) in every other stage. Null too before the
    /// pipeline has a stage.
    /// </summary>
    internal static JobProgress? NextReport(string? stage, ImportReading reading, JobProgress? last)
    {
        if (stage is null) return null;
        var next = new JobProgress("import:" + stage, reading.BytesDone, reading.BytesTotal);
        return next == last ? null : next;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: the {Source} import failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid jobId, DataSource source);
}

/// <summary>The <c>maintenance</c> job (D-54): delegates to <see cref="IDatabaseMaintenance"/> (slice 4.4: <see cref="PostgresDatabaseMaintenance"/>).</summary>
public sealed class MaintenanceJobRunner(IDatabaseMaintenance maintenance) : IJobRunner
{
    public JobKind Kind => JobKind.Maintenance;

    public Task RunAsync(IJobLease lease, CancellationToken cancellationToken) => maintenance.RunAsync(lease, cancellationToken);
}
