using System.Text.Json;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Query;

namespace Sonstellation.Domain.Tests;

/// <summary>FR-080 / AI-04: rules query-schema-v1 (reader) and query-validate-v1 (semantic checks), the canonical writer, and parity with the published contract.</summary>
public sealed class QueryTests
{
    private const string Example = """
        {"schemaVersion":"1.0","find":"artist","where":{"all":[
          {"field":"kind","op":"eq","value":"group"},
          {"field":"country","op":"eq","value":"GB"},
          {"field":"genre","op":"eq","value":"post-punk"},
          {"relation":{"type":"member_of","direction":"incoming","role":"drums"},"target":{"kind":"person","where":
            {"relation":{"type":"member_of","direction":"outgoing","timing":"after"},"target":{"kind":"group","where":
              {"field":"genreFamily","op":"eq","value":"Jazz"}}}}}]},
         "orderBy":[{"field":"prominence","direction":"desc"}],"limit":25}
        """;

    private static InterpretedQuery Q(string where, string extra = "") =>
        QueryReader.Read($$"""{"schemaVersion":"1.0","find":"artist","where":{{where}}{{extra}}}""").Query
        ?? throw new InvalidOperationException("not readable");

    private static IReadOnlyList<string> Errors(string json) => QueryReader.Read(json).Errors;

    private static IReadOnlyList<string> WhereErrors(string where) => Errors($$"""{"schemaVersion":"1.0","find":"artist","where":{{where}}}""");

    [Fact]
    public void The_contract_example_reads_validates_and_writes_back_the_same()
    {
        var read = QueryReader.Read(Example);
        Assert.True(read.IsValid, string.Join("; ", read.Errors));
        Assert.Empty(QueryRules.Validate(read.Query!));
        var written = QueryWriter.Write(read.Query!);
        Assert.Equal(written, QueryWriter.Write(QueryReader.Read(written).Query!));
        var all = Assert.IsType<QueryAll>(read.Query!.Where);
        var drummer = Assert.IsType<QueryRelationPredicate>(all.Items[3]);
        Assert.Equal((RelationType.MemberOf, QueryDirection.Incoming, "drums", QueryTargetKind.Person), (drummer.Type, drummer.Direction, drummer.Role, drummer.TargetKind));
        var later = Assert.IsType<QueryRelationPredicate>(drummer.Where);
        Assert.Equal(QueryTiming.After, later.Timing);
        Assert.Equal([new QueryOrder(QueryOrderField.Prominence, true)], read.Query.OrderBy);
    }

