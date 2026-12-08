using System.Data;
using Npgsql;

namespace Sonstellation.Infrastructure.Ingest;

/// <summary>The set-based SQL steps every ingest pipeline shares (ADR 0014): scripts, advisory lock, transactional apply with counts.</summary>
internal static class IngestSql
{
    public static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken, NpgsqlTransaction? transaction = null)
    {
#pragma warning disable CA2100 // SQL comes from embedded scripts or constants; values travel as set_config parameters or bound parameters.
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 0 };
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task SetParametersAsync(NpgsqlConnection connection, Guid runId, string relationNamespace, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('sonstellation.import_run_id', @run, false), set_config('sonstellation.relation_namespace', @ns, false)", connection);
        command.Parameters.AddWithValue("run", runId.ToString());
        command.Parameters.AddWithValue("ns", relationNamespace);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<bool> TryLockAsync(NpgsqlConnection connection, long key, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@k)", connection);
        command.Parameters.AddWithValue("k", key);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public static async Task UnlockAsync(NpgsqlConnection connection, long key)
    {
        await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@k)", connection);
        command.Parameters.AddWithValue("k", key);
        await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The tables rule delete-guard-v1 protects: what a short or broken input would empty.</summary>
    internal static readonly IReadOnlyList<string> GuardedTables = ["catalog.artist", "catalog.relation"];

    /// <summary>
    /// Runs a generated apply script in one transaction and returns (then clears) its counts table. Rule delete-guard-v1: the guarded tables
    /// are counted inside the transaction before the script runs; when the script deleted more than allowed, everything is rolled back and
    /// <see cref="LargeDeleteRefusedException"/> is thrown.
    /// </summary>
    public static async Task<IReadOnlyList<MusicBrainz.ApplyCount>> ApplyAsync(NpgsqlConnection connection, string applySql, string countTable,
        ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        // Counted per scope the apply scripts delete in: a whole table, or one source's rows of catalog.relation. Guarding a source's deletes
        // against the whole table would let one source lose nearly all its rows when the other sources are much larger (security review).
        var before = new Dictionary<(string Table, string? Scope), long>();
        foreach (var table in GuardedTables)
        {
#pragma warning disable CA2100 // table names come from the constant list above.
            await using (var count = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection, transaction) { CommandTimeout = 0 })
#pragma warning restore CA2100
            {
                before[(table, null)] = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }
        }

        await using (var bySource = new NpgsqlCommand("SELECT source, count(*) FROM catalog.relation GROUP BY source", connection, transaction) { CommandTimeout = 0 })
        await using (var reader = await bySource.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                before[("catalog.relation", SourceScope(reader.GetString(0)))] = reader.GetInt64(1);
        }

        await ExecuteAsync(connection, applySql, cancellationToken, transaction).ConfigureAwait(false);
        var counts = new List<MusicBrainz.ApplyCount>();
#pragma warning disable CA2100 // countTable is a constant of the calling pipeline.
        await using (var command = new NpgsqlCommand($"SELECT target, scope, inserted, updated, deleted FROM {countTable}", connection, transaction))
#pragma warning restore CA2100
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                counts.Add(new MusicBrainz.ApplyCount(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
            }
        }

        foreach (var scope in counts.Where(c => GuardedTables.Contains(c.Target)).GroupBy(c => (c.Target, c.Scope)))
        {
            // A scope with no rows before the run (a new source) counts as empty: any delete in it is refused unless allowed.
            var rows = before.GetValueOrDefault(scope.Key);
            var deleted = scope.Sum(c => c.Deleted);
            if (!Domain.Ops.DeleteGuard.Allows(rows, deleted, options.AllowLargeDelete))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw new LargeDeleteRefusedException(scope.Key.Target, rows, deleted);
            }
        }

        await ExecuteAsync(connection, $"TRUNCATE {countTable};", cancellationToken, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return counts;
    }

    /// <summary>
    /// Stage "analyse" (D-56, ADR 0018): <c>VACUUM (ANALYZE)</c> of the catalogue tables a pipeline just wrote, one statement each, outside a
    /// transaction. Setup may finish — and people explore — as soon as the MusicBrainz import completed, while the chain's closing maintenance
    /// is still a Wikimedia fetch and a Discogs import away: without ANALYZE the planner has no statistics of millions of new rows, and
    /// without VACUUM no page is marked all-visible, so every index-only read also fetches the row. It never blocks readers or writers
    /// (no FULL). The closing maintenance repeats it cheaply: VACUUM skips the pages already all-visible, ANALYZE reads a sample.
    /// </summary>
    public static async Task AnalyseAsync(NpgsqlConnection connection, IReadOnlyList<string> tables, CancellationToken cancellationToken)
    {
        // Table names are the calling pipeline's constants.
        foreach (var table in tables) await ExecuteAsync(connection, $"VACUUM (ANALYZE) {table}", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The scope text the generated apply scripts write for one source's rows (<c>source = 'MusicBrainz'</c>).</summary>
    internal static string SourceScope(string source) => $"source = '{source}'";
}
