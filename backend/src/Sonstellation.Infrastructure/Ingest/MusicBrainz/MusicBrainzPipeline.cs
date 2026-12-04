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
/// catalog, one transaction) → finalise (data version). Desired-state and idempotent: the same dump twice gives the same catalog and an
/// empty second diff (R-03). One run at a time, guarded by a PostgreSQL advisory lock that is always released explicitly.
/// </summary>
public sealed partial class MusicBrainzPipeline(NpgsqlDataSource dataSource, ImportRunLogFactory runs, ILogger<MusicBrainzPipeline> logger)
{
    /// <summary>Versions that change the output; part of the data version (NFR-02).</summary>
    public const string PipelineVersion = "mb-pipeline-v1+mb-relation-map-v1+confidence-rules.v1+prominence-v1+side-project-v1+solo-project-v1";

    public const string SourceName = "MusicBrainz";

    // Must equal RelationId's namespace: the SQL ids and RelationId.For must agree (tested).
    internal const string RelationNamespace = "6f1c5b0e-2d1a-5c8e-9b7a-3e4f5a6b7c8d";

    private const long LockKey = 0x5345_4E47_4D42; // "SENGMB": one MusicBrainz ingest at a time.

    public async Task<ImportResult> RunAsync(string dumpDirectory, CancellationToken cancellationToken)
    {
        var dump = MusicBrainzDump.Open(dumpDirectory);
        var dataVersion = DataVersionFor(dump);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await TryLockAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another MusicBrainz import is running (advisory lock held).");
        }

        await using var log = runs.Create();
        var runId = await log.Run.RequestAsync(SourceName, $"{dump.Timestamp} (schema {dump.SchemaSequence})", PipelineVersion, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await log.Run.MoveAsync(runId, ImportRunState.Processing, "stage", null, null, cancellationToken).ConfigureAwait(false);
            await StageAsync(connection, dump, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "prepare", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/prepare.sql"), cancellationToken).ConfigureAwait(false);
            await WriteGenreFamiliesAsync(connection, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "project", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection,
                $"SELECT set_config('sonstellation.import_run_id', '{runId}', false), set_config('sonstellation.relation_namespace', '{RelationNamespace}', false);",
                cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/project.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "derive", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/derive.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "apply", cancellationToken).ConfigureAwait(false);
            var counts = await ApplyAsync(connection, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "finalise", cancellationToken).ConfigureAwait(false);
            await SetDataVersionAsync(connection, dataVersion, cancellationToken).ConfigureAwait(false);

            await log.Run.MoveAsync(runId, ImportRunState.Completed, "finalise", null, counts, cancellationToken).ConfigureAwait(false);
            return new ImportResult(runId, ImportRunState.Completed, dataVersion, counts);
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
            await UnlockAsync(connection).ConfigureAwait(false);
        }
    }

    /// <summary>NFR-02: a pure function of the dump identity and the pipeline version — identical across machines and re-runs.</summary>
    internal static string DataVersionFor(MusicBrainzDump dump)
    {
        var input = $"{SourceName}|{dump.Timestamp}|{dump.SchemaSequence}|{PipelineVersion}|{GenreFamilies.Version}";
        return "mb-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..16];
    }

    private static async Task StageAsync(NpgsqlConnection connection, MusicBrainzDump dump, CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/mb_raw.sql"), cancellationToken).ConfigureAwait(false);
        var columns = await MbRawColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
        foreach (var (table, columnCount) in columns)
        {
            var path = dump.TablePath(table);
            var found = MusicBrainzDump.ColumnCount(path);
            if (found != 0 && found != columnCount)
            {
                throw new InvalidDataException(
                    $"mbdump/{table} has {found} columns, mb_raw.{table} expects {columnCount}. Regenerate mb_raw.sql for this SCHEMA_SEQUENCE.");
            }

            using (var writer = await connection.BeginTextImportAsync($"COPY mb_raw.{table} FROM STDIN", cancellationToken).ConfigureAwait(false))
            using (var reader = new StreamReader(path, Encoding.UTF8))
            {
                var buffer = new char[1 << 16];
                int read;
                while ((read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await writer.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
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

    private static async Task<IReadOnlyList<ApplyCount>> ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, EmbeddedSql.Read("Ingest/MusicBrainz/apply.sql"), cancellationToken, transaction).ConfigureAwait(false);
        var counts = new List<ApplyCount>();
        await using (var command = new NpgsqlCommand("SELECT target, scope, inserted, updated, deleted FROM ingest_stage.apply_count", connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                counts.Add(new ApplyCount(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
            }
        }

        await ExecuteAsync(connection, "TRUNCATE ingest_stage.apply_count;", cancellationToken, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return counts;
    }

    private static Task SetDataVersionAsync(NpgsqlConnection connection, string dataVersion, CancellationToken cancellationToken) =>
        ExecuteAsync(connection,
            "INSERT INTO catalog.data_version (id, value, updated_at) VALUES (1, @v, now()) "
            + "ON CONFLICT (id) DO UPDATE SET value = EXCLUDED.value, updated_at = EXCLUDED.updated_at WHERE catalog.data_version.value <> EXCLUDED.value;",
            cancellationToken, parameter: dataVersion);

    private static async Task<bool> TryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT pg_try_advisory_lock({LockKey})", connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task UnlockAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand($"SELECT pg_advisory_unlock({LockKey})", connection);
        await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken,
        NpgsqlTransaction? transaction = null, string? parameter = null)
    {
#pragma warning disable CA2100 // SQL comes from embedded scripts or constants; the only value is passed as a parameter.
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 0 };
#pragma warning restore CA2100
        if (parameter is not null) command.Parameters.AddWithValue("v", parameter);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Import run {RunId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid runId);
}
