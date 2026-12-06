using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// Landing footer counts on PostgreSQL. One statement, so the data version and both counts come from the same snapshot. Connections are all rows
/// of <c>catalog.relation</c> (MusicBrainz, derived, Wikidata and Discogs), the table the neighbourhood reads. Exact, so a full scan: cached per
/// data version by <c>CatalogStatsReader</c>.
/// </summary>
public sealed class PostgresCatalogStatistics(NpgsqlDataSource dataSource) : ICatalogStatistics
{
    internal const string Sql = """
        SELECT (SELECT value FROM catalog.data_version WHERE id = 1),
               (SELECT count(*) FROM catalog.artist),
               (SELECT count(*) FROM catalog.relation)
        """;

    public async Task<CatalogCounts> CountAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(Sql);
        command.CommandTimeout = 120;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var version = reader.IsDBNull(0) ? "empty" : reader.GetString(0);
        return new CatalogCounts(reader.GetInt64(1), reader.GetInt64(2), new DataVersion(version));
    }
}
