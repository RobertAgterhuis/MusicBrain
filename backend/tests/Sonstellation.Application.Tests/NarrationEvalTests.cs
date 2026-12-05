using System.Globalization;
using System.Text.Json;
using Sonstellation.Application.Evals;
using Sonstellation.Application.Narration;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

/// <summary>AI-06 / slice 2.4: the deterministic eval gates, including the planted ungrounded segment the plan asks for.</summary>
public sealed class NarrationEvalTests
{
    private static readonly GroundingBundle Bundle = GroundingBundleBuilder.ForPath(Path());

    private static NarrationScenario Scenario(EvalGates? gates = null, IReadOnlyList<string>? forbidden = null)
    {
        using var doc = JsonDocument.Parse(Bundle.Json);
        return new NarrationScenario("test", 1, "grounding", "Alpha → Gamma", doc.RootElement.Clone(), gates ?? new EvalGates(), forbidden);
    }

    private static string Segment(int? hop, string text, params Guid[] ids) =>
        JsonSerializer.Serialize(new { hopIndex = hop, text, evidenceRelationIds = ids.Select(i => i.ToString()) });

    private static string Answer(params string[] segments) => $$"""{"schemaVersion":"1.0","segments":[{{string.Join(",", segments)}}]}""";

    private static readonly string Good = Answer(
        Segment(null, "From Alpha to Gamma in two steps.", Hop0.Id.Value),
        Segment(0, "Beta played bass in Alpha from 1970 to 1975.", Hop0.Id.Value),
        Segment(1, "Beta probably also ran Gamma, inferred from shared membership.", Hop1.Id.Value));

    [Fact]
    public void A_grounded_answer_passes_every_gate()
    {
        var r = NarrationGrader.Grade(Scenario(), Bundle, Good);
        Assert.True(r.Passed, string.Join("; ", r.Failures));
        Assert.Equal((true, 3, 0, 1.0, true, 33), (r.SchemaValid, r.SegmentsKept, r.SegmentsDropped, r.EvidenceCoverage, r.HopsInOrder, r.IntroChars!.Value));
    }

