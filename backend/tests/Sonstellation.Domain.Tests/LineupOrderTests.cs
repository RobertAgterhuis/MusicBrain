using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

// FR-031, rule lineup-order-v1: the same memberships give the same chart, whatever order the store returns them in.
public sealed class LineupOrderTests
{
    private static readonly Guid Group = Guid.Parse("00000000-0000-4000-8000-0000000000aa");

    [Fact]
    public void Members_follow_their_earliest_known_start_with_unknown_last()
    {
        var (ann, bob, cid) = (Person(1, "Ann"), Person(2, "Bob"), Person(3, "Cid"));
        var order = LineupOrder.Order([Member(1, ann, null, null, false), Member(2, bob, 1975, 1980, true), Member(3, cid, 1968, null, false)], Index(ann, bob, cid));

        Assert.Equal(["Cid", "Bob", "Ann"], order.Select(m => m.Member.Name));
    }

    [Fact]
    public void A_member_counts_from_the_earliest_of_several_periods()
    {
        var (ann, bob) = (Person(1, "Ann"), Person(2, "Bob"));
        var order = LineupOrder.Order(
            [Member(1, ann, 1990, null, false), Member(2, ann, 1970, 1972, true), Member(3, bob, 1980, null, false)], Index(ann, bob));

        Assert.Equal(["Ann", "Bob"], order.Select(m => m.Member.Name));
        Assert.Equal([1970, 1990], order[0].Memberships.Select(r => r.Period.Begin!.Year));
    }

    [Fact]
    public void Same_start_falls_back_to_the_name_ignoring_case_then_the_id()
    {
        var (zed, amy, amy2) = (Person(1, "zed"), Person(3, "Amy"), Person(2, "amy"));
        var order = LineupOrder.Order(
            [Member(1, zed, 1980, null, false), Member(2, amy, 1980, null, false), Member(3, amy2, 1980, null, false)], Index(zed, amy, amy2));

        Assert.Equal([2, 3, 1], order.Select(m => m.Member.Id.Value.ToByteArray()[15]));
    }

    [Fact]
    public void Periods_with_the_same_start_order_by_end_with_unknown_end_before_still_going()
    {
        var ann = Person(1, "Ann");
        var order = LineupOrder.Order(
            [Member(4, ann, 1980, null, false), Member(3, ann, 1980, null, true), Member(2, ann, 1980, 1985, true), Member(1, ann, 1980, 1982, true)],
            Index(ann));

        Assert.Equal([1, 2, 3, 4], Assert.Single(order).Memberships.Select(r => r.Id.Value.ToByteArray()[15]));
    }

    [Fact]
    public void Equal_periods_order_by_relation_id()
    {
        var ann = Person(1, "Ann");
        var order = LineupOrder.Order([Member(9, ann, 1980, null, false), Member(5, ann, 1980, null, false)], Index(ann));

        Assert.Equal([5, 9], Assert.Single(order).Memberships.Select(r => r.Id.Value.ToByteArray()[15]));
    }

    [Fact]
    public void The_input_order_does_not_matter()
    {
        var (ann, bob) = (Person(1, "Ann"), Person(2, "Bob"));
        Relation[] relations = [Member(1, ann, 1970, 1975, true), Member(2, bob, 1972, null, false), Member(3, ann, 1980, null, false)];

        var forward = LineupOrder.Order(relations, Index(ann, bob));
        var backward = LineupOrder.Order(relations.Reverse(), Index(ann, bob));

        Assert.Equal(Flatten(forward), Flatten(backward));
    }

    [Fact]
    public void Other_relation_types_and_unknown_members_are_left_out()
    {
        var ann = Person(1, "Ann");
        var other = Member(2, ann, 1980, null, false) with { Type = RelationType.Collaboration };
        var stranger = Member(3, Person(7, "Stranger"), 1980, null, false);

        var order = LineupOrder.Order([Member(1, ann, 1980, null, false), other, stranger], Index(ann));

        Assert.Equal([1], Assert.Single(order).Memberships.Select(r => r.Id.Value.ToByteArray()[15]));
    }

    [Fact]
    public void The_rule_has_a_version() => Assert.Equal("lineup-order-v1", LineupOrder.RuleVersion);

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => LineupOrder.Order(null!, new Dictionary<Guid, Artist>()));
        Assert.Throws<ArgumentNullException>(() => LineupOrder.Order([], null!));
    }

    private static List<Guid> Flatten(IReadOnlyList<LineupMember> lineup) => [.. lineup.SelectMany(m => m.Memberships).Select(r => r.Id.Value)];

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-0000000000{n:x2}");

    private static Artist Person(int n, string name) => new(new Mbid(Id(n)), ArtistKind.Person, name, name, null, null, Period.Unknown, [], null,
        new Prominence(0.5, "test"), new ExternalIdentifiers(null, null));

    private static Dictionary<Guid, Artist> Index(params Artist[] artists) => artists.ToDictionary(a => a.Id.Value);

    private static Relation Member(int n, Artist member, int? begin, int? end, bool ended) => new(
        new RelationId(Id(n)), RelationType.MemberOf, null, new EntityRef(EntityKind.Artist, member.Id.Value), new EntityRef(EntityKind.Artist, Group),
        new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), ended),
        SourceId.MusicBrainz, n.ToString(System.Globalization.CultureInfo.InvariantCulture), LicenseId.Cc0, new Confidence(1.0),
        new ImportRunId(Guid.Empty), null);
}
