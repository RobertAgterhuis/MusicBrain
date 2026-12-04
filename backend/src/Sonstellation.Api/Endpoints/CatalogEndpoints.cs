using System.ComponentModel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Contracts;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Api.Endpoints;

/// <summary>Search, artists, neighbourhoods and line-ups (Phase 1).</summary>
internal static class CatalogEndpoints
{
    private static readonly Dictionary<string, RelationType> TypesByWireName =
        Enum.GetValues<RelationType>().ToDictionary(t => t.WireName(), StringComparer.Ordinal);

    public static RouteGroupBuilder MapCatalog(this RouteGroupBuilder api)
    {
        api.MapGet("/search", Search).WithName("searchArtists").WithTags("Search")
            .WithSummary("Typeahead search across artists (persons and groups), with disambiguation.");
        api.MapGet("/artists/{mbid:guid}", GetArtist).WithName("getArtist").WithTags("Artists")
            .WithSummary("Artist detail: name, bio summary, key facts, links and attribution.");
        api.MapGet("/artists/{mbid:guid}/neighborhood", GetNeighborhood).WithName("getNeighborhood").WithTags("Artists")
            .WithSummary("The neighbourhood of an artist: typed, sourced relations, capped and clustered.");
        api.MapGet("/groups/{mbid:guid}/lineup", GetLineup).WithName("getLineup").WithTags("Artists")
            .WithSummary("Members of a group over the years.");
        return api;
    }

    /// <summary>FR-001. Results are ordered by score, then prominence, then MBID (deterministic).</summary>
    /// <param name="q">The text typed so far (1–100 characters).</param>
    /// <param name="limit">Maximum number of hits (1–20).</param>
    private static Results<Ok<SearchResponse>, ValidationProblem, ProblemHttpResult> Search(
        [Description("The text typed so far, e.g. \"King's X\".")] string q,
        [Description("Maximum number of hits (1–20).")] int limit = 10)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 100) return PhaseZero.Invalid("q", "Between 1 and 100 characters.");
        if (limit is < 1 or > 20) return PhaseZero.Invalid("limit", "Between 1 and 20.");
        return PhaseZero.NotYet("FR-001", "Phase 1");
    }

    /// <summary>FR-003 / FR-040 / FR-042.</summary>
    /// <param name="mbid">The MusicBrainz id of the artist.</param>
    private static Results<Ok<ArtistDetailDto>, NotFound<ProblemDetails>, ProblemHttpResult> GetArtist(Guid mbid)
    {
        _ = mbid;
        return PhaseZero.NotYet("FR-003", "Phase 1");
    }

    /// <summary>FR-002 / FR-010 / FR-011 / FR-013 / FR-030. NFR-01: p95 &lt; 200 ms warm, &lt; 800 ms cold.</summary>
    /// <param name="mbid">The MusicBrainz id of the centre artist.</param>
    /// <param name="depth">1 or 2 hops.</param>
    /// <param name="types">Comma-separated relation types, e.g. member_of,side_project. Empty = the lens default.</param>
    /// <param name="at">Show the state in this year (1000–2100). Empty = all years.</param>
    /// <param name="limit">Node cap per expansion (1–200, default 40); the rest is clustered.</param>
    private static Results<Ok<NeighborhoodResponse>, ValidationProblem, NotFound<ProblemDetails>, ProblemHttpResult> GetNeighborhood(
        Guid mbid,
        [Description("1 or 2 hops.")] int depth = 1,
        [Description("Comma-separated relation types, e.g. member_of,side_project.")] string? types = null,
        [Description("Year (1000–2100) for the time slider, e.g. 1994.")] int? at = null,
        [Description("Node cap per expansion (1–200).")] int limit = 40)
    {
        _ = mbid;
        if (depth is < 1 or > 2) return PhaseZero.Invalid("depth", "1 or 2.");
        if (limit is < 1 or > 200) return PhaseZero.Invalid("limit", "Between 1 and 200.");
        if (at is < 1000 or > 2100) return PhaseZero.Invalid("at", "A year between 1000 and 2100.");
        if (types is not null)
        {
            var unknown = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => !TypesByWireName.ContainsKey(t)).ToList();
            if (unknown.Count > 0) return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
        }

        return PhaseZero.NotYet("FR-002", "Phase 1");
    }

    /// <summary>FR-031.</summary>
    /// <param name="mbid">The MusicBrainz id of the group.</param>
    private static Results<Ok<LineupResponse>, NotFound<ProblemDetails>, ProblemHttpResult> GetLineup(Guid mbid)
    {
        _ = mbid;
        return PhaseZero.NotYet("FR-031", "Phase 2");
    }
}
