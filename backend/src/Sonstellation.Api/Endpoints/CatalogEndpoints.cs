using System.ComponentModel.DataAnnotations;
using System.ComponentModel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using Sonstellation.Api.Caching;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Exploration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Api.Endpoints;

/// <summary>Search, artists, neighbourhoods and line-ups (Phase 1).</summary>
/// <summary>ADR 0008 §5: commercial mode (default off). An admin setting from FR-110 on; configuration until then.</summary>
public sealed record LicensingSettings(bool CommercialMode);

internal static class CatalogEndpoints
{
    internal static readonly Dictionary<string, RelationType> TypesByWireName =
        Enum.GetValues<RelationType>().ToDictionary(t => t.WireName(), StringComparer.Ordinal);

    // Contract constraints (ADR 0010, Schemathesis ST202): the schema states exactly what the handlers below accept, so a schema-valid
    // request is never rejected. Minimal APIs do not enforce these attributes; the handlers keep their own checks.
    internal const string LangPattern = "^(en|nl)$";
    internal const string LensPattern = "^(people|sound|credits)$";
    internal const string TypesPattern =
        @"^\s*$|^\s*(member_of|side_project|solo_project|collaboration|featured_on|credit|similar_to|influenced_by)\s*(,\s*(member_of|side_project|solo_project|collaboration|featured_on|credit|similar_to|influenced_by)\s*)*,?\s*$";
    internal const string NonBlankPattern = @"\S";
    internal const string GenrePattern =
        "^(rock|metal|punk|pop|electronic|hiphop|jazz|blues|soulrnb|folk|country|classical|reggae|latin|world|other)(,(rock|metal|punk|pop|electronic|hiphop|jazz|blues|soulrnb|folk|country|classical|reggae|latin|world|other))*$";
    internal const string CountryPattern = "^[A-Z]{2}(,[A-Z]{2}){0,9}$";
    internal const string EraPattern = "^[0-9]{4}-[0-9]{4}$";

    public static RouteGroupBuilder MapCatalog(this RouteGroupBuilder api)
    {
        api.MapGet("/search", Search).WithName("searchArtists").WithTags("Search")
            .WithSummary("Typeahead search across artists (persons and groups), with disambiguation.");
        api.MapGet("/artists/{mbid:guid}", GetArtist).WithName("getArtist").WithTags("Artists")
            .WithSummary("Artist detail: name, key facts, genres, links and attribution.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapGet("/artists/{mbid:guid}/neighborhood", GetNeighborhood).WithName("getNeighborhood").WithTags("Artists")
            .WithSummary("The neighbourhood of an artist: typed, sourced relations, capped and clustered.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapGet("/groups/{mbid:guid}/lineup", GetLineup).WithName("getLineup").WithTags("Artists")
            .WithSummary("Members of a group over the years: every membership period, deterministically ordered.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapGet("/catalog/stats", GetStats).WithName("getCatalogStats").WithTags("Catalog")
            .WithSummary("How many artists and connections the catalogue holds (landing footer); counted once per data version.")
            .Produces(StatusCodes.Status304NotModified);
        api.MapGet("/catalog/additions", GetAdditions).WithName("getCatalogAdditions").WithTags("Catalog")
            .WithSummary("Which sources are still being added to the catalogue after setup (names only), for the notice every visitor sees.");
        return api;
    }

    /// <summary>
    /// D-56 (rule data-additions-v1): names only — no job, no progress, no error — so it answers anyone. A state of the job queue, not of the
    /// catalogue: never in the result cache (keyed by the data version); the reader keeps it five seconds, clients fifteen.
    /// </summary>
    private static async Task<Ok<CatalogAdditionsResponse>> GetAdditions(
        Sonstellation.Application.Ops.DataAdditionsReader additions, HttpContext context, CancellationToken cancellationToken = default)
    {
        var pending = await additions.GetAsync(cancellationToken);
        context.Response.Headers.CacheControl = AdditionsCacheControl;
        return TypedResults.Ok(new CatalogAdditionsResponse([.. pending.Select(Sonstellation.Infrastructure.Ops.OpsWireNames.Name)]));
    }

    internal const string AdditionsCacheControl = "public, max-age=15";

    /// <summary>Design 01 / D-48: the landing footer counts. The counts change only with the data version, so clients may keep them an hour.</summary>
    private static async Task<Results<Ok<CatalogStatsResponse>, StatusCodeHttpResult>> GetStats(
        CatalogStatsReader stats, IGraphReadModel graph, HttpContext context, CancellationToken cancellationToken = default)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken);
        var notModified = Etag.NotModified(context, Etag.For(version.Value, context.Request));
        context.Response.Headers.CacheControl = StatsCacheControl;
        if (notModified) return TypedResults.StatusCode(StatusCodes.Status304NotModified);

        var counts = await stats.GetAsync(cancellationToken);
        // An import may have finished between the two reads: the ETag follows the version the counts belong to.
        if (counts.DataVersion != version) context.Response.Headers.ETag = Etag.For(counts.DataVersion.Value, context.Request);
        return TypedResults.Ok(new CatalogStatsResponse(counts.Artists, counts.Connections, counts.DataVersion.Value));
    }

    internal const string StatsCacheControl = "public, max-age=3600";

    /// <summary>FR-001. Ordered by score, then prominence, then MBID (deterministic).</summary>
    private static async Task<Results<Ok<SearchResponse>, ValidationProblem>> Search(
        IArtistSearch search, IGraphReadModel graph, HttpContext context,
        [Description("The text typed so far, e.g. \"King's X\".")][MinLength(1)][MaxLength(100)][RegularExpression(NonBlankPattern)] string q,
        [Description("Maximum number of hits (1–20).")][Range(1, 20)] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 100) return PhaseZero.Invalid("q", "Between 1 and 100 characters.");
        if (limit is < 1 or > 20) return PhaseZero.Invalid("limit", "Between 1 and 20.");
        var version = await graph.GetDataVersionAsync(cancellationToken);
        Etag.NotModified(context, Etag.For(version.Value, context.Request));
        var hits = await search.SearchAsync(q, limit, cancellationToken);
        return TypedResults.Ok(new SearchResponse(q, [.. hits.Select(CatalogMappers.Hit)], version.Value));
    }

