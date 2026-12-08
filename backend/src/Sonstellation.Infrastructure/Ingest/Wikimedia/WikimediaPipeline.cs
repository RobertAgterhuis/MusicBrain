using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Infrastructure.Ingest.Wikimedia;

/// <summary>
/// ADR 0014: imports a <see cref="WikimediaSnapshot"/> — Wikidata influences (CC0) and Wikipedia lead sections (CC BY-SA 4.0) — onto the
/// artists the catalog already has. Stages: stage → project → apply → analyse → finalise. Desired-state and idempotent like the MusicBrainz pipeline;
/// run it after a MusicBrainz import, because it resolves QIDs through the catalog's artists (R-04).
/// </summary>
public sealed partial class WikimediaPipeline(NpgsqlDataSource dataSource, ImportRunLogFactory runs, ILogger<WikimediaPipeline> logger)
{
    public const string PipelineVersion = "wm-pipeline-v1+confidence-rules.v1";

    public const string SourceName = "Wikimedia";

    private const long LockKey = 0x5345_4E47_574D; // "SENGWM"

    /// <summary>The catalogue tables the apply script writes; stage "analyse" vacuums and analyses exactly these (tested).</summary>
    internal static readonly IReadOnlyList<string> CatalogTables = ["catalog.relation", "catalog.artist_text"];

    public Task<ImportResult> RunAsync(string snapshotDirectory, CancellationToken cancellationToken) =>
        RunAsync(snapshotDirectory, ImportOptions.Default, cancellationToken);

    public async Task<ImportResult> RunAsync(string snapshotDirectory, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var snapshot = await WikimediaSnapshot.ReadAsync(snapshotDirectory, cancellationToken).ConfigureAwait(false);
        var sourceVersion = $"{snapshot.Version}.{PipelineVersionHash()}";

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await IngestSql.TryLockAsync(connection, LockKey, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another Wikimedia import is running (advisory lock held).");
        }

        await using var log = runs.Create();
        var runId = await log.Run.RequestAsync(SourceName, snapshot.Version, PipelineVersion, cancellationToken).ConfigureAwait(false);
        try
        {
            await log.Run.MoveAsync(runId, ImportRunState.Processing, "stage", null, null, cancellationToken).ConfigureAwait(false);
            await IngestSql.ExecuteAsync(connection, EmbeddedSql.Read("Ingest/Wikimedia/prepare.sql"), cancellationToken).ConfigureAwait(false);
            await StageAsync(connection, snapshot, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "project", cancellationToken).ConfigureAwait(false);
            await IngestSql.SetParametersAsync(connection, runId, MusicBrainzPipeline.RelationNamespace, cancellationToken).ConfigureAwait(false);
            await IngestSql.ExecuteAsync(connection, EmbeddedSql.Read("Ingest/Wikimedia/project.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "apply", cancellationToken).ConfigureAwait(false);
            var counts = await IngestSql.ApplyAsync(connection, EmbeddedSql.Read("Ingest/Wikimedia/apply.sql"), "wm_stage.apply_count", options,
                cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "analyse", cancellationToken).ConfigureAwait(false);
            await IngestSql.AnalyseAsync(connection, CatalogTables, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "finalise", cancellationToken).ConfigureAwait(false);
            var catalogVersion = await CatalogVersions.SetAsync(connection, SourceName, sourceVersion, cancellationToken).ConfigureAwait(false);

            await log.Run.MoveAsync(runId, ImportRunState.Completed, "finalise", null, counts, cancellationToken).ConfigureAwait(false);
            return new ImportResult(runId, ImportRunState.Completed, catalogVersion, counts);
        }
#pragma warning disable CA1031 // A failed run must always be recorded as Failed, whatever the exception; it is rethrown.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex, runId);
            await log.Run.MoveAsync(runId, ImportRunState.Failed, null, $"{ex.GetType().Name}: {ex.Message}", null, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        finally
        {
            await IngestSql.UnlockAsync(connection, LockKey).ConfigureAwait(false);
        }
    }

    private static async Task StageAsync(NpgsqlConnection connection, WikimediaSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using (var influences = await connection.BeginBinaryImportAsync(
            "COPY wm_stage.influence (subject_qid, object_qid, referenced) FROM STDIN (FORMAT BINARY)", cancellationToken).ConfigureAwait(false))
        {
            foreach (var i in snapshot.Influences)
            {
                await influences.StartRowAsync(cancellationToken).ConfigureAwait(false);
                await influences.WriteAsync(i.SubjectQid, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
                await influences.WriteAsync(i.ObjectQid, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
                await influences.WriteAsync(i.Referenced, NpgsqlDbType.Boolean, cancellationToken).ConfigureAwait(false);
            }

            await influences.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var summaries = await connection.BeginBinaryImportAsync(
            "COPY wm_stage.summary (qid, lang, title, revision_id, extract, url, retrieved_at) FROM STDIN (FORMAT BINARY)", cancellationToken)
            .ConfigureAwait(false);
        foreach (var s in snapshot.Summaries)
        {
            await summaries.StartRowAsync(cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.Qid, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.Language, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.Title, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.RevisionId, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.Extract, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.Url, NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
            await summaries.WriteAsync(s.RetrievedAt.ToUniversalTime(), NpgsqlDbType.TimestampTz, cancellationToken).ConfigureAwait(false);
        }

        await summaries.CompleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string PipelineVersionHash() =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(PipelineVersion)))[..8];

    [LoggerMessage(Level = LogLevel.Error, Message = "Wikimedia import run {RunId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid runId);
}
