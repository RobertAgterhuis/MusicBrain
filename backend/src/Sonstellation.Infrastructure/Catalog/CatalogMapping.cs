using Npgsql;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>Maps catalog rows to domain records. Unknown codes fail loudly: a silent default would mislabel a licence (R-05).</summary>
internal static class CatalogMapping
{
    public static string LicenseCode(LicenseId id) => id switch
    {
        LicenseId.Cc0 => "CC0-1.0",
        LicenseId.CcBySa40 => "CC-BY-SA-4.0",
        LicenseId.CcByNcSa30 => "CC-BY-NC-SA-3.0",
        LicenseId.ProprietaryTerms => "proprietary-terms",
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    public static LicenseId License(string code) => code switch
    {
        "CC0-1.0" => LicenseId.Cc0,
        "CC-BY-SA-4.0" => LicenseId.CcBySa40,
        "CC-BY-NC-SA-3.0" => LicenseId.CcByNcSa30,
        "proprietary-terms" => LicenseId.ProprietaryTerms,
        _ => throw new InvalidDataException($"Unknown licence code '{code}' in catalog."),
    };

    /// <summary>Artist from 17 consecutive columns (see <see cref="PostgresGraphReadModel.ArtistColumns"/>). Genres are loaded separately.</summary>
    public static Artist Artist(NpgsqlDataReader r, int o) => new(
        new Mbid(r.GetGuid(o)),
        Enum.Parse<ArtistKind>(r.GetString(o + 1)),
        r.GetString(o + 2),
        r.GetString(o + 3),
        r.IsDBNull(o + 4) ? null : r.GetString(o + 4),
        r.IsDBNull(o + 5) ? null : r.GetString(o + 5),
        Rows.Period(r, o + 6),
        [],
        r.IsDBNull(o + 13) ? null : Enum.Parse<GenreFamily>(r.GetString(o + 13)),
        new Prominence(r.GetDouble(o + 14), r.GetString(o + 15)),
        new ExternalIdentifiers(r.IsDBNull(o + 16) ? null : r.GetString(o + 16), null));

    /// <summary>Relation from 22 consecutive columns (see <see cref="PostgresGraphReadModel.RelationColumns"/>).</summary>
    public static Relation Relation(NpgsqlDataReader r, int o) => new(
        new RelationId(r.GetGuid(o)),
        PostgresGraphReadModel.RelationTypeOf(r.GetString(o + 1)),
        r.IsDBNull(o + 2) ? null : r.GetString(o + 2),
        new EntityRef(Enum.Parse<EntityKind>(r.GetString(o + 3)), r.GetGuid(o + 4)),
        new EntityRef(Enum.Parse<EntityKind>(r.GetString(o + 5)), r.GetGuid(o + 6)),
        Rows.Period(r, o + 7),
        Enum.Parse<SourceId>(r.GetString(o + 14)),
        r.GetString(o + 15),
        License(r.GetString(o + 16)),
        new Confidence(r.GetDouble(o + 17)),
        new ImportRunId(r.GetGuid(o + 18)),
        r.IsDBNull(o + 19) ? null : new Evidence(
            [.. r.GetFieldValue<Guid[]>(o + 21).Select(g => new RelationId(g))], r.GetString(o + 19), r.GetString(o + 20)));
}
