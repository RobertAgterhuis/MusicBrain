using System.Text.Json;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Paths;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

public sealed class GroundingBundleTests
{
    [Fact]
    public void The_bundle_lists_the_route_and_one_entry_per_hop_with_allow_listed_fields_only()
    {
        var bundle = GroundingBundleBuilder.ForPath(Path());
        using var doc = JsonDocument.Parse(bundle.Json);
        Assert.Equal(["Alpha", "Beta", "Gamma"], doc.RootElement.GetProperty("route").EnumerateArray().Select(e => e.GetString()));
        var hops = doc.RootElement.GetProperty("hops").EnumerateArray().ToList();
        Assert.Equal(2, hops.Count);
        Assert.Equal(["hopIndex", "relationId", "type", "from", "to", "role", "period", "source", "derived", "confidence"],
            hops[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(Hop0.Id.ToString(), hops[0].GetProperty("relationId").GetString());
        Assert.Equal("1970–1975", hops[0].GetProperty("period").GetString());
        Assert.Equal("bass", hops[0].GetProperty("role").GetString());
        Assert.Equal("MusicBrainz", hops[0].GetProperty("source").GetString());
        Assert.True(hops[1].GetProperty("derived").GetBoolean());
        Assert.Equal("derived by Sonstellation (side-project v1)", hops[1].GetProperty("source").GetString());
        Assert.Equal(0.55, hops[1].GetProperty("confidence").GetDouble());
        Assert.Equal(JsonValueKind.Null, hops[1].GetProperty("role").ValueKind);
    }

    [Fact]
    public void Same_path_same_json_and_hash_and_the_scope_holds_the_hops()
    {
        var a = GroundingBundleBuilder.ForPath(Path());
        var b = GroundingBundleBuilder.ForPath(Path());
        Assert.Equal(a.Json, b.Json);
        Assert.Matches("^[0-9a-f]{64}$", a.InputHash);
        Assert.Equal(a.InputHash, b.InputHash);
        Assert.Equal(2, a.Scope.HopCount);
        Assert.True(a.Scope.RelationIds.SetEquals([Hop0.Id, Hop1.Id]));
        Assert.Empty(a.Scope.SnippetIds);
    }

    public static TheoryData<Period, string> Periods => new()
    {
        { Period.Unknown, "unknown" },
        { new Period(new PartialDate(1970), null, false), "1970–present" },
        { new Period(new PartialDate(1970), null, true), "1970–unknown end" },
        { new Period(null, new PartialDate(1980), true), "until 1980" },
        { new Period(new PartialDate(1970, 3), new PartialDate(1970, 9), true), "1970" },
    };

    [Theory]
    [MemberData(nameof(Periods))]
    public void Periods_are_written_as_years(Period period, string text)
    {
        var path = Path() with { Hops = [Hop0 with { Period = period }, Hop1] };
        using var doc = JsonDocument.Parse(GroundingBundleBuilder.ForPath(path).Json);
        Assert.Equal(text, doc.RootElement.GetProperty("hops")[0].GetProperty("period").GetString());
    }

    [Fact]
    public void A_derived_relation_without_evidence_still_says_derived()
    {
        var path = Path() with { Hops = [Hop0, Hop1 with { Evidence = null }] };
        using var doc = JsonDocument.Parse(GroundingBundleBuilder.ForPath(path).Json);
        Assert.Equal("derived by Sonstellation (rule)", doc.RootElement.GetProperty("hops")[1].GetProperty("source").GetString());
    }

    [Fact]
    public void Only_a_found_path_with_its_nodes_can_be_bundled()
    {
        Assert.Throws<ArgumentNullException>(() => GroundingBundleBuilder.ForPath(null!));
        Assert.Throws<ArgumentException>(() => GroundingBundleBuilder.ForPath(Path() with { Hops = [] }));
        Assert.Throws<ArgumentException>(() => GroundingBundleBuilder.ForPath(Path() with { Nodes = [Artist(A, "Alpha")] }));
    }

    [Fact]
    public void The_prompt_is_embedded_and_the_output_schema_parses()
    {
        Assert.Contains("evidenceRelationIds", NarrationPrompt.PathSystemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", NarrationPrompt.PathSystemPrompt, StringComparison.Ordinal);
        using var schema = JsonDocument.Parse(NarrationPrompt.OutputSchema);
        Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
        Assert.Contains("<route>\n{}\n</route>", NarrationPrompt.PathUserPrompt("{}"), StringComparison.Ordinal);
    }
}
