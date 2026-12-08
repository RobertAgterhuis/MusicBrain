using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>FR-092: refusals before the store, catalogue existence, owner-access-v1 on what the store returns, outcomes.</summary>
public sealed class PersonalNoteServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MyId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa");
    private static readonly EntityRef Artist = new(EntityKind.Artist, Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46"));
    private readonly FakeNoteStore _store = new();
    private readonly Catalog _catalog = new();

    [Fact]
    public async Task Without_a_signed_in_caller_nothing_reaches_the_store()
    {
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).SaveAsync(Artist, "text", null, default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).GetAsync(Artist, default));
        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public async Task Invalid_text_a_bad_version_or_an_unknown_target_never_reaches_the_store()
    {
        Assert.IsType<NoteChange.Invalid>(await Service().SaveAsync(Artist, "  ", null, default));
        Assert.Equal("version", Assert.Single(Assert.IsType<NoteChange.Invalid>(await Service().SaveAsync(Artist, "x", 0, default)).Errors).Field);
        Assert.IsType<NoteChange.NotFound>(await Service().SaveAsync(new EntityRef(EntityKind.Label, Artist.Id), "x", null, default));
        _catalog.Exists = false;
        Assert.IsType<NoteChange.NotFound>(await Service().SaveAsync(Artist, "x", null, default));
        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public async Task A_save_passes_text_version_id_and_time_and_returns_the_stored_note()
    {
        var saved = Assert.IsType<NoteChange.Saved>(await Service().SaveAsync(Artist, "Seen live in 1994", 3, default));
        Assert.Equal(("Seen live in 1994", 3, Now), (_store.LastBody, _store.LastExpected, _store.LastNow));
        Assert.Equal(new UserId(MyId), saved.Note.Owner);
    }

    [Theory]
    [InlineData(NoteWriteOutcome.Conflict, typeof(NoteChange.Conflict))]
    [InlineData(NoteWriteOutcome.NotFound, typeof(NoteChange.NotFound))]
    public async Task Store_outcomes_map_to_changes(NoteWriteOutcome outcome, Type expected)
    {
        _store.Outcome = outcome;
        Assert.IsType(expected, await Service().SaveAsync(Artist, "x", 1, default));
        Assert.IsType(expected, await Service().DeleteAsync(Artist, 1, default));
    }

    [Fact]
    public async Task A_note_the_store_returns_for_someone_else_is_treated_as_missing()
    {
        _store.Owner = new UserId(Guid.NewGuid());
        Assert.Null(await Service().GetAsync(Artist, default));
        Assert.IsType<NoteChange.NotFound>(await Service().SaveAsync(Artist, "x", 1, default));
    }

    [Fact]
    public async Task Deleting_and_history_work_on_note_targets_only()
    {
        Assert.IsType<NoteChange.Deleted>(await Service().DeleteAsync(Artist, 2, default));
        Assert.IsType<NoteChange.NotFound>(await Service().DeleteAsync(new EntityRef(EntityKind.Recording, Artist.Id), 2, default));
        Assert.Single(await Service().HistoryAsync(Artist, default));
        Assert.Equal(PersonalNoteService.HistoryLimit, _store.LastLimit);
        Assert.Empty(await Service().HistoryAsync(new EntityRef(EntityKind.Release, Artist.Id), default));
        Assert.NotNull(await Service().GetAsync(Artist, default));
        Assert.Null(await Service().GetAsync(new EntityRef(EntityKind.Label, Artist.Id), default));
    }

    private PersonalNoteService Service(bool signedIn = true) =>
        new(new PersonalAccountService(new Accounts(), new Caller(signedIn), TestAccess.Of(new Caller(signedIn)), new FixedTime(Now), new Ids()), _store,
            _catalog, new FixedTime(Now), new Ids());

    private sealed record Caller(bool IsAuthenticated) : ICurrentUser
    {
        public string? Subject => "sub";
        public string? Issuer => "https://kc.test";
        public string? Name => null;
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

    private sealed class Catalog : ICatalogLookup
    {
        public bool Exists { get; set; } = true;

        public Task<bool> ExistsAsync(EntityRef entity, CancellationToken cancellationToken) => Task.FromResult(Exists);
    }

    internal sealed class FakeNoteStore : IPersonalNoteStore
    {
        public int Calls { get; private set; }
        public NoteWriteOutcome Outcome { get; set; } = NoteWriteOutcome.Done;
        public UserId Owner { get; set; } = new(MyId);
        public string? LastBody { get; private set; }
        public int? LastExpected { get; private set; }
        public DateTimeOffset LastNow { get; private set; }
        public int LastLimit { get; private set; }
        public Dictionary<Guid, string> ArtistNotes { get; } = [];
        public Dictionary<Guid, string> SharedNotes { get; } = [];

        public Task<NoteRecord?> GetNoteAsync(UserId owner, EntityRef target, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<NoteRecord?>(new NoteRecord(Guid.NewGuid(), Owner, target, "text", 1, Now, Now));
        }

        public Task<NoteWrite> SaveNoteAsync(UserId owner, EntityRef target, string body, int? expectedVersion, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            (LastBody, LastExpected, LastNow) = (body, expectedVersion, now);
            return Task.FromResult(new NoteWrite(Outcome, Outcome == NoteWriteOutcome.Done ? new NoteRecord(newId, Owner, target, body, 1, now, now) : null));
        }

        public Task<NoteWriteOutcome> DeleteNoteAsync(UserId owner, EntityRef target, int expectedVersion, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Outcome);
        }

        public Task<IReadOnlyList<NoteVersion>> GetHistoryAsync(UserId owner, EntityRef target, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            LastLimit = limit;
            return Task.FromResult<IReadOnlyList<NoteVersion>>([new NoteVersion(1, "text", Now)]);
        }

        public Task<IReadOnlyDictionary<Guid, string>> GetArtistNotesAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ArtistNotes.Where(n => artists.Contains(n.Key)).ToDictionary());

        public Task<IReadOnlyDictionary<Guid, ArtistNote>> GetArtistNoteRecordsAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ArtistNote>>(ArtistNotes.Where(n => artists.Contains(n.Key)).ToDictionary(n => n.Key, n => new ArtistNote(Guid.Empty, n.Value, 1)));

        public Task<IReadOnlyDictionary<Guid, string>> GetSharedArtistNotesAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(SharedNotes);
    }
}
