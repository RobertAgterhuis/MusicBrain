using Npgsql;

namespace Sonstellation.Infrastructure.Ingest;

/// <summary>NFR-02: records a source's applied version and recomputes the catalog data version (all source versions, in source order).</summary>
internal static class CatalogVersions
{
    private const string Sql = """
        INSERT INTO catalog.source_version (source, version, updated_at) VALUES (@source, @version, now())
        ON CONFLICT (source) DO UPDATE SET version = EXCLUDED.version, updated_at = EXCLUDED.updated_at
        WHERE catalog.source_version.version <> EXCLUDED.version;
        INSERT INTO catalog.data_version (id, value, updated_at)
        SELECT 1, string_agg(version, '+' ORDER BY source COLLATE "C"), now() FROM catalog.source_version
        ON CONFLICT (id) DO UPDATE SET value = EXCLUDED.value, updated_at = EXCLUDED.updated_at WHERE catalog.data_version.value <> EXCLUDED.value
        RETURNING value;
        """;

    /// <returns>The catalog data version after this source's version is applied.</returns>
    public static async Task<string> SetAsync(NpgsqlConnection connection, string source, string version, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(Sql, connection);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("version", version);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await using var read = new NpgsqlCommand("SELECT value FROM catalog.data_version WHERE id = 1", connection);
        return (string)(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
