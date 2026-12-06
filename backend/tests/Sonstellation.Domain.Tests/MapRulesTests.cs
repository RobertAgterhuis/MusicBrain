using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-091, NFR-06, D-38, D-41): trail sessions (MC/DC), retention cut-off, map validation, share tokens.</summary>
public sealed class MapRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly EntityRef KingsX = new(EntityKind.Artist, Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46"));
    private static readonly EntityRef Kyuss = new(EntityKind.Artist, Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f"));

    private static TrailHead Head(int minutesAgo = 10, int steps = 3, bool kept = false) => new(Guid.NewGuid(), Now.AddMinutes(-minutesAgo), steps, KingsX, kept);

    public static TheoryData<string, TrailHead?, bool> SessionCases => new()
    {
        { "recent open trail with room", Head(), true },
        { "no trail yet", null, false },
        { "kept as a map", Head(kept: true), false },
        { "full", Head(steps: TrailRules.MaxSteps), false },
        { "one below full", Head(steps: TrailRules.MaxSteps - 1), true },
        { "last step exactly 30 minutes ago", Head(minutesAgo: 30), true },
        { "last step 31 minutes ago", Head(minutesAgo: 31), false },
        { "last step in the future (clock skew)", Head(minutesAgo: -1), false },
        { "last step now", Head(minutesAgo: 0), true },
    };

    [Theory]
    [MemberData(nameof(SessionCases))]
    public void A_step_continues_the_latest_trail_only_while_the_session_lasts_mcdc(string _, TrailHead? latest, bool expected) =>
        Assert.Equal(expected, TrailRules.Continues(latest, Now));

    [Fact]
    public void The_same_artist_twice_in_a_row_is_one_step()
    {
        Assert.True(TrailRules.IsRepeat(Head(), KingsX));
        Assert.False(TrailRules.IsRepeat(Head(), Kyuss));
        Assert.Equal(("trail-session-v1", "trail-retention-v1"), (TrailRules.Version, TrailRetention.Version));
    }

    [Fact]
    public void Unkept_trails_are_kept_for_90_days_d38() => Assert.Equal(new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero), TrailRetention.CutoffAt(Now));

    [Theory]
    [InlineData("Desert rock", null, 0)]
    [InlineData("  Desert rock  ", "  ", 0)]
    [InlineData("", null, 1)]
    [InlineData("   ", null, 1)]
    [InlineData(null, null, 1)]
    public void A_map_needs_a_name(string? name, string? description, int errors) =>
        Assert.Equal(errors, MapRules.Validate(name, description, []).Count);

    [Fact]
    public void Names_descriptions_and_node_counts_are_bounded()
    {
        Assert.Empty(MapRules.Validate(new string('n', MapRules.MaxName), new string('d', MapRules.MaxDescription), [.. Enumerable.Range(0, MapRules.MaxNodes).Select(_ => Guid.NewGuid())]));
        Assert.Equal("name", Assert.Single(MapRules.Validate(new string('n', MapRules.MaxName + 1), null, [])).Field);
        Assert.Equal("description", Assert.Single(MapRules.Validate("m", new string('d', MapRules.MaxDescription + 1), [])).Field);
        Assert.Equal("artists", Assert.Single(MapRules.Validate("m", null, [.. Enumerable.Range(0, MapRules.MaxNodes + 1).Select(_ => Guid.NewGuid())])).Field);
    }

    [Fact]
    public void An_artist_is_on_a_map_once_and_never_the_empty_id()
    {
        Assert.Equal("artists", Assert.Single(MapRules.Validate("m", null, [KingsX.Id, KingsX.Id])).Field);
        Assert.Equal("artists", Assert.Single(MapRules.Validate("m", null, [Guid.Empty])).Field);
        Assert.Null(MapRules.CleanDescription("  "));
        Assert.Equal("text", MapRules.CleanDescription(" text "));
    }

    [Fact]
    public void A_trail_becomes_a_map_of_its_distinct_artists_in_first_visit_order()
    {
        var relation = new EntityRef(EntityKind.Relation, Guid.NewGuid());
        Assert.Equal([KingsX.Id, Kyuss.Id], MapRules.NodesFromTrail([KingsX, Kyuss, KingsX, relation, Kyuss]));
        var many = Enumerable.Range(0, MapRules.MaxNodes + 5).Select(_ => new EntityRef(EntityKind.Artist, Guid.NewGuid())).ToList();
        Assert.Equal(MapRules.MaxNodes, MapRules.NodesFromTrail(many).Count);
    }

    [Fact]
    public void A_share_token_is_128_bits_in_base64url_and_parsing_accepts_only_that_shape()
    {
        var bytes = Enumerable.Range(0, ShareToken.Bytes).Select(i => (byte)(i * 37 + 251)).ToArray();
        var token = ShareToken.From(bytes);
        Assert.Equal(22, token.Length);
        Assert.True(ShareToken.IsWellFormed(token));
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
        Assert.True(ShareToken.IsWellFormed(ShareToken.From(new byte[16])));
        Assert.True(ShareToken.IsWellFormed(ShareToken.From(Enumerable.Repeat((byte)255, 16).ToArray())));
        Assert.Throws<ArgumentException>(() => ShareToken.From(new byte[15]));
        foreach (var bad in new[] { null, "", token[..21], token + "A", token[..21] + "B", token[..21] + "=", "a+b/" + token[4..] })
        {
            Assert.False(ShareToken.IsWellFormed(bad), bad);
        }
    }

    [Fact]
    public void Validation_messages_are_the_ones_the_api_shows()
    {
        var a = Guid.NewGuid();
        Assert.Equal([("name", "A map needs a name."), ("artists", "An artist can be on a map only once."), ("artists", "Unknown artist.")],
            MapRules.Validate(" ", null, [a, a, Guid.Empty]));
        Assert.Equal([("name", "At most 100 characters."), ("description", "At most 1000 characters."), ("artists", "At most 200 artists on a map.")],
            MapRules.Validate(new string('n', 101), new string('d', 1001), [.. Enumerable.Range(0, 201).Select(_ => Guid.NewGuid())]));
        Assert.Throws<ArgumentNullException>(() => MapRules.Validate("Map", null, null!));
        Assert.Equal("A share token needs exactly 16 random bytes. (Parameter 'random')",
            Assert.Throws<ArgumentException>(() => ShareToken.From(new byte[15])).Message);
    }

    [Theory]
    [InlineData("Seattle\u0007", null, "name")]
    [InlineData("\u202Eelttaes", null, "name")]
    [InlineData("Seattle", "line one\u2066", "description")]
    [InlineData("Seattle", "bell\u0007", "description")]
    [InlineData("Seattle", "\u202A", "description")]
    [InlineData("Seattle", "\u2069", "description")]
    [InlineData("\u202E", null, "name")]
    [InlineData("Seat\ntle", null, "name")]
    [InlineData("Seat\u200Btle", null, "name")]
    [InlineData("Seattle", "zero\u200Fwidth", "description")]
    public void Control_and_direction_characters_are_refused(string name, string? description, string field) =>
        Assert.Equal([(field, MapRules.UnsafeText)], MapRules.Validate(name, description, []));

    [Theory]
    [InlineData('\u2029', false)]
    [InlineData('\u202A', true)]
    [InlineData('\u202E', true)]
    [InlineData('\u202F', false)]
    [InlineData('\u2065', false)]
    [InlineData('\u2066', true)]
    [InlineData('\u2069', true)]
    [InlineData('\u206A', false)]
    public void Direction_controls_are_exactly_the_embedding_override_and_isolate_ranges(char c, bool expected) =>
        Assert.Equal(expected, PersonalText.IsDirectionControl(c));

    [Fact]
    public void Line_breaks_and_tabs_stay_allowed_in_a_description() =>
        Assert.Empty(MapRules.Validate("Seattle", "line one\r\nline two\tend", []));
}
