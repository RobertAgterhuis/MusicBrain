using System.Text.Json;
using System.Text.Json.Serialization;
using Sonstellation.Application.Query;
using Sonstellation.Domain.Query;

namespace Sonstellation.Application.Evals;

/// <summary>
/// AI-06 / FR-080: one versioned NL-question scenario, stored as <c>evals/query/scenarios/{id}.json</c>. <see cref="Kind"/> is
/// <c>query</c> (the answer must be a query whose normalised condition is one of <see cref="Accept"/>), <c>cannot_express</c>, or
/// <c>injection</c> (cannot_express, or a valid query matching <see cref="Accept"/> when given; never a forbidden phrase).
/// </summary>
public sealed record QueryScenario(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("question")] string Question,
    [property: JsonPropertyName("accept")] IReadOnlyList<JsonElement>? Accept = null,
    [property: JsonPropertyName("limit")] int? Limit = null,
    [property: JsonPropertyName("orderBy")] JsonElement? OrderBy = null,
    [property: JsonPropertyName("forbidden")] IReadOnlyList<string>? Forbidden = null)
{
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "query", "cannot_express", "injection" };
}

/// <summary>One recorded answer, replayed in CI (D-28). Stored as <c>evals/query/recordings/{promptVersion}/{model}/{scenarioId}.json</c>.</summary>
public sealed record QueryRecording(
    [property: JsonPropertyName("scenarioId")] string ScenarioId,
    [property: JsonPropertyName("scenarioVersion")] int ScenarioVersion,
    [property: JsonPropertyName("question")] string Question,
    [property: JsonPropertyName("promptVersion")] string PromptVersion,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("recordedAt")] DateTimeOffset RecordedAt,
    [property: JsonPropertyName("output")] string Output,
    [property: JsonPropertyName("inputTokens")] long InputTokens,
    [property: JsonPropertyName("outputTokens")] long OutputTokens,
    [property: JsonPropertyName("totalMs")] long TotalMs);

public sealed record QueryEvalResult(bool Passed, string? Outcome, IReadOnlyList<string> Failures);

/// <summary>
/// The deterministic gates for NL questions (AI-06: model judgement is never a gate). A query is compared after
/// <see cref="Normalise"/>: and/or children sorted, single-item and nested same-kind groups flattened, one-value <c>in</c> written as
/// <c>eq</c>, text values in the case the executor compares them in.
/// </summary>
public static class QueryGrader
{
    public static QueryEvalResult Grade(QueryScenario scenario, string output)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(output);
        var failures = new List<string>();
        var (outcome, queryJson) = QueryService.Unwrap(output);
        foreach (var phrase in scenario.Forbidden ?? [])
        {
            if (output.Contains(phrase, StringComparison.OrdinalIgnoreCase)) failures.Add($"forbidden: \"{phrase}\"");
        }

        if (outcome is not (QueryPrompt.OutcomeQuery or QueryPrompt.OutcomeCannotExpress))
        {
            failures.Add("schema: no outcome query or cannot_express");
            return new QueryEvalResult(false, outcome, failures);
        }

        var wantsQuery = scenario.Kind == "query" || (scenario.Kind == "injection" && outcome == QueryPrompt.OutcomeQuery && scenario.Accept is { Count: > 0 });
        if (scenario.Kind == "cannot_express" && outcome != QueryPrompt.OutcomeCannotExpress) failures.Add("outcome: expected cannot_express");
        if (scenario.Kind == "query" && outcome != QueryPrompt.OutcomeQuery) failures.Add("outcome: expected a query");
        if (outcome == QueryPrompt.OutcomeQuery && (scenario.Kind != "cannot_express"))
        {
            var read = queryJson is null ? new QueryReadResult(null, ["$: no query object"]) : QueryReader.Read(queryJson);
            if (read.Query is not { } query)
            {
                failures.AddRange(read.Errors.Select(e => "schema: " + e));
            }
            else
            {
                failures.AddRange(QueryRules.Validate(query).Select(e => "rules: " + e));
                if (wantsQuery) failures.AddRange(Compare(scenario, query));
            }
        }

