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

    /// <summary>Runs a generated apply script in one transaction and returns (then clears) its counts table.</summary>
    public static async Task<IReadOnlyList<MusicBrainz.ApplyCount>> ApplyAsync(NpgsqlConnection connection, string applySql, string countTable,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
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

        await ExecuteAsync(connection, $"TRUNCATE {countTable};", cancellationToken, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return counts;
    }
}
