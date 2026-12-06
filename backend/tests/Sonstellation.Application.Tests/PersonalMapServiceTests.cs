using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using Sonstellation.Domain.Paths;
using Sonstellation.Domain.Personal;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

/// <summary>FR-091 / D-41: refusals before the store, owner-access-v1 on what the store returns, share tokens, the map view.</summary>
public sealed class PersonalMapServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid D = Guid.Parse("00000000-0000-0000-0000-00000000000d");
    private static readonly Guid Outside = Guid.Parse("00000000-0000-0000-0000-0000000000ee");
    private static readonly Guid MyId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa");
    private readonly Store _store = new();
    private readonly Graph _graph = new();
    private readonly PersonalNoteServiceTests.FakeNoteStore _notes = new();
    private readonly PersonalMarkServiceTests.FakeMarkStore _marks = new();

    [Theory]
    [InlineData("people", null, true)]
    [InlineData("credits", 1968, true)]
    [InlineData("facts", null, false)] // not a lens
    [InlineData("", null, false)]
    [InlineData("people", 999, false)]
    [InlineData("people", 2101, false)]
    public async Task A_step_needs_a_known_lens_and_a_plausible_year(string lens, int? year, bool recorded)
    {
        var head = await Service().RecordStepAsync(A, lens, year, default);
        Assert.Equal(recorded, head is not null);
        Assert.Equal(recorded ? 1 : 0, _store.Steps.Count);
    }

    [Fact]
    public async Task A_step_on_an_unknown_artist_is_refused_and_a_known_one_is_recorded_with_the_injected_time()
    {
        Assert.Null(await Service().RecordStepAsync(Guid.NewGuid(), "people", null, default));
        await Service().RecordStepAsync(A, "people", 1970, default);
        var step = Assert.Single(_store.Steps);
        Assert.Equal((new UserId(MyId), new EntityRef(EntityKind.Artist, A), "people", (int?)1970, Now), step);
    }

    [Fact]
    public async Task Without_a_signed_in_caller_nothing_reaches_the_store()
    {
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).ListMapsAsync(default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).RecordStepAsync(A, "people", null, default));
        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public async Task A_map_the_store_returns_for_someone_else_is_treated_as_missing()
    {
        _store.Map = Map(owner: new UserId(Guid.NewGuid()));
        Assert.Null(await Service().GetMapAsync(_store.Map.Id, default));
        Assert.Null(await Service().ShareAsync(_store.Map.Id, default));
    }

    [Fact]
    public async Task Creating_a_map_validates_names_and_that_every_artist_exists()
    {
        Assert.IsType<MapChange.Invalid>(await Service().CreateMapAsync("  ", null, [A], default));
        var unknown = Assert.IsType<MapChange.Invalid>(await Service().CreateMapAsync("Mine", null, [A, Guid.NewGuid()], default));
        Assert.Equal("artists", Assert.Single(unknown.Errors).Field);
        Assert.IsType<MapChange.Done>(await Service().CreateMapAsync(" Mine ", "  ", [A, B], default));
        Assert.Equal(("Mine", (string?)null), (_store.Created!.Name, _store.Created.Description));
        Assert.Equal([A, B], _store.Created.Artists);
    }

    [Fact]
    public async Task Sharing_creates_a_token_from_secure_random_bytes_once_and_keeps_it_afterwards()
    {
        _store.Map = Map();
        var token = await Service().ShareAsync(_store.Map.Id, default);
        Assert.Equal(ShareToken.From(new byte[16]), token);
        _store.Map = _store.Map with { ShareToken = "existing-token-kept-as-is" };
        Assert.Equal("existing-token-kept-as-is", await Service().ShareAsync(_store.Map.Id, default));
        Assert.Equal(1, _store.TokensSet);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("'; DROP TABLE personal.map; --")]
    public async Task A_malformed_share_token_never_reaches_the_store(string? token)
    {
        Assert.Null(await Service().GetSharedMapAsync(token, default));
        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public async Task A_shared_map_is_shown_only_for_its_exact_token()
    {
        var token = ShareToken.From(new byte[16]);
        _store.Map = Map() with { ShareToken = ShareToken.From(Enumerable.Repeat((byte)1, 16).ToArray()) };
        Assert.Null(await Service().GetSharedMapAsync(token, default));
        _store.Map = _store.Map with { ShareToken = token };
        Assert.NotNull(await Service().GetSharedMapAsync(token, default));
    }

    [Fact]
    public async Task The_view_draws_only_relations_between_artists_on_the_map_in_the_map_order()
    {
        _store.Map = Map(artists: [C, A, B]);
        _graph.Links.AddRange([Rel("ab", A, B), Rel("bc", B, C, RelationType.SideProject), Rel("a-outside", A, Outside)]);
        var view = (await Service().GetMapAsync(_store.Map.Id, default))!;

        Assert.Equal([C, A, B], view.Artists.Select(a => a.Id.Value));
        Assert.Equal(["ab", "bc"], view.Relations.Select(r => r.SourceRecordId).Order());
        Assert.True(view.RelationsComplete);
        Assert.Equal("mb-1", view.DataVersion.Value);
        Assert.True(_graph.LastTraversal!.WriterCredits);
        Assert.Equal(Enum.GetValues<RelationType>().Length, _graph.LastTraversal.Types.Count);
    }

    [Fact]
    public async Task An_artist_no_longer_in_the_catalog_is_left_out_of_the_view_and_a_lone_artist_needs_no_relations()
    {
        _store.Map = Map(artists: [A, Guid.NewGuid()]);
        var view = (await Service().GetMapAsync(_store.Map.Id, default))!;
        Assert.Equal([A], view.Artists.Select(a => a.Id.Value));
        Assert.Empty(view.Relations);
        Assert.Null(_graph.LastTraversal);
    }

    [Fact]
    public async Task Over_the_adjacency_budget_or_the_relation_cap_the_view_says_incomplete()
    {
        _store.Map = Map(artists: [A, B]);
        _graph.FullAnswer = true;
        Assert.False((await Service().GetMapAsync(_store.Map.Id, default))!.RelationsComplete);

        _graph.FullAnswer = false;
        _graph.Links.AddRange(Enumerable.Range(0, PersonalMapService.MaxRelations + 1).Select(i => Rel("r" + i, A, B)));
        var view = (await Service().GetMapAsync(_store.Map.Id, default))!;
        Assert.False(view.RelationsComplete);
        Assert.Equal(PersonalMapService.MaxRelations, view.Relations.Count);
    }

    [Fact]
    public async Task The_owner_sees_their_notes_and_a_share_viewer_the_notes_the_database_allows()
    {
        _store.Map = Map(artists: [A, B]);
        _notes.ArtistNotes[A] = "mine";
        _notes.ArtistNotes[C] = "not on this map";
        Assert.Equal(new Dictionary<Guid, string> { [A] = "mine" }, (await Service().GetMapAsync(_store.Map.Id, default))!.Notes);

        var token = ShareToken.From(new byte[16]);
        _store.Map = _store.Map with { ShareToken = token };
        _notes.SharedNotes[B] = "shared";
        Assert.Equal(new Dictionary<Guid, string> { [B] = "shared" }, (await Service().GetSharedMapAsync(token, default))!.Notes);
    }

    [Fact]
    public async Task The_owner_sees_links_and_marks_and_a_share_viewer_only_the_links()
    {
        _store.Map = Map(artists: [A, B]);
        var link = new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), A, B, "twins", Now, Now);
        _marks.Links.Add(link);
        _marks.Marks[A] = new ArtistMarks(true, ["desert"]);
        var mine = (await Service().GetMapAsync(_store.Map.Id, default))!;
        Assert.Equal([link], mine.PersonalLinks);
        Assert.Equal(new ArtistMarks(true, ["desert"]).Favourite, mine.Marks[A].Favourite);
        Assert.Equal(["desert"], mine.Marks[A].Tags);

        var token = ShareToken.From(new byte[16]);
        _store.Map = _store.Map with { ShareToken = token };
        _marks.SharedLinks.Add(link);
        var shared = (await Service().GetSharedMapAsync(token, default))!;
        Assert.Equal([link], shared.PersonalLinks);
        Assert.Empty(shared.Marks);
    }

    [Fact]
    public async Task An_export_is_the_owners_map_as_a_vault_and_someone_elses_map_is_not_found()
    {
        var options = new VaultOptions(new Uri("https://sonstellation.example/"), "nl", false, false);
        _store.Map = Map(owner: new UserId(Outside), artists: [A, B]);
        Assert.Null(await Service().ExportObsidianAsync(_store.Map.Id, options, default));

        _store.Map = Map(artists: [A, B]) with { Name = "Desert trip" };
        _notes.ArtistNotes[A] = "loud";
        _marks.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), new UserId(MyId), A, B, "twins", Now, Now));
        _marks.Marks[A] = new ArtistMarks(true, ["desert"]);
        var export = (await Service().ExportObsidianAsync(_store.Map.Id, options, default))!;
        Assert.Equal("sonstellation-desert-trip.zip", export.FileName);
        Assert.Equal(export.Content, (await Service().ExportObsidianAsync(_store.Map.Id, options, default))!.Content);

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(export.Content));
        Assert.Equal("sonstellation-desert-trip/index.md", zip.Entries[0].FullName);
        Assert.Equal(3, zip.Entries.Count);
        var note = zip.Entries.Select(e => new StreamReader(e.Open()).ReadToEnd()).Single(c => c.Contains($"mbid: \"{A}\"", StringComparison.Ordinal));
        Assert.Contains("loud", note, StringComparison.Ordinal);
        Assert.Contains("favourite: true", note, StringComparison.Ordinal);
        Assert.Contains("tags: [\"desert\"]", note, StringComparison.Ordinal);
        Assert.Contains("“twins”", note, StringComparison.Ordinal);
        Assert.Contains($"https://sonstellation.example/nl/artist/{A}", note, StringComparison.Ordinal);
        Assert.DoesNotContain("exported_at", note, StringComparison.Ordinal);

        var stamped = (await Service().ExportObsidianAsync(_store.Map.Id, options with { IncludeExportedAt = true }, default))!;
        using var stampedZip = new System.IO.Compression.ZipArchive(new MemoryStream(stamped.Content));
        using var index = new StreamReader(stampedZip.Entries[0].Open());
        Assert.Contains("exported_at: \"2026-12-06T12:00:00Z\"", index.ReadToEnd(), StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentNullException>(() => Service().ExportObsidianAsync(_store.Map.Id, null!, default));
    }

    [Fact]
    public async Task Keeping_a_trail_turns_its_artists_into_a_map_and_an_unknown_trail_is_not_found()
    {
        Assert.IsType<MapChange.NotFound>(await Service().KeepTrailAsync(Guid.NewGuid(), "Trip", null, default));
        _store.Trail = new TrailRecord(Guid.NewGuid(), Now, Now, 3, null, [A, B]);
        Assert.IsType<MapChange.Invalid>(await Service().KeepTrailAsync(_store.Trail.Id, "", null, default));
        Assert.IsType<MapChange.Done>(await Service().KeepTrailAsync(_store.Trail.Id, "Trip", null, default));
        Assert.Equal(("Trip", (string?)null), (_store.Kept!.Name, _store.Kept.Description));
        Assert.Equal([A, B], _store.Kept.Artists);
    }

    [Fact]
    public async Task Updates_report_conflicts_and_missing_maps_from_the_store()
    {
        _store.UpdateOutcome = MapUpdateOutcome.Conflict;
        Assert.IsType<MapChange.Conflict>(await Service().UpdateMapAsync(Guid.NewGuid(), 1, "M", null, [A], default));
        _store.UpdateOutcome = MapUpdateOutcome.NotFound;
        Assert.IsType<MapChange.NotFound>(await Service().UpdateMapAsync(Guid.NewGuid(), 1, "M", null, [A], default));
        _store.UpdateOutcome = MapUpdateOutcome.Updated;
        Assert.IsType<MapChange.Done>(await Service().UpdateMapAsync(Guid.NewGuid(), 1, "M", null, [A], default));
        Assert.IsType<MapChange.Invalid>(await Service().UpdateMapAsync(Guid.NewGuid(), 1, "", null, [A], default));
    }

    [Fact]
    public async Task Trails_list_their_artists_and_retention_uses_the_90_day_cut_off()
    {
        _store.Trail = new TrailRecord(Guid.NewGuid(), Now, Now, 2, null, [B, A]);
        var trail = Assert.Single(await Service().ListTrailsAsync(default));
        Assert.Equal([B, A], trail.Artists.Select(a => a.Id.Value));

        await new TrailRetentionJob(_store, new FixedTime(Now)).RunAsync(default);
        Assert.Equal(Now.AddDays(-90), _store.RetentionCutoff);
    }

    private static MapRecord Map(UserId? owner = null, IReadOnlyList<Guid>? artists = null) =>
        new(Guid.NewGuid(), owner ?? new UserId(MyId), "Map", null, 1, null, artists ?? [A], Now, Now);

    private PersonalMapService Service(bool signedIn = true)
    {
        var accounts = new PersonalAccountService(new Accounts(), new Caller(signedIn), new FixedTime(Now), new Ids());
        return new PersonalMapService(accounts, _store, _graph, _graph, new FixedTime(Now), new Ids(), new ZeroSecrets(), _notes, _marks);
    }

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

    private sealed class ZeroSecrets : ISecretGenerator
    {
        public byte[] NewBytes(int count) => new byte[count];
    }

    internal sealed class Graph : IPathGraph, IGraphReadModel
    {
        private static readonly Dictionary<Guid, Artist> Known = new() { [A] = Artist(A, "Alpha"), [B] = Artist(B, "Beta"), [C] = Artist(C, "Gamma"), [D] = Artist(D, "Delta") };
        public List<Relation> Links { get; } = [];
        public bool FullAnswer { get; set; }
        public Traversal? LastTraversal { get; private set; }

        public Task<IReadOnlyList<AdjacentRelation>> ExpandAsync(IReadOnlyCollection<Guid> nodes, Traversal traversal, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AdjacentRelation>> ExpandBoundedAsync(IReadOnlyCollection<Guid> nodes, Traversal traversal, int maxRows, CancellationToken cancellationToken)
        {
            LastTraversal = traversal;
            if (FullAnswer) return Task.FromResult<IReadOnlyList<AdjacentRelation>>([.. Enumerable.Range(0, maxRows).Select(_ => new AdjacentRelation(A, Outside, Guid.NewGuid(), 1))]);
            var rows = Links.SelectMany(r => new[] { new AdjacentRelation(r.From.Id, r.To.Id, r.Id.Value, 1), new AdjacentRelation(r.To.Id, r.From.Id, r.Id.Value, 1) })
                .Where(a => nodes.Contains(a.Node)).ToList();
            return Task.FromResult<IReadOnlyList<AdjacentRelation>>(rows);
        }

        public Task<IReadOnlyList<Relation>> GetRelationsAsync(IReadOnlyCollection<Guid> relationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Relation>>([.. Links.Where(r => relationIds.Contains(r.Id.Value))]);

        public Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Artist>>([.. artistIds.Where(Known.ContainsKey).Select(id => Known[id])]);

        public Task<IReadOnlyDictionary<Guid, double>> GetProminenceAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DataVersion> GetDataVersionAsync(CancellationToken cancellationToken) => Task.FromResult(new DataVersion("mb-1"));

        public Task<Artist?> FindArtistAsync(Mbid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LineupMember>> GetLineupAsync(Mbid group, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Store : IPersonalMapStore
    {
        public int Calls { get; private set; }
        public List<(UserId, EntityRef, string, int?, DateTimeOffset)> Steps { get; } = [];
        public MapRecord? Map { get; set; }
        public TrailRecord? Trail { get; set; }
        public MapDraft? Created { get; private set; }
        public MapDraft? Kept { get; private set; }
        public int TokensSet { get; private set; }
        public MapUpdateOutcome UpdateOutcome { get; set; }
        public DateTimeOffset? RetentionCutoff { get; private set; }

        public Task<TrailHead> RecordStepAsync(UserId owner, EntityRef entity, string lens, int? year, DateTimeOffset now, Guid newTrailId, CancellationToken cancellationToken)
        {
            Calls++;
            Steps.Add((owner, entity, lens, year, now));
            return Task.FromResult(new TrailHead(newTrailId, now, Steps.Count, entity, false));
        }

        public Task<IReadOnlyList<TrailRecord>> ListTrailsAsync(UserId owner, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<TrailRecord>>(Trail is null ? [] : [Trail]);
        }

        public Task<Guid?> KeepTrailAsync(UserId owner, Guid trailId, MapDraft draft, Guid newMapId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            Kept = draft;
            return Task.FromResult<Guid?>(newMapId);
        }

        public Task<TrailRecord?> GetTrailAsync(UserId owner, Guid trailId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Trail?.Id == trailId ? Trail : null);
        }

        public Task CreateMapAsync(UserId owner, Guid id, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            Created = draft;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<MapListItem>> ListMapsAsync(UserId owner, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<MapListItem>>([]);
        }

        public Task<MapRecord?> GetMapAsync(UserId owner, Guid id, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Map?.Id == id ? Map : null);
        }

        public Task<MapUpdateOutcome> UpdateMapAsync(UserId owner, Guid id, int expectedVersion, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(UpdateOutcome);
        }

        public Task<bool> DeleteMapAsync(UserId owner, Guid id, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> SetShareTokenAsync(UserId owner, Guid id, string? token, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            TokensSet++;
            return Task.FromResult(true);
        }

        public Task<MapRecord?> GetSharedMapAsync(string token, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Map);
        }

        public Task<int> DeleteExpiredTrailsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
        {
            RetentionCutoff = cutoff;
            return Task.FromResult(0);
        }
    }
}