    /// <summary>FR-003 / FR-040 / FR-042.</summary>
    private static async Task<Results<Ok<ArtistDetailDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetArtist(
        [Description("The MusicBrainz id of the artist.")] Guid mbid, IArtistDetails details, IGraphReadModel graph, LicensingSettings licensing,
        ResultCache cache, HttpContext context,
        [Description("Bio language: en (default) or nl; falls back to English.")][RegularExpression(LangPattern)] string? lang = null,
        CancellationToken cancellationToken = default)
    {
        if (lang is not (null or "en" or "nl")) return PhaseZero.Invalid("lang", "en or nl.");
        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        var language = lang ?? "en";
        var dto = await cache.GetOrComputeAsync("artist", version, $"{mbid:D}|{language}|{licensing.CommercialMode}", async ct =>
        {
            var d = await details.GetAsync(new Mbid(mbid), language, ct);
            if (d is null) return null;
            // R-05: genres are CC BY-NC-SA; the policy drops them (and their attribution) in commercial mode.
            var genres = d.Genres.Where(g => CatalogMappers.Allowed(SourceId.MusicBrainz, g.License, licensing.CommercialMode)).Select(g => g.Name).ToList();
            return new ArtistDetailDto(
                CatalogMappers.Summary(d.Artist),
                genres,
                d.Artist.CountryCode,
                CatalogMappers.Bio(d.Bio, licensing.CommercialMode),
                [.. d.Links.Select(l => new ExternalLinkDto(l.Kind.ToString().ToLowerInvariant(), l.Url))],
                CatalogMappers.Attributions(d, genres.Count > 0, licensing.CommercialMode),
                d.DataVersion.Value,
                new DiscographyDto([.. d.Discography.Select(CatalogMappers.ReleaseGroup)], d.DiscographyTotal));
        }, a => a.DataVersion == version.Value, cancellationToken);
        return dto is null ? NotFound(mbid) : TypedResults.Ok(dto);
    }

