using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Caching;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Exploration;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Query;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using Sonstellation.Domain.Paths;
using Sonstellation.Domain.Query;

namespace Sonstellation.Api.Endpoints;

/// <summary>Paths, narration, discovery and natural-language questions (Phases 2 and 3; sketched in Phase 0).</summary>
internal static class DiscoveryEndpoints
{
    public static RouteGroupBuilder MapDiscovery(this RouteGroupBuilder api)
    {
        api.MapGet("/paths", GetPath).WithName("getPath").WithTags("Paths")
            .WithSummary("Shortest path between two artists over the selected relation types.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapGet("/narration/path", StreamPathNarration).WithName("streamPathNarration").WithTags("Narration")
            .WithSummary("Grounded narration of the path GET /paths finds for the same query, streamed as server-sent events.")
            .Produces<string>(StatusCodes.Status200OK, contentType: "text/event-stream")
            .ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/surprise", Surprise).WithName("surprise").WithTags("Discovery")
            .WithSummary("Seeded jump to a less-explored region at graph distance 2–4.")
            .ProducesProblem(StatusCodes.Status404NotFound).Produces(StatusCodes.Status304NotModified);
        api.MapPost("/query", Query).WithName("query").WithTags("Query")
            .WithSummary("Natural-language question → interpreted query (shown and editable) → deterministic results. A question is read on your own AI key (D-57); an edited query runs without a model call.")
            .ProducesProblem(StatusCodes.Status401Unauthorized).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests).ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            // Security review 3.7: its own, tighter window (an edited query costs no AI but real database time) and a small body.
            .RequireRateLimiting(QueryRateLimit.Policy)
            .WithMetadata(new RequestSizeLimitAttribute(QueryRateLimit.MaxBodyBytes));
        return api;
    }

    /// <summary>FR-050 / FR-051. Deterministic: bidirectional breadth-first search, tie-break on hops, then cost, then id sequence (PathRules).</summary>
    private static async Task<Results<Ok<PathResponse>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetPath(
        PathFinder finder, IGraphReadModel graph, ResultCache cache, HttpContext context,
        [Description("MBID of the start artist.")] Guid from,
        [Description("MBID of the target artist.")] Guid to,
        [Description("Comma-separated relation types, e.g. member_of,collaboration. Empty = every type.")]
        [RegularExpression(CatalogEndpoints.TypesPattern)] string? types = null,
        [Description("Maximum number of hops (1–6).")][Range(1, PathQuery.MaxMaxHops)] int maxHops = PathQuery.DefaultMaxHops,
        [Description("Also walk Discogs writer credits (mostly songwriters of covers); off by default (D-33, path-rule-v2).")] bool writerCredits = false,
        CancellationToken cancellationToken = default)
    {
        if (from == Guid.Empty || to == Guid.Empty) return PhaseZero.Invalid("from", "Both from and to are required.");
        if (from == to) return PhaseZero.Invalid("to", "Choose two different artists.");
        if (maxHops is < 1 or > PathQuery.MaxMaxHops) return PhaseZero.Invalid("maxHops", "Between 1 and 6.");
        if (!TryParseTypes(types, out var typeSet, out var unknown))
        {
            return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
        }

        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        var key = $"{from:D}|{to:D}|{TypesKey(typeSet)}|{maxHops}|{writerCredits}";
        var lookup = await cache.GetOrComputeAsync("paths", version, key, async ct =>
        {
            foreach (var (name, id) in new[] { ("from", from), ("to", to) })
            {
                if (await graph.FindArtistAsync(new Mbid(id), ct) is null) return new PathLookup(null, name, id);
            }

            var result = await finder.FindAsync(new PathQuery(new Mbid(from), new Mbid(to), typeSet, maxHops, writerCredits), ct);
            return new PathLookup(new PathResponse(
                result.Id.Value,
                result.Outcome switch { PathOutcome.Found => "found", PathOutcome.NoPath => "no_path", _ => BudgetExceeded },
                from,
                to,
                [.. result.Nodes.Select(CatalogMappers.Summary)],
                [.. result.Hops.Select((r, i) => new PathHopDto(i, CatalogMappers.Relation(r)))],
                (int)Math.Min(result.AlternativeCount, int.MaxValue),
                PathRules.Version,
                result.DataVersion.Value,
                [.. result.Alternatives.Select(a => new PathRouteDto(
                    [.. a.Nodes.Select(CatalogMappers.Summary)],
                    [.. a.Hops.Select((r, i) => new PathHopDto(i, CatalogMappers.Relation(r)))]))],
                PathAlternatives.Version), null, null);
        }, l => Cacheable(l, version), cancellationToken);

        if (lookup!.Response is { } response) return TypedResults.Ok(response);
        return TypedResults.Problem(title: "Artist not found", detail: $"No artist with MBID {lookup.MissingId} ({lookup.MissingName}) in the current data version.",
            statusCode: StatusCodes.Status404NotFound);
    }

