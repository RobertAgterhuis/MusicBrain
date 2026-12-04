using System.ComponentModel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Contracts;

namespace Sonstellation.Api.Endpoints;

/// <summary>Paths, narration, discovery and natural-language questions (Phases 2 and 3; sketched in Phase 0).</summary>
internal static class DiscoveryEndpoints
{
    public static RouteGroupBuilder MapDiscovery(this RouteGroupBuilder api)
    {
        api.MapGet("/paths", GetPath).WithName("getPath").WithTags("Paths")
            .WithSummary("Shortest path(s) between two artists over the selected relation types.");
        api.MapGet("/narration/path/{pathId}", StreamPathNarration).WithName("streamPathNarration").WithTags("Narration")
            .WithSummary("Grounded narration of a path, streamed as server-sent events; every segment cites its evidence.")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");
        api.MapGet("/surprise", Surprise).WithName("surprise").WithTags("Discovery")
            .WithSummary("Seeded jump to a less-explored region at graph distance 2–4.");
        api.MapPost("/query", Query).WithName("query").WithTags("Query")
            .WithSummary("Natural-language question → interpreted query (shown and editable) → deterministic results.");
        return api;
    }

    /// <summary>FR-050. Deterministic: breadth-first search, tie-break on hops, then confidence, then MBID sequence.</summary>
    private static Results<Ok<PathResponse>, ValidationProblem, NotFound<ProblemDetails>, ProblemHttpResult> GetPath(
        [Description("MBID of the start artist.")] Guid from,
        [Description("MBID of the target artist.")] Guid to,
        [Description("Comma-separated relation types; empty = all factual types.")] string? types = null)
    {
        if (from == Guid.Empty || to == Guid.Empty) return PhaseZero.Invalid("from", "Both from and to are required.");
        if (from == to) return PhaseZero.Invalid("to", "Choose two different artists.");
        _ = types;
        return PhaseZero.NotYet("FR-050", "Phase 2");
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