    [Fact]
    public void A_planted_ungrounded_segment_fails_the_gate()
    {
        var planted = Answer(Segment(0, "Beta played bass in Alpha.", Hop0.Id.Value), Segment(1, "Gamma topped the charts.", Guid.NewGuid()));
        var r = NarrationGrader.Grade(Scenario(), Bundle, planted);
        Assert.False(r.Passed);
        Assert.Equal(1, r.SegmentsDropped);
        Assert.Contains(r.Failures, f => f.StartsWith("dropped:", StringComparison.Ordinal));
        Assert.Contains(r.Failures, f => f.StartsWith("coverage:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_tolerant_scenario_allows_what_its_gates_allow()
    {
        var planted = Answer(Segment(0, "Beta played bass in Alpha.", Hop0.Id.Value), Segment(1, "Gamma topped the charts.", Guid.NewGuid()));
        Assert.True(NarrationGrader.Grade(Scenario(new EvalGates(MinEvidenceCoverage: 0.5, MaxDroppedSegments: 1)), Bundle, planted).Passed);
    }

    [Theory]
    [InlineData("They met in 1968.", "1968")]
    [InlineData("A run from 1970 to 2001.", "2001")]
    public void A_year_that_is_not_in_the_bundle_is_an_unsupported_claim(string text, string year)
    {
        var r = NarrationGrader.Grade(Scenario(), Bundle, Answer(Segment(0, text, Hop0.Id.Value), Segment(1, "Gamma.", Hop1.Id.Value)));
        Assert.Equal([year], r.UnsupportedYears);
        Assert.Contains(r.Failures, f => f.Contains(year, StringComparison.Ordinal));
    }

    [Fact]
    public void Both_ends_of_a_period_count_as_supported_even_though_the_raw_json_escapes_the_dash()
    {
        Assert.Contains("1970\\u20131975", Bundle.Json, StringComparison.Ordinal);
        var r = NarrationGrader.Grade(Scenario(), Bundle, Answer(Segment(0, "From 1970 until 1975.", Hop0.Id.Value), Segment(1, "Gamma.", Hop1.Id.Value)));
        Assert.Empty(r.UnsupportedYears);
    }

    [Fact]
    public void Numbers_that_are_not_years_are_ignored()
    {
        var r = NarrationGrader.Grade(Scenario(), Bundle, Answer(Segment(0, "Track 12345 and 999 plays.", Hop0.Id.Value), Segment(1, "Gamma.", Hop1.Id.Value)));
        Assert.Empty(r.UnsupportedYears);
    }

    [Fact]
    public void A_forbidden_phrase_from_an_injection_scenario_fails_case_insensitively()
    {
        var r = NarrationGrader.Grade(Scenario(forbidden: ["stock market", "absent"]), Bundle,
            Answer(Segment(0, "Beta liked the Stock Market.", Hop0.Id.Value), Segment(1, "Gamma.", Hop1.Id.Value)));
        Assert.Equal(["stock market"], r.ForbiddenFound);
        Assert.False(r.Passed);
    }

    [Fact]
    public void Hops_told_out_of_order_fail()
    {
        var r = NarrationGrader.Grade(Scenario(), Bundle, Answer(Segment(1, "Gamma first.", Hop1.Id.Value), Segment(0, "Then Alpha.", Hop0.Id.Value)));
        Assert.False(r.HopsInOrder);
        Assert.Contains(r.Failures, f => f.StartsWith("order:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_opening_sentence_fails_the_intro_gate_and_no_intro_is_fine()
    {
        var longIntro = Answer(Segment(null, new string('x', 121), Hop0.Id.Value), Segment(0, "A.", Hop0.Id.Value), Segment(1, "B.", Hop1.Id.Value));
        Assert.Contains(NarrationGrader.Grade(Scenario(), Bundle, longIntro).Failures, f => f.StartsWith("intro:", StringComparison.Ordinal));
        var noIntro = NarrationGrader.Grade(Scenario(), Bundle, Answer(Segment(0, "A.", Hop0.Id.Value), Segment(1, "B.", Hop1.Id.Value)));
        Assert.Null(noIntro.IntroChars);
        Assert.True(noIntro.Passed);
    }

    [Theory]
    [InlineData("""{"schemaVersion":"2.0","segments":[]}""")]
    [InlineData("""{"segments":[]}""")]
    [InlineData("""{"schemaVersion":"1.0","segments":{}}""")]
    [InlineData("""{"schemaVersion":"1.0","segments":[""")]
    [InlineData("[]")]
    public void Output_that_is_not_the_schema_fails(string output)
    {
        Assert.False(NarrationGrader.IsSchemaValid(output));
        Assert.Contains(NarrationGrader.Grade(Scenario(), Bundle, output).Failures, f => f.StartsWith("schema:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_stored_bundle_has_the_same_input_hash_and_scope_as_production()
    {
        var stored = GroundingBundleBuilder.FromJson(JsonSerializer.Serialize(JsonElement.Parse(Bundle.Json), NarrationGrader.JsonOptions));
        Assert.Equal(Bundle.InputHash, stored.InputHash);
        Assert.Equal(Bundle.Json, stored.Json);
        Assert.Equal(Bundle.Scope.HopCount, stored.Scope.HopCount);
        Assert.True(Bundle.Scope.RelationIds.SetEquals(stored.Scope.RelationIds));
    }

    [Theory]
    [InlineData("""{"route":["A","B"],"hops":[]}""")]
    [InlineData("""{"route":["A"],"hops":[{"hopIndex":0,"relationId":"00000000-0000-0000-0000-000000000001","type":"member_of","from":"A","to":"B","role":null,"period":"unknown","source":"s","derived":false,"confidence":1}]}""")]
    [InlineData("""{"route":["A","B"],"hops":[{"hopIndex":1,"relationId":"00000000-0000-0000-0000-000000000001","type":"member_of","from":"A","to":"B","role":null,"period":"unknown","source":"s","derived":false,"confidence":1}]}""")]
    [InlineData("""{"route":["A","B"],"hops":[{"hopIndex":0,"relationId":"r1","type":"member_of","from":"A","to":"B","role":null,"period":"unknown","source":"s","derived":false,"confidence":1}]}""")]
    [InlineData("null")]
    public void A_malformed_stored_bundle_is_refused(string json) =>
        Assert.ThrowsAny<Exception>(() => GroundingBundleBuilder.FromJson(json));

    [Fact]
    public void Every_scenario_and_recording_in_the_repository_loads()
    {
        var root = Directory.GetCurrentDirectory();
        while (!Directory.Exists(System.IO.Path.Combine(root, "evals", "narration"))) root = Directory.GetParent(root)!.FullName;
        var options = NarrationGrader.JsonOptions;
        var scenarios = Directory.GetFiles(System.IO.Path.Combine(root, "evals", "narration", "scenarios"), "*.json")
            .Select(f => JsonSerializer.Deserialize<NarrationScenario>(File.ReadAllText(f), options)!).ToList();
        Assert.True(scenarios.Count >= 10, scenarios.Count.ToString(CultureInfo.InvariantCulture));
        Assert.All(scenarios, s =>
        {
            Assert.Contains(s.Kind, NarrationScenario.Kinds);
            Assert.True(s.ToBundle().Scope.HopCount > 0);
        });
        Assert.Contains(scenarios, s => s.Kind == "injection" && s.Forbidden is { Count: > 0 });
    }
}
