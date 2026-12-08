using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Npgsql;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Persistence;

namespace Sonstellation.Infrastructure.Ingest.MusicBrainz;

public sealed record ImportResult(Guid RunId, ImportRunState State, string DataVersion, IReadOnlyList<ApplyCount> Counts);

public sealed record ApplyCount(string Target, string? Scope, long Inserted, long Updated, long Deleted);

/// <summary>
/// ADR 0014: the MusicBrainz pipeline. Stages: stage (COPY into mb_raw) → prepare → project (desired state) → derive → apply (diff into
/// catalog, one transaction) → analyse (VACUUM ANALYZE of what was written, D-56) → finalise (data version). Desired-state and idempotent: the same dump twice gives the same catalog and an
/// empty second diff (R-03). One run at a time, guarded by a PostgreSQL advisory lock that is always released explicitly.
/// </summary>
public sealed partial class MusicBrainzPipeline(NpgsqlDataSource dataSource, ImportRunLogFactory runs, ILogger<MusicBrainzPipeline> logger)
{
    /// <summary>Versions that change the output; part of the data version (NFR-02).</summary>
    public const string PipelineVersion = "mb-pipeline-v1+mb-relation-map-v1+confidence-rules.v1+prominence-v1+side-project-v2+genre-fallback-v1+search-ranking-v2+discography-order-v1";

    public const string SourceName = "MusicBrainz";

    // Must equal RelationId's namespace: the SQL ids and RelationId.For must agree (tested).
    internal const string RelationNamespace = "6f1c5b0e-2d1a-5c8e-9b7a-3e4f5a6b7c8d";

    private const long LockKey = 0x5345_4E47_4D42; // "SENGMB": one MusicBrainz ingest at a time.

    /// <summary>
    /// The tables catalogue tables are projected from (artists, relations, release groups, discographies, external links). An empty one would
    /// make the apply delete what it projects, so it is refused before anything is staged (review 4.1, M2).
    /// </summary>
    internal static readonly IReadOnlyList<string> CoreTables =
        ["artist", "artist_credit", "artist_credit_name", "l_artist_artist", "l_artist_url", "link", "link_type", "release_group", "url"];

    /// <summary>The catalogue tables the apply script writes (apply.sql); stage "analyse" vacuums and analyses exactly these (tested).</summary>
    internal static readonly IReadOnlyList<string> CatalogTables =
    [
        "catalog.artist", "catalog.relation", "catalog.release_group", "catalog.artist_release_group", "catalog.artist_genre",
        "catalog.artist_search_term", "catalog.external_link",
    ];

    public Task<ImportResult> RunAsync(string dumpDirectory, CancellationToken cancellationToken) =>
        RunAsync(dumpDirectory, ImportOptions.Default, cancellationToken);

