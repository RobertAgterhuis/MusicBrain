using System.Text.Json;
using System.Text.RegularExpressions;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// ADR 0010 / Schemathesis ST202: the committed contract's parameter constraints must describe exactly what the handlers accept, and must
/// not drift from the domain enums (a new relation type or lens has to be added to the pattern too).
/// </summary>
public sealed class ContractConstraintTests
{
    private static readonly JsonElement Neighborhood = Parameters("/api/v1/artists/{mbid}/neighborhood");

    private static JsonElement Parameters(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FixturePath.OpenApi));
        return doc.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("parameters").Clone();
    }

    private static Regex Pattern(JsonElement parameters, string name) =>
        new(parameters.EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("schema").GetProperty("pattern").GetString()!,
            RegexOptions.None, TimeSpan.FromSeconds(1));

    [Fact]
    public void Types_pattern_accepts_every_relation_type_and_lists_of_them_but_nothing_else()
    {
        var types = Pattern(Neighborhood, "types");
        var all = Enum.GetValues<RelationType>().Select(t => t.WireName()).ToList();

        Assert.All(all, w => Assert.Matches(types, w));
        Assert.Matches(types, string.Join(",", all));
        Assert.Matches(types, "member_of, side_project");
        Assert.Matches(types, "");
        Assert.DoesNotMatch(types, "member_of,bogus");
        Assert.DoesNotMatch(types, "MEMBER_OF");
    }

    [Fact]
    public void Lens_pattern_accepts_exactly_the_lens_names()
    {
        var lens = Pattern(Neighborhood, "lens");

        Assert.All(Enum.GetNames<Lens>(), n => Assert.Matches(lens, n.ToLowerInvariant()));
        Assert.DoesNotMatch(lens, "1");
        Assert.DoesNotMatch(lens, "People");
        Assert.DoesNotMatch(lens, "");
    }
}
