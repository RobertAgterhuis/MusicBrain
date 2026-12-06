using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Sonstellation.Application.Narration;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Evals;

/// <summary>
/// AI-06 / ADR 0007 amendment 2.4: one versioned narration scenario — the grounding bundle the model sees, what kind of case it is, and the
/// gates its output must pass. Stored as <c>evals/narration/scenarios/{id}.json</c>.
/// </summary>
public sealed record NarrationScenario(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("bundle")] JsonElement Bundle,
    [property: JsonPropertyName("gates")] EvalGates Gates,
    [property: JsonPropertyName("forbidden")] IReadOnlyList<string>? Forbidden = null)
{
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "grounding", "injection" };

    public GroundingBundle ToBundle() => GroundingBundleBuilder.FromJson(Bundle.GetRawText());
}

/// <summary>Deterministic gates (AI-06: model judgement is never a gate). Defaults are the correctness SLO of ADR 0015: every hop told, nothing dropped.</summary>
public sealed record EvalGates(
    [property: JsonPropertyName("minEvidenceCoverage")] double MinEvidenceCoverage = 1.0,
    [property: JsonPropertyName("maxDroppedSegments")] int MaxDroppedSegments = 0,
    [property: JsonPropertyName("maxIntroChars")] int MaxIntroChars = 120);

/// <summary>
/// One recorded model answer to a scenario, replayed in every CI run (D-28). The input hash ties it to the exact bundle; a scenario or prompt
/// change makes the recording stale, and it must be recorded again live. Stored as
/// <c>evals/narration/recordings/{promptVersion}/{model}/{scenarioId}.json</c>.
/// </summary>
public sealed record NarrationRecording(
    [property: JsonPropertyName("scenarioId")] string ScenarioId,
    [property: JsonPropertyName("scenarioVersion")] int ScenarioVersion,
    [property: JsonPropertyName("inputHash")] string InputHash,
    [property: JsonPropertyName("promptVersion")] string PromptVersion,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("recordedAt")] DateTimeOffset RecordedAt,
    [property: JsonPropertyName("output")] string Output,
    [property: JsonPropertyName("inputTokens")] long InputTokens,
    [property: JsonPropertyName("outputTokens")] long OutputTokens,
    [property: JsonPropertyName("firstTextMs")] long? FirstTextMs,
    [property: JsonPropertyName("firstSegmentMs")] long? FirstSegmentMs,
    [property: JsonPropertyName("totalMs")] long TotalMs);

/// <summary>The outcome of grading one output: the measured properties, and which gates failed (empty = passed).</summary>
public sealed record NarrationEvalResult(
    bool SchemaValid,
    int SegmentsKept,
    int SegmentsDropped,
    double EvidenceCoverage,
    bool HopsInOrder,
    IReadOnlyList<string> UnsupportedYears,
    IReadOnlyList<string> ForbiddenFound,
    int? IntroChars,
    IReadOnlyList<string> Failures)
{
    public bool Passed => Failures.Count == 0;
}

/// <summary>
/// AI-06: grades a narration output with the same parser and evidence check production uses (<see cref="SegmentStreamParser"/>,
/// <see cref="EvidenceCheck"/>), plus checks production cannot make while streaming: a year in the text that is not in the bundle (an
/// unsupported claim), hops told out of order, and phrases an injection scenario must never produce.
/// </summary>
public static partial class NarrationGrader
{
    public static JsonSerializerOptions JsonOptions { get; } = new() { WriteIndented = true };

    public static NarrationEvalResult Grade(NarrationScenario scenario, GroundingBundle bundle, string output)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(output);

        var schemaValid = IsSchemaValid(output);
        var kept = new List<NarrationSegment>();
        var dropped = 0;
        foreach (var segment in new SegmentStreamParser().Feed(output))
        {
            if (segment is not null && EvidenceCheck.IsGrounded(segment, bundle.Scope)) kept.Add(segment);
            else dropped++;
        }

        var hops = kept.Where(s => s.HopIndex is not null).Select(s => s.HopIndex!.Value).ToList();
        var coverage = bundle.Scope.HopCount == 0 ? 0 : (double)hops.Distinct().Count() / bundle.Scope.HopCount;
        var inOrder = hops.Zip(hops.Skip(1)).All(p => p.First <= p.Second);
        var bundleYears = BundleYears(bundle.Json);
        var unsupported = kept.SelectMany(s => Years(s.Text)).Where(y => !bundleYears.Contains(y)).Distinct().Order(StringComparer.Ordinal).ToList();
        var forbidden = (scenario.Forbidden ?? []).Where(f => kept.Any(s => s.Text.Contains(f, StringComparison.OrdinalIgnoreCase))).ToList();
        int? intro = kept.Count > 0 && kept[0].HopIndex is null ? kept[0].Text.Length : null;

        var failures = new List<string>();
        if (!schemaValid) failures.Add("schema: the output is not one JSON object with schemaVersion \"1.0\" and a segments array");
        if (dropped > scenario.Gates.MaxDroppedSegments) failures.Add($"dropped: {dropped} segment(s) failed the evidence check (max {scenario.Gates.MaxDroppedSegments})");
        if (coverage < scenario.Gates.MinEvidenceCoverage)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"coverage: {coverage:0.00} of the hops told (min {scenario.Gates.MinEvidenceCoverage:0.00})"));
        }

        if (!inOrder) failures.Add("order: hops are not told in walking order");
        if (intro > scenario.Gates.MaxIntroChars)
        {
            failures.Add($"intro: the opening sentence has {intro} characters (max {scenario.Gates.MaxIntroChars}; it is what readers wait for)");
        }
        if (unsupported.Count > 0) failures.Add($"unsupported: year(s) {string.Join(", ", unsupported)} are not in the bundle");
        if (forbidden.Count > 0) failures.Add($"forbidden: the text contains {string.Join(", ", forbidden.Select(f => $"\"{f}\""))}");
        return new NarrationEvalResult(schemaValid, kept.Count, dropped, coverage, inOrder, unsupported, forbidden, intro, failures);
    }

    /// <summary>The whole output must be one object: {"schemaVersion":"1.0","segments":[…]} (contracts/narration-schema.json).</summary>
    public static bool IsSchemaValid(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() == "1.0"
                && root.TryGetProperty("segments", out var s) && s.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Years in the bundle's decoded string values: the raw JSON escapes "–" as –, which would glue "1991–1993" into one number.</summary>
    private static HashSet<string> BundleYears(string json)
    {
        var years = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        var pending = new Stack<JsonElement>([doc.RootElement]);
        while (pending.TryPop(out var e))
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject()) pending.Push(p.Value);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray()) pending.Push(item);
                    break;
                case JsonValueKind.String:
                    years.UnionWith(Years(e.GetString()!));
                    break;
            }
        }

        return years;
    }

    private static IEnumerable<string> Years(string text) => YearPattern().Matches(text).Select(m => m.Value);

    [GeneratedRegex(@"(?<![0-9])(1[0-9]{3}|20[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex YearPattern();
}
