using Sonstellation.Api.Contracts;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Api.Endpoints;

/// <summary>Domain → contract records (D-14: wire values American English, snake_case for relation types).</summary>
internal static class CatalogMappers
{
    public static PeriodDto Period(Period p) => new(p.Begin?.ToString(), p.End?.ToString(), p.Ended);

    public static string Kind(ArtistKind kind) => kind.ToString().ToLowerInvariant();

    public static string? Family(GenreFamily? family) => family?.ToString().ToLowerInvariant();

    public static ArtistSummaryDto Summary(Artist a) =>
        new(a.Id.Value, a.Name, Kind(a.Kind), a.Disambiguation, a.CountryCode, Period(a.LifeSpan), Family(a.PrimaryGenreFamily), a.Prominence.Score);

    public static SearchHitDto Hit(ArtistSearchHit h) =>
        new(h.Id.Value, h.Name, Kind(h.Kind), h.Disambiguation, h.CountryCode, Period(h.LifeSpan), Family(h.GenreFamily), Math.Round(h.Score, 4));

    public static RelationDto Relation(Relation r) => new(
        r.Id.Value, r.Type.WireName(), r.Role, r.From.Id, r.To.Id, Period(r.Period), r.Source.ToString().ToLowerInvariant(), License(r.License),
        r.Confidence.Value, r.IsDerived, r.Evidence is null ? [] : [.. r.Evidence.BasedOn.Select(e => e.Value)]);

    public static string License(LicenseId id) => id switch
    {
        LicenseId.Cc0 => "CC0-1.0",
        LicenseId.CcBySa40 => "CC-BY-SA-4.0",
        LicenseId.CcByNcSa30 => "CC-BY-NC-SA-3.0",
        _ => "proprietary-terms",
    };

    /// <summary>FR-042: one attribution per fact category shown. Texts follow the sources' own attribution wording.</summary>
    public static IReadOnlyList<AttributionDto> Attributions(ArtistDetail d)
    {
        var list = new List<AttributionDto>
        {
            new("musicbrainz", "CC0-1.0", "Artist facts, relations and releases: MusicBrainz (CC0).", new Uri("https://musicbrainz.org/artist/" + d.Artist.Id)),
        };
        if (d.Genres.Count > 0)
        {
            list.Add(new("musicbrainz", "CC-BY-NC-SA-3.0", "Genres: MusicBrainz community tags (CC BY-NC-SA 3.0).",
                new Uri("https://creativecommons.org/licenses/by-nc-sa/3.0/")));
        }

        return list;
    }
}