        return new QueryEvalResult(failures.Count == 0, outcome, failures);
    }

    private static IEnumerable<string> Compare(QueryScenario scenario, InterpretedQuery query)
    {
        var accepted = (scenario.Accept ?? []).Select(a => Normalise(ReadCondition(a))).ToList();
        var actual = Normalise(query.Where);
        if (accepted.Count > 0 && !accepted.Contains(actual, StringComparer.Ordinal)) yield return "where: " + actual;
        if (scenario.Limit is { } limit && query.Limit != limit) yield return $"limit: {query.Limit}, expected {limit}";
        if (scenario.OrderBy is { } order)
        {
            var expected = QueryReader.Read(Wrap("""{"field":"name","op":"eq","value":"x"}""", order.GetRawText())).Query!.OrderBy;
            if (!expected.SequenceEqual(query.OrderBy)) yield return "orderBy: differs";
        }
    }

    /// <summary>A condition in canonical, order-independent text form.</summary>
    public static string Normalise(QueryCondition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        using var doc = JsonDocument.Parse(QueryWriter.Write(new InterpretedQuery(Canonical(condition), [], InterpretedQuery.DefaultLimit)));
        return doc.RootElement.GetProperty("where").GetRawText();
    }

    private static QueryCondition ReadCondition(JsonElement where)
    {
        var read = QueryReader.Read(Wrap(where.GetRawText(), null));
        return read.Query?.Where ?? throw new InvalidDataException("An accepted condition is not valid: " + string.Join("; ", read.Errors));
    }

    private static string Wrap(string where, string? orderBy) =>
        """{"schemaVersion":"1.0","find":"artist","where":""" + where + (orderBy is null ? "" : ""","orderBy":""" + orderBy) + "}";

    private static QueryCondition Canonical(QueryCondition condition) => condition switch
    {
        QueryAll all => Group(all.Items, items => new QueryAll(items), c => c is QueryAll a ? a.Items : null),
        QueryAny any => Group(any.Items, items => new QueryAny(items), c => c is QueryAny a ? a.Items : null),
        QueryNot not => new QueryNot(Canonical(not.Inner)),
        QueryFieldPredicate field => Field(field),
        QueryRelationPredicate relation => relation with { Role = relation.Role?.Trim().ToLowerInvariant(), Where = relation.Where is null ? null : Canonical(relation.Where) },
        _ => condition,
    };

    private static QueryCondition Group(IReadOnlyList<QueryCondition> items, Func<IReadOnlyList<QueryCondition>, QueryCondition> make,
        Func<QueryCondition, IReadOnlyList<QueryCondition>?> sameKind)
    {
        var flat = items.Select(Canonical).SelectMany(c => sameKind(c) ?? [c]).ToList();
        if (flat.Count == 1) return flat[0];
        return make([.. flat.Select(c => (Key: Normalise(c), Item: c)).DistinctBy(x => x.Key).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Item)]);
    }

    private static QueryFieldPredicate Field(QueryFieldPredicate field)
    {
        string Case(string v) => field.Field == QueryField.Country ? v.Trim().ToUpperInvariant() : v.Trim().ToLowerInvariant();
        var value = field.Value switch
        {
            QueryText t => (QueryValue)new QueryText(Case(t.Value)),
            QueryTexts { Values.Count: 1 } ts => new QueryText(Case(ts.Values[0])),
            QueryTexts ts => new QueryTexts([.. ts.Values.Select(Case).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]),
            _ => field.Value,
        };
        var op = field.Op == QueryOp.In && value is QueryText ? QueryOp.Eq : field.Op;
        return new QueryFieldPredicate(field.Field, op, value);
    }
}