    internal const string BudgetExceeded = "budget_exceeded";

    /// <summary>Slice 4.0l: a path search that reached a budget (its time limit among them) is not stored; found and no_path depend on the data alone.</summary>
    internal static bool Cacheable(PathLookup lookup, DataVersion version) =>
        lookup.Response is { } r && r.Outcome != BudgetExceeded && r.DataVersion == version.Value;

    /// <summary>Slice 4.0l: surprise-v1 stops only on its time limit with budget_exceeded; that answer is not stored.</summary>
    internal static bool Cacheable(SurpriseResponse response, DataVersion version) => response.Outcome != BudgetExceeded && response.DataVersion == version.Value;

    /// <summary>The relation types of a validated query in a fixed order, for result-cache keys.</summary>
    internal static string TypesKey(IReadOnlySet<RelationType> types) => string.Join(',', types.Select(t => t.WireName()).Order(StringComparer.Ordinal));

    /// <summary>The answer of a path lookup: the response, or which artist was not found (shared by concurrent identical requests).</summary>
    internal sealed record PathLookup(PathResponse? Response, string? MissingName, Guid? MissingId);

    /// <summary>
    /// FR-052 / AI-02 / AI-07: the same query as GET /paths; the path found is narrated. Event types start, segment, end and error
    /// (contracts/narration-schema.json). Only segments that pass the evidence check are sent. A route that is not found answers one error
    /// event (path_not_found); an unknown artist answers 404 before the stream starts.
    /// </summary>
    private static async Task<IResult> StreamPathNarration(
        PathFinder finder, IGraphReadModel graph, PathNarrator narrator, ICurrentUser user, HttpContext context,
        [Description("MBID of the start artist.")] Guid from,
        [Description("MBID of the target artist.")] Guid to,
        [Description("Comma-separated relation types, as for GET /paths.")]
        [RegularExpression(CatalogEndpoints.TypesPattern)] string? types = null,
        [Description("Maximum number of hops (1–6).")][Range(1, PathQuery.MaxMaxHops)] int maxHops = PathQuery.DefaultMaxHops,
        [Description("Also walk Discogs writer credits (mostly songwriters of covers); off by default (D-33, path-rule-v2).")] bool writerCredits = false,
        CancellationToken cancellationToken = default)
    {
        if (from == Guid.Empty || to == Guid.Empty) return PhaseZero.Invalid("from", "Both from and to are required.");
        if (from == to) return PhaseZero.Invalid("to", "Choose two different artists.");
        if (maxHops is < 1 or > PathQuery.MaxMaxHops) return PhaseZero.Invalid("maxHops", "Between 1 and 6.");
        if (!TryParseTypes(types, out var typeSet, out var unknown))
        {
            return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
        }

        foreach (var (name, id) in new[] { ("from", from), ("to", to) })
        {
            if (await graph.FindArtistAsync(new Mbid(id), cancellationToken) is null)
            {
                return TypedResults.Problem(title: "Artist not found", detail: $"No artist with MBID {id} ({name}) in the current data version.",
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        var path = await finder.FindAsync(new PathQuery(new Mbid(from), new Mbid(to), typeSet, maxHops, writerCredits), cancellationToken);
        // D-57: the caller is the validated token's subject. Since slice 4.9 nobody gets here without the right to use the app; the
        // narrator still refuses a caller without an identity by itself (sign_in_required), as a second line. A new story needs the asker's own key.
        var caller = AiCallers.For(user);
        var events = path.Outcome == PathOutcome.Found
            ? narrator.NarrateAsync(path, caller, cancellationToken)
            : NotFound(path.Outcome);
        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.ServerSentEvents(Sse(events, cancellationToken));
    }

    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static async IAsyncEnumerable<SseItem<string>> Sse(IAsyncEnumerable<NarrationEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var e in events.WithCancellation(cancellationToken))
        {
            var (type, payload) = e switch
            {
                NarrationStarted s => ("start", JsonSerializer.Serialize(
                    new NarrationStartEvent(s.NarrationId.ToString(), s.Model, s.PromptVersion, s.DataVersion, s.Cached, s.PersonalDataIncluded), EventJson)),
                NarrationSegmentEmitted s => ("segment", JsonSerializer.Serialize(new NarrationSegmentEvent(s.Index, new NarrationSegmentDto(
                    s.Segment.HopIndex, s.Segment.Text, [.. s.Segment.EvidenceRelationIds.Select(r => r.Value)], s.Segment.EvidenceSnippetIds)),
                    EventJson)),
                NarrationEnded s => ("end", JsonSerializer.Serialize(new NarrationEndEvent(s.SegmentsEmitted, s.SegmentsDropped, s.EvidenceCoverage),
                    EventJson)),
                NarrationFailed s => ("error", JsonSerializer.Serialize(new NarrationErrorEvent(s.Code, s.Detail), EventJson)),
                _ => throw new InvalidOperationException($"Unknown narration event {e.GetType().Name}."),
            };
            yield return new SseItem<string>(payload, type);
        }
    }

    private static async IAsyncEnumerable<NarrationEvent> NotFound(PathOutcome outcome)
    {
        await Task.CompletedTask;
        yield return new NarrationFailed("path_not_found", outcome == PathOutcome.NoPath
            ? "No route within the hop limit."
            : "The search stopped at its work limit before finding a route.");
    }

    private static bool TryParseTypes(string? types, out IReadOnlySet<RelationType> typeSet, out IReadOnlyList<string> unknown)
    {
        typeSet = PathQuery.AllTypes;
        unknown = [];
        if (string.IsNullOrWhiteSpace(types)) return true;
        var names = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        unknown = [.. names.Where(t => !CatalogEndpoints.TypesByWireName.ContainsKey(t))];
        if (unknown.Count > 0) return false;
        typeSet = names.Select(n => CatalogEndpoints.TypesByWireName[n]).ToHashSet();
        return true;
    }

    /// <summary>FR-060. Same centre + seed + relation types + data version → same target (rule surprise-v1).</summary>
    private static async Task<Results<Ok<SurpriseResponse>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> Surprise(
        SurpriseFinder finder, IGraphReadModel graph, ResultCache cache, HttpContext context,
        [Description("MBID of the current centre.")] Guid from,
        [Description("Seed from the URL, 0 to 2^53 − 1, e.g. 1979.")][Range(0, SurpriseRule.MaxSeed)] long seed,
        [Description("people (default), sound or credits: the relation types walked.")][RegularExpression(CatalogEndpoints.LensPattern)] string? lens = null,
        [Description("Comma-separated relation types; overrides the lens.")][RegularExpression(CatalogEndpoints.TypesPattern)] string? types = null,
        CancellationToken cancellationToken = default)
    {
        if (seed is < 0 or > SurpriseRule.MaxSeed) return PhaseZero.Invalid("seed", "A whole number from 0 to 2^53 − 1.");
        if (!CatalogEndpoints.TryParseLens(lens, out var parsedLens)) return PhaseZero.Invalid("lens", "people, sound or credits.");
        IReadOnlySet<RelationType> typeSet = Lenses.DefaultTypes(parsedLens);
        if (!string.IsNullOrWhiteSpace(types))
        {
            if (!TryParseTypes(types, out var chosen, out var unknown)) return PhaseZero.Invalid("types", $"Unknown relation type(s): {string.Join(", ", unknown)}.");
            typeSet = chosen;
        }

        var version = await graph.GetDataVersionAsync(cancellationToken);
        if (Etag.NotModified(context, Etag.For(version.Value, context.Request))) return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        var dto = await cache.GetOrComputeAsync("surprise", version, $"{from:D}|{seed.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{TypesKey(typeSet)}", async ct =>
        {
            if (await graph.FindArtistAsync(new Mbid(from), ct) is null) return null;
            var result = await finder.FindAsync(new Mbid(from), typeSet, seed, ct);
            return new SurpriseResponse(
                from,
                seed,
                result.Outcome switch { SurpriseOutcome.Found => "found", SurpriseOutcome.Isolated => "isolated", _ => BudgetExceeded },
                result.Target is { } t ? CatalogMappers.Summary(t) : null,
                result.Distance,
                result.Candidates,
                SurpriseRule.RuleVersion,
                result.DataVersion.Value);
        }, r => Cacheable(r, version), cancellationToken);
        return dto is null
            ? TypedResults.Problem(title: "Artist not found", detail: $"No artist with MBID {from} in the current data version.", statusCode: StatusCodes.Status404NotFound)
            : TypedResults.Ok(dto);
    }

    /// <summary>FR-080 / AI-04. The interpreted query conforms to contracts/query-schema.json and is validated before it runs.</summary>
    private static async Task<Results<Ok<QueryResponse>, ValidationProblem, ProblemHttpResult>> Query(
        QueryRequest request, QueryService queries, ICurrentUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var hasQuestion = !string.IsNullOrWhiteSpace(request.Question);
        var hasQuery = request.InterpretedQuery is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined };
        if (hasQuestion == hasQuery) return PhaseZero.Invalid("question", "Ask a question or send an interpreted query, not both.");
        if (request.Question is { Length: > QueryPrompt.MaxQuestionLength }) return PhaseZero.Invalid("question", "At most 300 characters.");

        var answer = hasQuery
            ? await queries.RunAsync(request.InterpretedQuery!.Value.GetRawText(), cancellationToken)
            : await queries.AskAsync(request.Question!, AiCallers.For(user), cancellationToken);
        return answer.Outcome switch
        {
            // D-57: a question is read by a model on the asker's own key, or not at all. An edited query calls no model and runs for anyone.
            QueryAnswerOutcome.SignInRequired => QueryProblem(StatusCodes.Status401Unauthorized, NarrationErrorCodes.SignInRequired,
                "Sign in and add your own AI key to ask a question in words. Edited queries still run."),
            QueryAnswerOutcome.NoKey => QueryProblem(StatusCodes.Status409Conflict, NarrationErrorCodes.NoKey,
                "Add your own AI key to ask a question in words. Edited queries still run."),
            QueryAnswerOutcome.KeyOtherEndpoint => QueryProblem(StatusCodes.Status409Conflict, NarrationErrorCodes.KeyOtherEndpoint,
                "Your AI key was entered for another provider or address than this installation now uses. Enter a key for the current one."),
            QueryAnswerOutcome.KeyRefused => QueryProblem(StatusCodes.Status409Conflict, NarrationErrorCodes.KeyRefused,
                "The AI provider refused your key. Check it at the provider and enter it again."),
            QueryAnswerOutcome.QuotaReached => QueryProblem(StatusCodes.Status429TooManyRequests, NarrationErrorCodes.QuotaExceeded,
                "The daily number of questions is used up. Edited queries still run."),
            QueryAnswerOutcome.CapReached => QueryProblem(StatusCodes.Status429TooManyRequests, NarrationErrorCodes.CapReached,
                "Your own AI budget for this month is used up. Edited queries still run."),
            QueryAnswerOutcome.PriceUnknown => QueryProblem(StatusCodes.Status503ServiceUnavailable, NarrationErrorCodes.PriceUnknown,
                "No price is set for the query model, so it is not called."),
            QueryAnswerOutcome.ProviderUnavailable => QueryProblem(StatusCodes.Status503ServiceUnavailable, "provider_unavailable",
                "The AI provider could not be reached. Try again later."),
            QueryAnswerOutcome.Busy => QueryProblem(StatusCodes.Status503ServiceUnavailable, "busy", "Too many questions run at once. Try again shortly."),
            _ => TypedResults.Ok(new QueryResponse(
                answer.Outcome switch
                {
                    QueryAnswerOutcome.Found => "found",
                    QueryAnswerOutcome.CannotExpress => "cannot_express",
                    QueryAnswerOutcome.TimedOut => "timed_out",
                    _ => "invalid",
                },
                answer.QueryJson is null ? null : JsonElement.Parse(answer.QueryJson),
                [.. answer.Results.Select(CatalogMappers.Summary)],
                answer.Truncated,
                answer.Errors,
                answer.Model,
                answer.PromptVersion,
                answer.DataVersion,
                [QueryReader.RuleVersion, QueryRules.RuleVersion, QueryExecution.RuleVersion])),
        };
    }

    private static ProblemHttpResult QueryProblem(int status, string code, string detail) => TypedResults.Problem(
        title: status switch
        {
            StatusCodes.Status429TooManyRequests => "Limit reached",
            StatusCodes.Status401Unauthorized => "Sign in",
            StatusCodes.Status409Conflict => "Your own AI key is needed",
            _ => "AI unavailable",
        },
        detail: detail,
        statusCode: status,
        type: "https://sonstellation.app/problems/" + code.Replace('_', '-'),
        extensions: new Dictionary<string, object?> { ["code"] = code });
}

/// <summary>FR-080 / NFR-05: the rate-limit policy of <c>POST /query</c> and its body limit.</summary>
internal static class QueryRateLimit
{
    public const string Policy = "query";

    public const long MaxBodyBytes = 16_384;
}