    public async Task<ImportResult> RunAsync(string dumpDirectory, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var dump = MusicBrainzDump.Open(dumpDirectory);
        var dataVersion = DataVersionFor(dump);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await IngestSql.TryLockAsync(connection, LockKey, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another MusicBrainz import is running (advisory lock held).");
        }

        await using var log = runs.Create();
        var runId = await log.Run.RequestAsync(SourceName, $"{dump.Timestamp} (schema {dump.SchemaSequence})", PipelineVersion, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await log.Run.MoveAsync(runId, ImportRunState.Processing, "stage", null, null, cancellationToken).ConfigureAwait(false);
            await StageAsync(connection, dump, options.Meter, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "prepare", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/prepare.sql"), cancellationToken).ConfigureAwait(false);
            await WriteGenreFamiliesAsync(connection, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "project", cancellationToken).ConfigureAwait(false);
            await IngestSql.SetParametersAsync(connection, runId, RelationNamespace, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/project.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "derive", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/derive.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "apply", cancellationToken).ConfigureAwait(false);
            var counts = await IngestSql.ApplyAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/apply.sql"), "ingest_stage.apply_count", options,
                cancellationToken).ConfigureAwait(false);

            // Before the run is recorded as completed: a completed MusicBrainz import means a catalogue that is ready to use (setup-finish-v2).
            await log.Run.StageAsync(runId, "analyse", cancellationToken).ConfigureAwait(false);
            await IngestSql.AnalyseAsync(connection, CatalogTables, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "finalise", cancellationToken).ConfigureAwait(false);
            var catalogVersion = await CatalogVersions.SetAsync(connection, SourceName, dataVersion, cancellationToken).ConfigureAwait(false);

            await log.Run.MoveAsync(runId, ImportRunState.Completed, "finalise", null, counts, cancellationToken).ConfigureAwait(false);
            return new ImportResult(runId, ImportRunState.Completed, catalogVersion, counts);
        }
#pragma warning disable CA1031 // A failed run must always be recorded as Failed (kit rule 17), whatever the exception; it is rethrown.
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

    /// <summary>NFR-02: a pure function of the dump identity and the pipeline version — identical across machines and re-runs.</summary>
    internal static string DataVersionFor(MusicBrainzDump dump)
    {
        var input = $"{SourceName}|{dump.Timestamp}|{dump.SchemaSequence}|{PipelineVersion}|{GenreFamilies.Version}";
        return "mb-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..16];
    }

    /// <summary>Copies the dump's table files into <c>mb_raw</c>. The <paramref name="meter"/> counts the bytes read of all those files together: the only stage of this pipeline with a percentage.</summary>
    private static async Task StageAsync(NpgsqlConnection connection, MusicBrainzDump dump, ImportMeter? meter, CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/mb_raw.sql"), cancellationToken).ConfigureAwait(false);
        var columns = await MbRawColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            // A missing file is refused where it is read (TablePath); here it only counts for nothing.
            meter?.Begin(columns.Sum(c => new FileInfo(Path.Combine(dump.Root, "mbdump", c.Table)) is { Exists: true } file ? file.Length : 0));
            await CopyTablesAsync(connection, dump, columns, meter, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            meter?.End();
        }
    }

    private static async Task CopyTablesAsync(
        NpgsqlConnection connection, MusicBrainzDump dump, IReadOnlyList<(string Table, int Columns)> columns, ImportMeter? meter,
        CancellationToken cancellationToken)
    {
        foreach (var (table, columnCount) in columns)
        {
            var path = dump.TablePath(table);
            var found = MusicBrainzDump.ColumnCount(path);
            if (found == 0 && CoreTables.Contains(table))
            {
                throw new InvalidDataException($"mbdump/{table} is empty: a core table, so the import would delete the catalogue rows made from it.");
            }

            if (found != 0 && found != columnCount)
            {
                throw new InvalidDataException(
                    $"mbdump/{table} has {found} columns, mb_raw.{table} expects {columnCount}. Regenerate mb_raw.sql for this SCHEMA_SEQUENCE.");
            }

            using (var writer = await connection.BeginTextImportAsync($"COPY mb_raw.{table} FROM STDIN", cancellationToken).ConfigureAwait(false))
            using (var reader = new StreamReader(path, Encoding.UTF8))
            {
                var buffer = new char[1 << 16];
                long counted = 0;
                int read;
                while ((read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await writer.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    // The file's position is what the reader has taken from disk (it reads ahead a little): bytes, not characters.
                    var position = reader.BaseStream.Position;
                    meter?.Add(position - counted);
                    counted = position;
                }
            }

            await ExecuteAsync(connection, $"ANALYZE mb_raw.{table};", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<(string Table, int Columns)>> MbRawColumnsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = "SELECT table_name, count(*)::int FROM information_schema.columns WHERE table_schema = 'mb_raw' GROUP BY table_name ORDER BY table_name";
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<(string, int)>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add((reader.GetString(0), reader.GetInt32(1)));
        return list;
    }

    private static async Task WriteGenreFamiliesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var genres = new List<string>();
        await using (var command = new NpgsqlCommand("SELECT DISTINCT name FROM mb_raw.genre ORDER BY name", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) genres.Add(reader.GetString(0));
        }

        await using var importer = await connection.BeginBinaryImportAsync(
            "COPY ingest_stage.genre_family (genre, family) FROM STDIN (FORMAT BINARY)", cancellationToken).ConfigureAwait(false);
        foreach (var genre in genres)
        {
            await importer.StartRowAsync(cancellationToken).ConfigureAwait(false);
            await importer.WriteAsync(genre, cancellationToken).ConfigureAwait(false);
            await importer.WriteAsync(GenreFamilies.Classify(genre).ToString(), cancellationToken).ConfigureAwait(false);
        }

        await importer.CompleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken) =>
        IngestSql.ExecuteAsync(connection, sql, cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Import run {RunId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid runId);
}
