using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>FR-092: existence of a catalogue entity by primary key; unsupported kinds do not exist.</summary>
public sealed class PostgresCatalogLookup(NpgsqlDataSource dataSource) : ICatalogLookup
{
    public async Task<bool> ExistsAsync(EntityRef entity, CancellationToken cancellationToken)
    {
        var sql = entity.Kind switch
        {
            EntityKind.Artist => "SELECT EXISTS (SELECT 1 FROM catalog.artist WHERE mbid = $1)",
            EntityKind.ReleaseGroup => "SELECT EXISTS (SELECT 1 FROM catalog.release_group WHERE mbid = $1)",
            EntityKind.Relation => "SELECT EXISTS (SELECT 1 FROM catalog.relation WHERE id = $1)",
            _ => null,
        };
        if (sql is null) return false;
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { Value = entity.Id });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
