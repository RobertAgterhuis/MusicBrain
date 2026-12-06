using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

/// <summary>FR-093 / FR-094: refusals before the store, catalog existence, canonical pairs, owner-access-v1 on what the store returns.</summary>
public sealed class PersonalMarkServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MyId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa");
    private static readonly Guid Unknown = Guid.Parse("00000000-0000-0000-0000-0000000000ff");
    private readonly FakeMarkStore _store = new();

    [Fact]
    public async Task Without_a_signed_in_caller_nothing_reaches_the_store()
    {
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).CreateLinkAsync(A, B, "x", default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).SetMarksAsync(A, true, [], default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).TagsAsync(default));
        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public async Task A_link_is_validated_checked_against_the_catalog_and_stored_in_canonical_order()
    {
        Assert.IsType<MarkChange.Invalid>(await Service().CreateLinkAsync(A, A, "x", default));
        Assert.IsType<MarkChange.Invalid>(await Service().CreateLinkAsync(A, B, " ", default));
        Assert.IsType<MarkChange.NotFound>(await Service().CreateLinkAsync(A, Unknown, "x", default));
        Assert.Equal(0, _store.Writes);

        var done = Assert.IsType<MarkChange.Done>(await Service().CreateLinkAsync(B, A, "  reminds me of  ", default));
        var stored = Assert.Single(_store.Links);
        Assert.Equal((done.Id, PersonalLinkRules.Canonical(A, B), "reminds me of"), ((Guid?)stored.Id, (stored.Low, stored.High), stored.Label));
    }

    [Theory]
    [InlineData(MarkWriteOutcome.Duplicate, typeof(MarkChange.Duplicate))]
    [InlineData(MarkWriteOutcome.LimitReached, typeof(MarkChange.LimitReached))]
    [InlineData(MarkWriteOutcome.NotFound, typeof(MarkChange.NotFound))]
    public async Task Store_outcomes_map_to_changes(MarkWriteOutcome outcome, Type expected)
    {
        _store.Outcome = outcome;
        Assert.IsType(expected, await Service().CreateLinkAsync(A, B, "x", default));
        Assert.IsType(expected, await Service().SetMarksAsync(A, true, ["t"], default));
        Assert.IsType(expected, await Service().UpdateLinkAsync(Guid.NewGuid(), "x", default));
    }

    [Fact]
    public async Task Labels_are_checked_before_an_update_and_deletes_report_missing_links()
    {
        var id = Guid.NewGuid();
        Assert.IsType<MarkChange.Invalid>(await Service().UpdateLinkAsync(id, new string('x', 61), default));
        Assert.Equal(0, _store.Writes);
        Assert.Equal(id, Assert.IsType<MarkChange.Done>(await Service().UpdateLinkAsync(id, " new ", default)).Id);
        Assert.Equal("new", _store.LastLabel);
        Assert.IsType<MarkChange.Done>(await Service().DeleteLinkAsync(id, default));
        _store.Outcome = MarkWriteOutcome.NotFound;
        Assert.IsType<MarkChange.NotFound>(await Service().DeleteLinkAsync(id, default));
    }

    [Fact]
    public async Task Links_list_the_other_artist_by_sort_name_and_drop_foreign_or_unknown_rows()
    {
        _store.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), A, C, "gamma", Now, Now));
        _store.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), A, B, "beta", Now, Now));
        _store.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(Guid.NewGuid()), A, B, "someone else's", Now, Now));
        _store.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), A, Unknown, "left the catalogue", Now, Now));
        _store.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), B, C, "not about A", Now, Now));
        var links = await Service().LinksAsync(A, default);
        Assert.Equal(["beta", "gamma"], links!.Select(l => l.Label));
        Assert.Equal([B, C], links!.Select(l => l.Other.Id.Value));
        Assert.Equal([A], (await Service().LinksAsync(C, default))!.Where(l => l.Label == "gamma").Select(l => l.Other.Id.Value));
    }

    [Fact]
    public async Task Marks_are_cleaned_by_tag_v1_and_only_for_catalog_artists()
    {
        Assert.IsType<MarkChange.Invalid>(await Service().SetMarksAsync(A, false, ["#bad"], default));
        Assert.IsType<MarkChange.NotFound>(await Service().SetMarksAsync(Unknown, true, [], default));
        Assert.Equal(0, _store.Writes);
        Assert.IsType<MarkChange.Done>(await Service().SetMarksAsync(A, true, [" Desert  rock ", "desert ROCK", "live"], default));
        Assert.Equal(["Desert rock", "live"], _store.LastTags);
        Assert.IsType<MarkChange.Done>(await Service().SetMarksAsync(A, false, null, default));
        Assert.Empty(_store.LastTags!);
        Assert.Null(await Service().MarksAsync(Unknown, default));
        Assert.NotNull(await Service().MarksAsync(A, default));
        Assert.Single(await Service().TagsAsync(default));
    }

    private PersonalMarkService Service(bool signedIn = true) =>
        new(new PersonalAccountService(new Accounts(), new Caller(signedIn), new FixedTime(Now), new Ids()), _store, new PersonalMapServiceTests.Graph(),
            new FixedTime(Now), new Ids());

    private sealed record Caller(bool IsAuthenticated) : ICurrentUser
    {
        public string? Subject => "sub";
        public string? Issuer => "https://kc.test";
        public string? Name => null;
        public bool IsAdministrator => false;
    }

    private sealed class Accounts : IPersonalAccountStore
    {
        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken) => Task.FromResult<User?>(null);

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult(new User(new UserId(MyId), identity, now));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    internal sealed class FakeMarkStore : IPersonalMarkStore
    {
        public int Writes { get; private set; }
        public MarkWriteOutcome Outcome { get; set; } = MarkWriteOutcome.Done;
        public List<PersonalLinkRecord> Links { get; } = [];
        public List<PersonalLinkRecord> SharedLinks { get; } = [];
        public Dictionary<Guid, ArtistMarks> Marks { get; } = [];
        public string? LastLabel { get; private set; }
        public IReadOnlyList<string>? LastTags { get; private set; }

        public Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAsync(UserId owner, Guid artist, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PersonalLinkRecord>>(Links);

        public Task<(MarkWriteOutcome Outcome, PersonalLinkRecord? Link)> CreateLinkAsync(
            UserId owner, Guid id, Guid low, Guid high, string label, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Writes++;
            if (Outcome != MarkWriteOutcome.Done) return Task.FromResult<(MarkWriteOutcome, PersonalLinkRecord?)>((Outcome, null));
            var link = new PersonalLinkRecord(id, owner, low, high, label, now, now);
            Links.Add(link);
            return Task.FromResult<(MarkWriteOutcome, PersonalLinkRecord?)>((Outcome, link));
        }

        public Task<MarkWriteOutcome> UpdateLinkAsync(UserId owner, Guid id, string label, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Writes++;
            LastLabel = label;
            return Task.FromResult(Outcome);
        }

        public Task<MarkWriteOutcome> DeleteLinkAsync(UserId owner, Guid id, CancellationToken cancellationToken)
        {
            Writes++;
            return Task.FromResult(Outcome);
        }

        public Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PersonalLinkRecord>>([.. Links.Where(l => artists.Contains(l.Low) && artists.Contains(l.High))]);

        public Task<IReadOnlyList<PersonalLinkRecord>> GetSharedLinksAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PersonalLinkRecord>>(SharedLinks);

        public Task<ArtistMarks> GetMarksAsync(UserId owner, Guid artist, CancellationToken cancellationToken) =>
            Task.FromResult(Marks.GetValueOrDefault(artist, new ArtistMarks(false, [])));

        public Task<MarkWriteOutcome> SetMarksAsync(
            UserId owner, Guid artist, bool favourite, IReadOnlyList<string> tags, Func<Guid> newId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Writes++;
            LastTags = tags;
            return Task.FromResult(Outcome);
        }

        public Task<IReadOnlyList<TagCount>> GetTagsAsync(UserId owner, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TagCount>>([new TagCount("live", 1)]);

        public Task<IReadOnlyDictionary<Guid, ArtistMarks>> GetMarksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ArtistMarks>>(Marks.Where(m => artists.Contains(m.Key)).ToDictionary());
    }
}
