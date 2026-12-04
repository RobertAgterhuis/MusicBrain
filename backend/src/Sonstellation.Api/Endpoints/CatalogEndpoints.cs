using System.ComponentModel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Contracts;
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
    private static readonly Dictionary<string, RelationType> TypesByWireName =
        Enum.GetValues<RelationType>().ToDictionary(t => t.WireName(), StringComparer.Ordinal);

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
            .WithSummary("Members of a group over the years.");
        return api;
    }

    /// <summary>FR-001. Ordered by score, then prominence, then MBID (deterministic).</summary>
    private static async Task<Results<Ok<SearchResponse>, ValidationProblem>> Search(
        IArtistSearch search, IGraphReadModel graph, HttpContext context,
        [Description("The text typed so far, e.g. \"King's X\".")] string q,
        [Description("Maximum number of hits (1–20).")] int limit = 10,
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
        HttpContext context,
        [Description("Bio language: en (default) or nl; falls back to English.")] string? lang = null,
        CancellationToken cancellationToken = default)
    {
        if (lang is not (null or "en" or "nl")) return PhaseZero.Invalid("lang", "en or nl.");
        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        var d = await details.GetAsync(new Mbid(mbid), lang ?? "en", cancellationToken);
        if (d is null) return NotFound(mbid);
        // R-05: genres are CC BY-NC-SA; the policy drops them (and their attribution) in commercial mode.
        var genres = d.Genres.Where(g => CatalogMappers.Allowed(SourceId.MusicBrainz, g.License, licensing.CommercialMode)).Select(g => g.Name).ToList();
        return TypedResults.Ok(new ArtistDetailDto(
            CatalogMappers.Summary(d.Artist),
            genres,
            d.Artist.CountryCode,
            CatalogMappers.Bio(d.Bio, licensing.CommercialMode),
            [.. d.Links.Select(l => new ExternalLinkDto(l.Kind.ToString().ToLowerInvariant(), l.Url))],
            CatalogMappers.Attributions(d, genres.Count > 0, licensing.CommercialMode),
            d.DataVersion.Value));
    }

    /// <summary>FR-002 / FR-010 / FR-011 / FR-013 / FR-030. NFR-01: p95 &lt; 200 ms warm, &lt; 800 ms cold.</summary>
    private static async Task<Results<Ok<NeighborhoodResponse>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetNeighborhood(
        [Description("The MusicBrainz id of the centre artist.")] Guid mbid, IGraphReadModel graph, HttpContext context,
        [Description("1 or 2 hops.")] int depth = 1,
        [Description("Comma-separated relation types, e.g. member_of,side_project. Empty = the lens default.")] string? types = null,
        [Description("people (default), sound or credits.")] string? lens = null,
        [Description("Year (1000–2100) for the time slider, e.g. 1994.")] int? at = null,
        [Description("Node cap per expansion (1–200).")] int limit = NeighborhoodQuery.DefaultLimit,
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

        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        if (await graph.FindArtistAsync(new Mbid(mbid), cancellationToken) is null) return NotFound(mbid);

        var result = await graph.GetNeighborhoodAsync(new NeighborhoodQuery(new Mbid(mbid), depth, typeSet, at, limit, parsedLens), cancellationToken);
        return TypedResults.Ok(new NeighborhoodResponse(
            mbid,
            [CatalogMappers.Summary(result.Center), .. result.Nodes.Select(CatalogMappers.Summary)],
            [.. result.Edges.Select(CatalogMappers.Relation)],
            [.. result.Clusters.Select(c => new ClusterDto(c.Type.WireName(), c.HiddenCount))],
            at,
            result.DataVersion.Value));
    }

    /// <summary>FR-031.</summary>
    private static Results<Ok<LineupResponse>, NotFound<ProblemDetails>, ProblemHttpResult> GetLineup(Guid mbid)
    {
        _ = mbid;
        return PhaseZero.NotYet("FR-031", "Phase 2");
    }

    private static bool TryParseLens(string? text, out Lens lens)
    {
        lens = Lens.People;
        return text is null || Enum.TryParse(text, ignoreCase: true, out lens) && Enum.IsDefined(lens);
    }

    private static ProblemHttpResult NotFound(Guid mbid) => TypedResults.Problem(
        title: "Artist not found", detail: $"No artist with MBID {mbid} in the current data version.", statusCode: StatusCodes.Status404NotFound);
}