    /// <summary>FR-002 / FR-010 / FR-011 / FR-013 / FR-030. NFR-01: p95 &lt; 200 ms warm, &lt; 800 ms cold.</summary>
    private static async Task<Results<Ok<NeighborhoodResponse>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetNeighborhood(
        [Description("The MusicBrainz id of the centre artist.")] Guid mbid, IGraphReadModel graph, ResultCache cache, HttpContext context,
        [Description("1 or 2 hops.")][Range(1, 2)] int depth = 1,
        [Description("Comma-separated relation types, e.g. member_of,side_project. Empty = the lens default.")][RegularExpression(TypesPattern)] string? types = null,
        [Description("people (default), sound or credits.")][RegularExpression(LensPattern)] string? lens = null,
        [Description("Year (1000–2100) for the time slider, e.g. 1994.")][Range(1000, 2100)] int? at = null,
        [Description("Node cap per expansion (1–200).")][Range(1, NeighborhoodQuery.MaxLimit)] int limit = NeighborhoodQuery.DefaultLimit,
        [Description("FR-021: comma-separated genre families of the neighbours, e.g. rock,metal.")][RegularExpression(GenrePattern)] string? genre = null,
        [Description("FR-021: comma-separated ISO 3166-1 alpha-2 countries of the neighbours (at most 10), e.g. GB,US.")][RegularExpression(CountryPattern)] string? country = null,
        [Description("FR-021: years the neighbours' life spans must touch, e.g. 1960-1979 (only a known date excludes).")][RegularExpression(EraPattern)] string? era = null,
        CancellationToken cancellationToken = default)
    {
        if (depth is < 1 or > 2) return PhaseZero.Invalid("depth", "1 or 2.");
        if (limit is < 1 or > NeighborhoodQuery.MaxLimit) return PhaseZero.Invalid("limit", "Between 1 and 200.");
        if (at is < 1000 or > 2100) return PhaseZero.Invalid("at", "A year between 1000 and 2100.");
        if (!TryParseLens(lens, out var parsedLens)) return PhaseZero.Invalid("lens", "people, sound or credits.");
        IReadOnlySet<RelationType> typeSet;
        if (string.IsNullOrWhiteSpace(types))
        {
            typeSet = Lenses.DefaultTypes(parsedLens);
        }
        else
        {
            var names = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var unknown = names.Where(t => !TypesByWireName.ContainsKey(t)).ToList();
            if (unknown.Count > 0) return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
            typeSet = names.Select(n => TypesByWireName[n]).ToHashSet();
        }

        if (!TryParseFilter(genre, country, era, out var filter, out var invalid)) return PhaseZero.Invalid(invalid.Field, invalid.Message);

        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);

