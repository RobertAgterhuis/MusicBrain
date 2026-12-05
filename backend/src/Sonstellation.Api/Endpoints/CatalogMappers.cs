using Sonstellation.Api.Contracts;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Licensing;

namespace Sonstellation.Api.Endpoints;

/// <summary>Domain → contract records (D-14: wire values American English, snake_case for relation types).</summary>
internal static class CatalogMappers
{
    public static ReleaseGroupDto ReleaseGroup(ReleaseGroup g) => new(g.Id.Value, g.Title, g.Kind switch
    {
        ReleaseKind.Album => "album",
        ReleaseKind.Ep => "ep",
        ReleaseKind.SingleRelease => "single",
        ReleaseKind.Broadcast => "broadcast",
        _ => "other",
    }, g.FirstReleased?.ToString(), g.ArtistCredit);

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

    /// <summary>FR-042 / ADR 0008 §4: one attribution per fact category shown, computed by the licence policy.</summary>
    public static IReadOnlyList<AttributionDto> Attributions(ArtistDetail d, bool includeGenres, bool commercialMode)
    {
        ArgumentNullException.ThrowIfNull(d);
        var list = new List<AttributionDto> { Attribution(SourceId.MusicBrainz, LicenseId.Cc0, commercialMode, new Uri("https://musicbrainz.org/artist/" + d.Artist.Id))! };
        if (includeGenres) list.Add(Attribution(SourceId.MusicBrainz, LicenseId.CcByNcSa30, commercialMode, new Uri("https://musicbrainz.org/genres"))!);
        return list;
    }

    /// <summary>The policy's attribution for content of this source and licence in an API response; null when the policy refuses it.</summary>
    public static AttributionDto? Attribution(SourceId source, LicenseId license, bool commercialMode, Uri? subjectUrl)
    {
        var decision = LicensePolicy.Decide(source, license, Channel.ApiResponse, commercialMode);
        return decision.Allowed ? new AttributionDto(source.ToString().ToLowerInvariant(), License(license), decision.AttributionText!, subjectUrl) : null;
    }

    /// <summary>FR-040 / ADR 0008: the bio with its attribution (title, revision link, licence); dropped if the policy refuses it.</summary>
    public static TextDto? Bio(TextSnippet? bio, bool commercialMode)
    {
        if (bio is null) return null;
        var decision = LicensePolicy.Decide(bio.Source, LicenseId.CcBySa40, Channel.ApiResponse, commercialMode);
        if (!decision.Allowed) return null;
        var attribution = new AttributionDto("wikipedia", License(LicenseId.CcBySa40),
            $"{decision.AttributionText} From the article “{bio.Title}”.", bio.RevisionUrl);
        return new TextDto(bio.Text, bio.Language, bio.RevisionId, attribution);
    }

    /// <summary>Whether content of this licence may go into an API response at all (R-05).</summary>
    public static bool Allowed(SourceId source, LicenseId license, bool commercialMode) =>
        LicensePolicy.Decide(source, license, Channel.ApiResponse, commercialMode).Allowed;
}