    [Fact]
    public void The_published_schema_and_the_domain_name_the_same_values()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(ContractPath()));
        var defs = schema.RootElement.GetProperty("$defs");
        string[] Enum(JsonElement e) => [.. e.GetProperty("enum").EnumerateArray().Select(v => v.GetString()!)];
        var field = defs.GetProperty("fieldPredicate").GetProperty("properties");
        Assert.Equal(Enum(field.GetProperty("field")), QueryNames.Fields.Select(QueryNames.Of));
        Assert.Equal(Enum(field.GetProperty("op")), QueryNames.Ops.Select(QueryNames.Of));
        var relation = defs.GetProperty("relationPredicate").GetProperty("properties");
        var rel = relation.GetProperty("relation").GetProperty("properties");
        Assert.Equal(Enum(rel.GetProperty("type")), Enum<RelationType>().Select(t => t.WireName()));
        Assert.Equal(Enum(rel.GetProperty("direction")), QueryNames.Directions.Select(QueryNames.Of));
        Assert.Equal(Enum(rel.GetProperty("timing")), QueryNames.Timings.Select(QueryNames.Of));
        Assert.Equal(Enum(relation.GetProperty("target").GetProperty("properties").GetProperty("kind")), QueryNames.TargetKinds.Select(QueryNames.Of));
        Assert.Equal(Enum(schema.RootElement.GetProperty("properties").GetProperty("orderBy").GetProperty("items").GetProperty("properties").GetProperty("field")),
            QueryNames.OrderFields.Select(QueryNames.Of));
        foreach (var example in schema.RootElement.GetProperty("examples").EnumerateArray())
        {
            var read = QueryReader.Read(example);
            Assert.True(read.IsValid);
            Assert.Empty(QueryRules.Validate(read.Query!));
        }
    }

    [Theory]
    [InlineData("not json", "$: not valid JSON")]
    [InlineData("[]", "$: must be an object")]
    [InlineData("""{"find":"artist","where":{"all":[{"field":"name","op":"eq","value":"x"}]}}""", "$.schemaVersion: required")]
    [InlineData("""{"schemaVersion":"2.0","find":"artist","where":{"field":"name","op":"eq","value":"x"}}""", "schemaVersion: must be \"1.0\"")]
    [InlineData("""{"schemaVersion":1,"find":"artist","where":{"field":"name","op":"eq","value":"x"}}""", "schemaVersion: must be \"1.0\"")]
    [InlineData("""{"schemaVersion":"1.0","find":"release","where":{"field":"name","op":"eq","value":"x"}}""", "find: must be \"artist\"")]
    [InlineData("""{"schemaVersion":"1.0","find":7,"where":{"field":"name","op":"eq","value":"x"}}""", "find: must be \"artist\"")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"sql":"DROP"}""", "$: unknown property \"sql\"")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"limit":0}""", "limit: an integer from 1 to 100")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"limit":101}""", "limit: an integer from 1 to 100")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"limit":"5"}""", "limit: an integer from 1 to 100")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":{}}""", "orderBy: a list of 0 to 2 items")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":[{"field":"x","direction":"asc"}]}""", "orderBy[0].field: one of prominence, name, beginYear")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":[{"field":"name","direction":"up"}]}""", "orderBy[0].direction: one of asc, desc")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":[{"field":"name"}]}""", "orderBy[0].direction: required")]
    [InlineData("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":[7]}""", "orderBy[0]: must be an object")]
    public void The_reader_refuses_what_the_schema_refuses(string json, string error) => Assert.Contains(error, Errors(json));

    [Theory]
    [InlineData("""[]""", "where: must be an object")]
    [InlineData("""{}""", "where: must be one of all, any, not, a field predicate or a relation predicate")]
    [InlineData("""{"all":[]}""", "where.all: a list of 1 to 8 items")]
    [InlineData("""{"any":[1,2,3,4,5,6,7,8,9]}""", "where.any: a list of 1 to 8 items")]
    [InlineData("""{"all":[{"field":"name","op":"eq","value":"x"}],"any":[]}""", "where: unknown property \"any\"")]
    [InlineData("""{"not":{"field":"name","op":"eq","value":"x"},"x":1}""", "where: unknown property \"x\"")]
    [InlineData("""{"not":5}""", "where.not: must be an object")]
    [InlineData("""{"field":"mood","op":"eq","value":"x"}""", "where.field: one of kind, name, country, genreFamily, genre, beginYear, endYear, label")]
    [InlineData("""{"field":"name","op":"like","value":"x"}""", "where.op: one of eq, neq, in, contains, gte, lte, between")]
    [InlineData("""{"field":"name","op":"eq"}""", "where.value: required")]
    [InlineData("""{"field":"name","op":"eq","value":""}""", "where.value: a text of 1 to 100 characters")]
    [InlineData("""{"field":"name","op":"eq","value":"   "}""", "where.value: a text of 1 to 100 characters")]
    [InlineData("""{"field":"beginYear","op":"eq","value":999}""", "where.value: a year from 1000 to 2100")]
    [InlineData("""{"field":"beginYear","op":"eq","value":2101}""", "where.value: a year from 1000 to 2100")]
    [InlineData("""{"field":"beginYear","op":"eq","value":1990.5}""", "where.value: a year from 1000 to 2100")]
    [InlineData("""{"field":"beginYear","op":"between","value":[1990]}""", "where.value: a year range is exactly [from, to]")]
    [InlineData("""{"field":"beginYear","op":"between","value":[1990, 3000]}""", "where.value[1]: a year from 1000 to 2100")]
    [InlineData("""{"field":"beginYear","op":"between","value":[1, 2000]}""", "where.value[0]: a year from 1000 to 2100")]
    [InlineData("""{"field":"genre","op":"in","value":[]}""", "where.value: a list of 1 to 20 items")]
    [InlineData("""{"field":"genre","op":"in","value":["a", 5]}""", "where.value[1]: a text of 1 to 100 characters")]
    [InlineData("""{"field":"genre","op":"eq","value":true}""", "where.value: a string, a year, a list of strings or [from, to] years")]
    [InlineData("""{"relation":{"type":"sounds_like","direction":"outgoing"},"target":{}}""", "where.relation.type: one of member_of, side_project, solo_project, collaboration, featured_on, credit, similar_to, influenced_by")]
    [InlineData("""{"relation":{"type":"credit","direction":"up"},"target":{}}""", "where.relation.direction: one of outgoing, incoming")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing","role":""},"target":{}}""", "where.relation.role: a text of 1 to 50 characters")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing","timing":"soon"},"target":{}}""", "where.relation.timing: one of after, before, overlapping")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing"},"target":{"kind":"band"}}""", "where.target.kind: one of person, group, any")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing"},"target":{"where":{}}}""", "where.target.where: must be one of all, any, not, a field predicate or a relation predicate")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing"},"target":{"limit":1}}""", "where.target: unknown property \"limit\"")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing","x":1},"target":{}}""", "where.relation: unknown property \"x\"")]
    [InlineData("""{"relation":"credit","target":{}}""", "where.relation: must be an object")]
    [InlineData("""{"relation":{"type":"credit","direction":"outgoing"}}""", "where.target: required")]
    public void The_reader_refuses_bad_conditions_with_their_path(string where, string error) => Assert.Contains(error, WhereErrors(where));

    [Fact]
    public void An_unknown_property_name_is_clipped_and_deep_json_is_refused()
    {
        var name = new string('x', 60);
        Assert.Contains($"$: unknown property \"{new string('x', 40)}…\"", Errors($$"""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"{{name}}":1}"""));
        var deep = string.Concat(Enumerable.Repeat("{\"not\":", 40)) + "{\"field\":\"name\",\"op\":\"eq\",\"value\":\"x\"}" + new string('}', 40);
        Assert.Equal(["$: not valid JSON"], WhereErrors(deep));
        Assert.Throws<ArgumentNullException>(() => QueryReader.Read((string)null!));
    }

    [Fact]
    public void Every_error_is_reported_and_no_query_comes_with_errors()
    {
        var read = QueryReader.Read("""{"schemaVersion":"1.0","find":"artist","where":{"all":[{"field":"x","op":"eq","value":"a"},{"field":"name","op":"y","value":"b"}]}}""");
        Assert.Null(read.Query);
        Assert.False(read.IsValid);
        Assert.Equal(2, read.Errors.Count);
    }

    [Fact]
    public void Defaults_and_values_are_read_as_written()
    {
        var q = Q("""{"any":[{"field":"name","op":"contains","value":"  sun  "},{"field":"genre","op":"in","value":["a","b"]},{"field":"endYear","op":"between","value":[1980,1990]},{"not":{"field":"beginYear","op":"gte","value":1975}}]}""");
        Assert.Equal(InterpretedQuery.DefaultLimit, q.Limit);
        Assert.Empty(q.OrderBy);
        var any = Assert.IsType<QueryAny>(q.Where);
        Assert.Equal(new QueryText("sun"), Assert.IsType<QueryFieldPredicate>(any.Items[0]).Value);
        Assert.Equal(["a", "b"], Assert.IsType<QueryTexts>(Assert.IsType<QueryFieldPredicate>(any.Items[1]).Value).Values);
        Assert.Equal(new QueryYearRange(1980, 1990), Assert.IsType<QueryFieldPredicate>(any.Items[2]).Value);
        Assert.Equal(new QueryYear(1975), Assert.IsType<QueryFieldPredicate>(Assert.IsType<QueryNot>(any.Items[3]).Inner).Value);
        var target = Assert.IsType<QueryRelationPredicate>(Q("""{"relation":{"type":"credit","direction":"outgoing"},"target":{}}""").Where);
        Assert.Equal((QueryTargetKind.Any, null, null, null), (target.TargetKind, target.Role, target.Timing, target.Where));
        Assert.Equal(7, Q("""{"field":"name","op":"eq","value":"x"}""", ""","limit":7,"orderBy":[{"field":"name","direction":"asc"},{"field":"beginYear","direction":"desc"}]""").Limit);
    }

    [Theory]
    [InlineData("""{"field":"kind","op":"eq","value":"Group"}""")]
    [InlineData("""{"field":"kind","op":"in","value":["person","choir"]}""")]
    [InlineData("""{"field":"kind","op":"neq","value":"other"}""")]
    [InlineData("""{"field":"country","op":"eq","value":"nl"}""")]
    [InlineData("""{"field":"genreFamily","op":"in","value":["jazz","SoulRnB"]}""")]
    [InlineData("""{"field":"genre","op":"eq","value":"krautrock"}""")]
    [InlineData("""{"field":"name","op":"eq","value":"Can"}""")]
    [InlineData("""{"field":"name","op":"contains","value":"zz"}""")]
    [InlineData("""{"field":"beginYear","op":"between","value":[1970,1970]}""")]
    [InlineData("""{"field":"endYear","op":"lte","value":1999}""")]
    [InlineData("""{"field":"endYear","op":"neq","value":1999}""")]
    [InlineData("""{"field":"beginYear","op":"gte","value":1999}""")]
    [InlineData("""{"relation":{"type":"credit","direction":"incoming","role":"producer"},"target":{"kind":"person"}}""")]
    [InlineData("""{"relation":{"type":"member_of","direction":"incoming","role":"drums"},"target":{"where":{"relation":{"type":"member_of","direction":"outgoing","timing":"overlapping"},"target":{"where":{"relation":{"type":"collaboration","direction":"outgoing","timing":"before"},"target":{}}}}}}""")]
    public void Valid_predicates_pass(string where) => Assert.Empty(QueryRules.Validate(Q(where)));

    [Theory]
    [InlineData("""{"field":"label","op":"eq","value":"Factory"}""", "where: label has no data yet")]
    [InlineData("""{"field":"name","op":"in","value":["a","b"]}""", "where: name takes eq or contains with one text")]
    [InlineData("""{"field":"name","op":"neq","value":"a"}""", "where: name takes eq or contains with one text")]
    [InlineData("""{"field":"name","op":"eq","value":1990}""", "where: name takes eq or contains with one text")]
    [InlineData("""{"field":"name","op":"contains","value":"a"}""", "where.value: at least 2 characters for contains")]
    [InlineData("""{"field":"beginYear","op":"eq","value":"1990"}""", "where: beginYear takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to")]
    [InlineData("""{"field":"beginYear","op":"between","value":1990}""", "where: beginYear takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to")]
    [InlineData("""{"field":"endYear","op":"between","value":[1991,1990]}""", "where: endYear takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to")]
    [InlineData("""{"field":"endYear","op":"contains","value":1990}""", "where: endYear takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to")]
    [InlineData("""{"field":"endYear","op":"gte","value":[1990,1991]}""", "where: endYear takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to")]
    [InlineData("""{"field":"kind","op":"eq","value":"band"}""", "where.value: \"band\" is not a known kind")]
    [InlineData("""{"field":"kind","op":"in","value":["person","duo"]}""", "where.value: \"duo\" is not a known kind")]
    [InlineData("""{"field":"country","op":"eq","value":"GBR"}""", "where.value: \"GBR\" is not a known country")]
    [InlineData("""{"field":"country","op":"eq","value":"G1"}""", "where.value: \"G1\" is not a known country")]
    [InlineData("""{"field":"genreFamily","op":"eq","value":"Shoegaze"}""", "where.value: \"Shoegaze\" is not a known genreFamily")]
    [InlineData("""{"field":"genre","op":"in","value":"rock"}""", "where: genre takes eq or neq with one text, or in with a list")]
    [InlineData("""{"field":"genre","op":"eq","value":["rock"]}""", "where: genre takes eq or neq with one text, or in with a list")]
    [InlineData("""{"field":"genre","op":"contains","value":"rock"}""", "where: genre takes eq or neq with one text, or in with a list")]
    [InlineData("""{"relation":{"type":"member_of","direction":"outgoing","timing":"after"},"target":{}}""", "where.relation.timing: only inside another relation")]
    [InlineData("""{"relation":{"type":"collaboration","direction":"outgoing","role":"drums"},"target":{}}""", "where.relation.role: only for member_of and credit")]
    [InlineData("""{"all":[{"field":"name","op":"eq","value":"a"},{"relation":{"type":"credit","direction":"outgoing"},"target":{"where":{"all":[{"relation":{"type":"credit","direction":"outgoing","timing":"after"},"target":{}}]}}}]}""", "")]
    public void Invalid_predicates_are_refused_with_the_reason(string where, string error)
    {
        var errors = QueryRules.Validate(Q(where));
        if (error.Length == 0) Assert.Empty(errors);
        else Assert.Equal([error], errors);
    }

    [Fact]
    public void Relations_nest_at_most_three_deep_and_their_where_is_not_checked_beyond()
    {
        static string Nest(int depth, string inner) => depth == 0 ? inner
            : """{"relation":{"type":"member_of","direction":"outgoing"},"target":{"where":""" + Nest(depth - 1, inner) + "}}";
        var leaf = """{"field":"label","op":"eq","value":"x"}""";
        Assert.Equal(["where.target.where.target.where.target.where: label has no data yet"], QueryRules.Validate(Q(Nest(3, leaf))));
        var errors = QueryRules.Validate(Q(Nest(4, leaf)));
        Assert.Equal(["where.target.where.target.where.target.where: relations nested more than 3 deep"], errors);
    }

    [Fact]
    public void At_most_sixteen_conditions_and_six_levels()
    {
        var eight = string.Join(",", Enumerable.Repeat("""{"field":"name","op":"eq","value":"a"}""", 8));
        Assert.Empty(QueryRules.Validate(Q($$"""{"all":[{"all":[{{eight}}]},{"all":[{{eight}}]}]}""")));
        Assert.Equal(["where: at most 16 conditions (found 17)"],
            QueryRules.Validate(Q($$"""{"all":[{"all":[{{eight}}]},{"all":[{{eight}}]},{"field":"name","op":"eq","value":"a"}]}""")));

        static string Not(int n) => n == 0 ? """{"field":"name","op":"eq","value":"a"}""" : $$"""{"not":{{Not(n - 1)}}}""";
        Assert.Empty(QueryRules.Validate(Q(Not(5))));
        Assert.Equal(["where.not.not.not.not.not.not: nested more than 6 levels"], QueryRules.Validate(Q(Not(6))));
    }

    [Fact]
    public void Bounds_are_inclusive_and_error_paths_count_items()
    {
        Assert.Equal(1, Q("""{"field":"name","op":"eq","value":"x"}""", ""","limit":1""").Limit);
        Assert.Equal(100, Q("""{"field":"name","op":"eq","value":"x"}""", ""","limit":100""").Limit);
        Assert.Equal(new QueryText(new string('a', 100)), Assert.IsType<QueryFieldPredicate>(Q($$"""{"field":"genre","op":"eq","value":"{{new string('a', 100)}}"}""").Where).Value);
        Assert.Contains("where.value: a text of 1 to 100 characters", WhereErrors($$"""{"field":"genre","op":"eq","value":"{{new string('a', 101)}}"}"""));
        Assert.Equal(new QueryYearRange(1000, 2100), Assert.IsType<QueryFieldPredicate>(Q("""{"field":"beginYear","op":"between","value":[1000,2100]}""").Where).Value);
        Assert.Contains("orderBy[1].field: one of prominence, name, beginYear",
            Errors("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"orderBy":[{"field":"name","direction":"asc"},{"field":"x","direction":"asc"}]}"""));
        Assert.Equal(["where.all[1].field: one of kind, name, country, genreFamily, genre, beginYear, endYear, label"],
            WhereErrors("""{"all":[{"field":"name","op":"eq","value":"x"},{"field":"mood","op":"eq","value":"x"}]}"""));
        var forty = new string('y', 40);
        Assert.Contains($"$: unknown property \"{forty}\"", Errors($$"""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"{{forty}}":1}"""));
        Assert.Equal(["where: unknown property \"x\"", "where.value: a year from 1000 to 2100"], WhereErrors("""{"field":"beginYear","op":"eq","value":1,"x":1}"""));
    }

    [Fact]
    public void Error_paths_and_counts_reach_into_any_all_and_relations()
    {
        Assert.Equal(["where.any[1]: label has no data yet"], QueryRules.Validate(Q("""{"any":[{"field":"name","op":"eq","value":"a"},{"field":"label","op":"eq","value":"x"}]}""")));
        Assert.Equal(["where.all[1]: label has no data yet"], QueryRules.Validate(Q("""{"all":[{"field":"name","op":"eq","value":"a"},{"field":"label","op":"eq","value":"x"}]}""")));
        static string All(int n) => n == 0 ? """{"field":"name","op":"eq","value":"a"}""" : $$"""{"all":[{{All(n - 1)}}]}""";
        Assert.Empty(QueryRules.Validate(Q(All(5))));
        Assert.Equal(["where.all[0].all[0].all[0].all[0].all[0].all[0]: nested more than 6 levels"], QueryRules.Validate(Q(All(6))));
        static string Any(int n) => n == 0 ? """{"field":"name","op":"eq","value":"a"}""" : $$"""{"any":[{{Any(n - 1)}}]}""";
        Assert.Equal(["where.any[0].any[0].any[0].any[0].any[0].any[0]: nested more than 6 levels"], QueryRules.Validate(Q(Any(6))));
        var relation = """{"relation":{"type":"member_of","direction":"outgoing"},"target":{"where":{"not":{"not":{"not":{"not":{"field":"name","op":"eq","value":"a"}}}}}}}""";
        Assert.Empty(QueryRules.Validate(Q(relation)));
        Assert.Equal(["where.not.target.where.not.not.not.not: nested more than 6 levels"],
            QueryRules.Validate(Q("""{"not":""" + relation + "}")));
        var sixteenRelations = string.Join(",", Enumerable.Repeat("""{"relation":{"type":"credit","direction":"outgoing"},"target":{}}""", 8));
        Assert.Equal(["where: at most 16 conditions (found 17)"],
            QueryRules.Validate(Q("""{"all":[{"all":[""" + sixteenRelations + """]},{"all":[""" + sixteenRelations + """]},{"relation":{"type":"credit","direction":"outgoing"},"target":{}}]}""")));
        static string Not(int n) => n == 0 ? """{"field":"label","op":"eq","value":"x"}""" : $$"""{"not":{{Not(n - 1)}}}""";
        Assert.Equal(["where.not.not.not.not.not.not: nested more than 6 levels"], QueryRules.Validate(Q(Not(6))));
    }

    [Theory]
    [InlineData("person")]
    [InlineData("group")]
    [InlineData("orchestra")]
    [InlineData("choir")]
    [InlineData("character")]
    [InlineData("other")]
    public void Every_musicbrainz_artist_type_is_a_kind(string kind) => Assert.True(QueryRules.IsArtistKind(kind));

    [Fact]
    public void The_writer_leaves_out_an_empty_order_and_writes_descending()
    {
        Assert.DoesNotContain("orderBy", QueryWriter.Write(Q("""{"field":"name","op":"eq","value":"x"}""")), StringComparison.Ordinal);
        Assert.Contains("""{"field":"name","direction":"desc"}""",
            QueryWriter.Write(Q("""{"field":"name","op":"eq","value":"x"}""", ""","orderBy":[{"field":"name","direction":"desc"}]""")), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_order_field_once()
    {
        var q = Q("""{"field":"name","op":"eq","value":"a"}""", ""","orderBy":[{"field":"name","direction":"asc"},{"field":"name","direction":"desc"}]""");
        Assert.Equal(["orderBy: each field once"], QueryRules.Validate(q));
    }

    [Fact]
    public void Helpers_name_families_countries_and_kinds()
    {
        Assert.Equal(GenreFamily.SoulRnB, QueryRules.Family("soulrnb"));
        Assert.Null(QueryRules.Family("soul"));
        Assert.True(QueryRules.IsCountry("gb"));
        Assert.False(QueryRules.IsCountry("g"));
        Assert.True(QueryRules.IsArtistKind("Orchestra"));
        Assert.False(QueryRules.IsArtistKind("duo"));
        Assert.Throws<ArgumentNullException>(() => QueryRules.Family(null!));
        Assert.Throws<ArgumentNullException>(() => QueryRules.Validate(null!));
        Assert.Throws<ArgumentNullException>(() => QueryWriter.Write(null!));
    }

    [Fact]
    public void Every_name_has_its_wire_form_and_unknown_values_throw()
    {
        Assert.Equal("genreFamily", QueryNames.Of(QueryField.GenreFamily));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryNames.Of((QueryField)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryNames.Of((QueryOp)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryNames.Of((QueryOrderField)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryNames.Of((QueryTiming)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryNames.Of((QueryTargetKind)99));
        Assert.Equal("incoming", QueryNames.Of(QueryDirection.Incoming));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryRules.Validate(new InterpretedQuery(new Unknown(), [], 5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryWriter.Write(new InterpretedQuery(new Unknown(), [], 5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => QueryWriter.Write(new InterpretedQuery(new QueryFieldPredicate(QueryField.Name, QueryOp.Eq, new OddValue()), [], 5)));
    }

    [Fact]
    public void The_writer_puts_every_shape_in_canonical_form()
    {
        var q = Q("""{"any":[{"not":{"field":"genre","op":"in","value":["a","b"]}},{"field":"beginYear","op":"between","value":[1970,1979]},{"field":"endYear","op":"eq","value":1980},{"relation":{"type":"credit","direction":"incoming","role":"producer"},"target":{"kind":"person","where":{"relation":{"type":"member_of","direction":"outgoing","timing":"before"},"target":{}}}}]}""",
            ""","orderBy":[{"field":"beginYear","direction":"asc"}],"limit":9""");
        Assert.Equal(
            """{"schemaVersion":"1.0","find":"artist","where":{"any":[{"not":{"field":"genre","op":"in","value":["a","b"]}},{"field":"beginYear","op":"between","value":[1970,1979]},{"field":"endYear","op":"eq","value":1980},{"relation":{"type":"credit","direction":"incoming","role":"producer"},"target":{"kind":"person","where":{"relation":{"type":"member_of","direction":"outgoing","timing":"before"},"target":{"kind":"any"}}}}]},"orderBy":[{"field":"beginYear","direction":"asc"}],"limit":9}""",
            QueryWriter.Write(q));
    }

    private static T[] Enum<T>() where T : struct, System.Enum => System.Enum.GetValues<T>();

    // From the output folder up to the repository root (global.json): CallerFilePath is "/_/…" in a CI build (ContinuousIntegrationBuild).
    private static string ContractPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found."), "contracts", "query-schema.json");
    }

    [Fact]
    public void Errors_are_capped_and_counted()
    {
        static string WithUnknown(int n) =>
            """{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"}"""
            + string.Concat(Enumerable.Range(0, n).Select(i => $",\"p{i}\":0")) + "}";
        Assert.Equal(QueryReader.MaxErrors, QueryReader.Read(WithUnknown(QueryReader.MaxErrors)).Errors.Count);
        var many = QueryReader.Read(WithUnknown(QueryReader.MaxErrors + 5)).Errors;
        Assert.Equal(QueryReader.MaxErrors + 1, many.Count);
        Assert.Equal("$: unknown property \"p0\"", many[0]);
        Assert.Equal("… and 5 more", many[^1]);
        Assert.Throws<ArgumentNullException>(() => QueryReader.Capped(null!));

        var rules = QueryRules.Validate(QueryReader.Read(
            """{"schemaVersion":"1.0","find":"artist","where":{"any":[""" + string.Join(",", Enumerable.Range(0, 4).Select(_ => "{\"all\":[" +
                string.Join(",", Enumerable.Range(0, 8).Select(_ => """{"field":"label","op":"eq","value":"x"}""")) + "]}")) + "]}}").Query!);
        Assert.Equal(QueryReader.MaxErrors + 1, rules.Count);
        Assert.StartsWith("… and ", rules[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_target_that_is_no_object_and_an_enum_that_is_no_text_are_errors()
    {
        Assert.Contains("where.target: must be an object", QueryReader.Read(
            """{"schemaVersion":"1.0","find":"artist","where":{"relation":{"type":"member_of","direction":"outgoing"},"target":5}}""").Errors);
        Assert.Contains(QueryReader.Read(
            """{"schemaVersion":"1.0","find":"artist","where":{"relation":{"type":"member_of","direction":7},"target":{"kind":"group"}}}""").Errors,
            e => e.StartsWith("where.relation.direction: one of ", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_that_is_not_valid_Unicode_is_an_error_not_a_crash()
    {
        var read = QueryReader.Read("""{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"\ud800x"}}""");
        Assert.Equal(["$: text that is not valid Unicode"], read.Errors);
        Assert.Null(read.Query);
    }

    private sealed record Unknown : QueryCondition;

    private sealed record OddValue : QueryValue;
}