        var orderedTypes = typeSet.OrderBy(Lenses.CapPriority).Select(t => t.WireName()).ToList();
        var dto = await cache.GetOrComputeAsync("neighborhood", version, NeighborhoodKey(mbid, depth, orderedTypes, parsedLens, at, limit, filter), async ct =>
        {
            if (await graph.FindArtistAsync(new Mbid(mbid), ct) is null) return null;
            var result = await graph.GetNeighborhoodAsync(new NeighborhoodQuery(new Mbid(mbid), depth, typeSet, at, limit, parsedLens, filter), ct);
            return new NeighborhoodResponse(
                mbid,
                [CatalogMappers.Summary(result.Center), .. result.Nodes.Select(CatalogMappers.Summary)],
                [.. result.Edges.Select(CatalogMappers.Relation)],
                [.. result.Clusters.Select(c => new ClusterDto(c.Type.WireName(), c.HiddenCount))],
                at,
                result.DataVersion.Value,
                result.Years is { } y ? new YearRangeDto(y.First, y.Last, y.StillGoing) : null,
                Period.TimeFilterRule,
                at is { } year ? [.. result.Edges.Where(e => e.Period.StatusIn(year) == TimeStatus.DateUnknown).Select(e => e.Id.Value)] : [],
                NeighbourFilter.RuleVersion,
                [.. (result.Facets ?? []).Select(f => new FacetDto(f.Dimension, f.Dimension == "genre" ? f.Value.ToLowerInvariant() : f.Value, f.Count))],
                orderedTypes);
        }, n => n.DataVersion == version.Value, cancellationToken);
        return dto is null ? NotFound(mbid) : TypedResults.Ok(dto);
    }

    /// <summary>Slice 4.0l: the result-cache key of a neighbourhood, built from the validated query only (sets in a fixed order).</summary>
    internal static string NeighborhoodKey(Guid mbid, int depth, IEnumerable<string> orderedTypes, Lens lens, int? at, int limit, NeighbourFilter filter) =>
        string.Join('|', $"{mbid:D}", depth, string.Join(',', orderedTypes), lens, at?.ToString(CultureInfo.InvariantCulture) ?? "-", limit,
            string.Join(',', filter.GenreFamilies.Select(f => f.ToString()).Order(StringComparer.Ordinal)),
            string.Join(',', filter.Countries.Order(StringComparer.Ordinal)),
            filter.Era is { } era ? $"{era.From}-{era.To}" : "-");

    /// <summary>FR-031.</summary>
    private static async Task<Results<Ok<LineupResponse>, ProblemHttpResult, StatusCodeHttpResult>> GetLineup(
        [Description("The MusicBrainz id of the group.")] Guid mbid, IGraphReadModel graph, HttpContext context,
        CancellationToken cancellationToken = default)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        if (await graph.FindArtistAsync(new Mbid(mbid), cancellationToken) is null) return NotFound(mbid);

        var members = await graph.GetLineupAsync(new Mbid(mbid), cancellationToken);
        return TypedResults.Ok(new LineupResponse(
            mbid,
            [.. members.Select(m => new LineupMemberDto(CatalogMappers.Summary(m.Member), [.. m.Memberships.Select(CatalogMappers.Relation)]))],
            version.Value,
            LineupOrder.RuleVersion));
    }

    private static readonly Dictionary<string, GenreFamily> FamiliesByWireName =
        Enum.GetValues<GenreFamily>().ToDictionary(f => f.ToString().ToLowerInvariant(), StringComparer.Ordinal);

    /// <summary>FR-021: the neighbour filters from the query. The patterns already checked the shape; here ranges and duplicates.</summary>
    private static bool TryParseFilter(string? genre, string? country, string? era, out NeighbourFilter filter, out (string Field, string Message) invalid)
    {
        filter = NeighbourFilter.None;
        invalid = default;
        var families = new HashSet<GenreFamily>();
        foreach (var name in Split(genre))
        {
            if (!FamiliesByWireName.TryGetValue(name, out var family)) return Fail("genre", $"Unknown genre family: {name}.", out invalid);
            families.Add(family);
        }

        var countries = Split(country).ToHashSet(StringComparer.Ordinal);
        if (countries.Count > NeighbourFilter.MaxCountries || countries.Any(c => c.Length != 2 || !c.All(char.IsAsciiLetterUpper)))
        {
            return Fail("country", "At most 10 ISO 3166-1 alpha-2 codes in upper case, e.g. GB,US.", out invalid);
        }

        Era? range = null;
        if (!string.IsNullOrEmpty(era))
        {
            var parts = era.Split('-');
            if (parts.Length != 2 || !int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var to)
                || from is < 1000 or > 2100 || to is < 1000 or > 2100 || to < from)
            {
                return Fail("era", "Two years between 1000 and 2100, the first not after the second, e.g. 1960-1979.", out invalid);
            }

            range = new Era(from, to);
        }

        filter = new NeighbourFilter(families, countries, range);
        return true;

        static IEnumerable<string> Split(string? text) => string.IsNullOrEmpty(text) ? [] : text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        static bool Fail(string field, string message, out (string Field, string Message) invalid)
        {
            invalid = (field, message);
            return false;
        }
    }

    internal static bool TryParseLens(string? text, out Lens lens)
    {
        // Exactly the names in LensPattern: no numeric values ("1") and no case variants, so schema and handler agree.
        lens = text switch { "sound" => Lens.Sound, "credits" => Lens.Credits, _ => Lens.People };
        return text is null or "people" or "sound" or "credits";
    }

    private static ProblemHttpResult NotFound(Guid mbid) => TypedResults.Problem(
        title: "Artist not found", detail: $"No artist with MBID {mbid} in the current data version.", statusCode: StatusCodes.Status404NotFound);
}
