using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Api.Endpoints;

/// <summary>Paths, narration, discovery and natural-language questions (Phases 2 and 3; sketched in Phase 0).</summary>
internal static class DiscoveryEndpoints
{
    public static RouteGroupBuilder MapDiscovery(this RouteGroupBuilder api)
    {
        api.MapGet("/paths", GetPath).WithName("getPath").WithTags("Paths")
            .WithSummary("Shortest path between two artists over the selected relation types.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapGet("/narration/path/{pathId}", StreamPathNarration).WithName("streamPathNarration").WithTags("Narration")
            .WithSummary("Grounded narration of a path, streamed as server-sent events; every segment cites its evidence.")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");
        api.MapGet("/surprise", Surprise).WithName("surprise").WithTags("Discovery")
            .WithSummary("Seeded jump to a less-explored region at graph distance 2–4.");
        api.MapPost("/query", Query).WithName("query").WithTags("Query")
            .WithSummary("Natural-language question → interpreted query (shown and editable) → deterministic results.");
        return api;
    }

    /// <summary>FR-050 / FR-051. Deterministic: bidirectional breadth-first search, tie-break on hops, then cost, then id sequence (PathRules).</summary>
    private static async Task<Results<Ok<PathResponse>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetPath(
        PathFinder finder, IGraphReadModel graph, HttpContext context,
        [Description("MBID of the start artist.")] Guid from,
        [Description("MBID of the target artist.")] Guid to,
        [Description("Comma-separated relation types, e.g. member_of,collaboration. Empty = every type.")]
        [RegularExpression(CatalogEndpoints.TypesPattern)] string? types = null,
        [Description("Maximum number of hops (1–6).")][Range(1, PathQuery.MaxMaxHops)] int maxHops = PathQuery.DefaultMaxHops,
        CancellationToken cancellationToken = default)
    {
        if (from == Guid.Empty || to == Guid.Empty) return PhaseZero.Invalid("from", "Both from and to are required.");
        if (from == to) return PhaseZero.Invalid("to", "Choose two different artists.");
        if (maxHops is < 1 or > PathQuery.MaxMaxHops) return PhaseZero.Invalid("maxHops", "Between 1 and 6.");
        IReadOnlySet<RelationType> typeSet = PathQuery.AllTypes;
        if (!string.IsNullOrWhiteSpace(types))
        {
            var names = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var unknown = names.Where(t => !CatalogEndpoints.TypesByWireName.ContainsKey(t)).ToList();
            if (unknown.Count > 0) return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
            typeSet = names.Select(n => CatalogEndpoints.TypesByWireName[n]).ToHashSet();
        }

        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        foreach (var (name, id) in new[] { ("from", from), ("to", to) })
        {
            if (await graph.FindArtistAsync(new Mbid(id), cancellationToken) is null)
            {
                return TypedResults.Problem(title: "Artist not found", detail: $"No artist with MBID {id} ({name}) in the current data version.",
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        var result = await finder.FindAsync(new PathQuery(new Mbid(from), new Mbid(to), typeSet, maxHops), cancellationToken);
        return TypedResults.Ok(new PathResponse(
            result.Id.Value,
            result.Outcome switch { PathOutcome.Found => "found", PathOutcome.NoPath => "no_path", _ => "budget_exceeded" },
            from,
            to,
            [.. result.Nodes.Select(CatalogMappers.Summary)],
            [.. result.Hops.Select((r, i) => new PathHopDto(i, CatalogMappers.Relation(r)))],
            (int)Math.Min(result.AlternativeCount, int.MaxValue),
            PathRules.Version,
            result.DataVersion.Value));
    }

    /// <summary>FR-052 / AI-02 / AI-07. Event types: start, segment, end, error (contracts/narration-schema.json).</summary>
    private static ProblemHttpResult StreamPathNarration(string pathId)
    {
        _ = pathId;
        return PhaseZero.NotYet("FR-052", "Phase 2");
    }

    /// <summary>FR-060. Same seed + data version → same target.</summary>
    private static Results<Ok<SurpriseResponse>, ProblemHttpResult> Surprise(
        [Description("MBID of the current centre.")] Guid from,
        [Description("Seed from the URL, e.g. 1979.")] long seed)
    {
        _ = (from, seed);
        return PhaseZero.NotYet("FR-060", "Phase 2");
    }

    /// <summary>FR-080 / AI-04. The interpreted query conforms to contracts/query-schema.json and is validated before it runs.</summary>
    private static Results<Ok<QueryResponse>, ValidationProblem, ProblemHttpResult> Query(QueryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Question) && request.InterpretedQuery is null)
            return PhaseZero.Invalid("question", "Ask a question or send an interpreted query.");
        if (request.Question is { Length: > 300 }) return PhaseZero.Invalid("question", "At most 300 characters.");
        return PhaseZero.NotYet("FR-080", "Phase 3");
    }
}
