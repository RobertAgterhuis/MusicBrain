using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Critical tier (FR-111, ADR 0011 §9, D-57): personal content reaches a prompt only through rule personal-data-consent-v2 — so only on the
/// asker's own key —, takes effect and stops on the next request, and a narration made with it lives only in the owner's store — never in
/// the shared cache.
/// </summary>
public sealed class PersonalNarrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly UserId Me = new(Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa"));
    private const string Issuer = "https://id.example/realms/sonstellation";

    private readonly Model _model = new();
    private readonly SharedStore _shared = new();
    private readonly Consents _consents = new();
    private readonly PersonalNoteServiceTests.FakeNoteStore _notes = new();
    private readonly PersonalMarkServiceTests.FakeMarkStore _marks = new();
    private readonly Narrations _narrations = new();
    private readonly CurrentUser _user = new() { IsAuthenticated = true, Issuer = Issuer, Subject = "sub-1" };
    private readonly Accounts _accounts = new();
    private readonly CallerKeys _keys = new();
    private readonly AdminSettings _settings = AdminSettings.Defaults;
    private int _nextId;

    private PersonalNarrationSource Source() => new(_user, _accounts, _consents, _notes, _marks, _narrations, new FixedTime(Now));

    private async Task<List<NarrationEvent>> Run()
    {
        var narrator = new PathNarrator(_model, _shared, new Ledger(), new Settings(_settings), _keys, new Ids(() => new Guid(++_nextId, 0, 0, new byte[8])),
            new FixedTime(Now), NullLogger<PathNarrator>.Instance, Source());
        var events = new List<NarrationEvent>();
        await foreach (var e in narrator.NarrateAsync(Path(), new NarrationCaller("user:sub-1"), CancellationToken.None)) events.Add(e);
        return events;
    }

    private void Grant(ConsentScope scope, DateTimeOffset? at = null) =>
        _consents.Rows.Add(new ScopedConsent(Guid.NewGuid(), scope, new AiConsent(at ?? Now.AddDays(-1), null)));

    [Fact]
    public async Task With_consent_the_owners_notes_and_link_labels_reach_the_prompt_and_the_narration_stays_theirs()
    {
        Grant(ConsentScope.Notes);
        Grant(ConsentScope.PersonalLinks);
        _notes.ArtistNotes[B] = "Saw them live in Leiden.";
        _notes.ArtistNotes[Guid.NewGuid()] = "A note on an artist off the route.";
        _marks.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), Me, A, C, "same riff", Now, Now));
        _model.Chunks = [Answer(0, "Beta played bass in Alpha; you saw them live.", Hop0.Id.Value)];

        var events = await Run();

        var start = Assert.IsType<NarrationStarted>(events[0]);
        Assert.True(start.PersonalDataIncluded);
        Assert.Equal(NarrationPrompt.PersonalPathVersion, start.PromptVersion);
        var prompt = _model.LastRequest!.UserPrompt;
        Assert.Contains("\"yourNotes\":[{\"artist\":\"Beta\",\"note\":\"Saw them live in Leiden.\"}]", prompt, StringComparison.Ordinal);
        Assert.Contains("\"yourLinks\":[{\"between\":[\"Alpha\",\"Gamma\"],\"label\":\"same riff\"}]", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("off the route", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(Me.Value.ToString(), prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sub-1", prompt, StringComparison.Ordinal);
        Assert.Equal(NarrationPrompt.PersonalPathSystemPrompt, _model.LastRequest.SystemPrompt);

        Assert.Empty(_shared.Saved);
        var (owner, stored, consentIds) = Assert.Single(_narrations.Saved);
        Assert.Equal(Me, owner);
        Assert.Equal(PathNarrator.PersonalKind, stored.Kind);
        Assert.Equal(_consents.Rows.Select(c => c.Id).Order(), consentIds.Order());

        // The same route again: replayed from the owner's store, no model call.
        _model.Calls = 0;
        var again = await Run();
        Assert.Equal(0, _model.Calls);
        Assert.True(Assert.IsType<NarrationStarted>(again[0]) is { Cached: true, PersonalDataIncluded: true });
    }

    [Fact]
    public async Task Without_consent_the_narration_is_the_public_one_and_goes_to_the_shared_cache()
    {
        _notes.ArtistNotes[B] = "PRIVATE-MARKER";
        _marks.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), Me, A, C, "PRIVATE-LABEL", Now, Now));
        _model.Chunks = [Answer(0, "Beta played bass in Alpha.", Hop0.Id.Value)];

        var events = await Run();

        Assert.False(Assert.IsType<NarrationStarted>(events[0]).PersonalDataIncluded);
        Assert.Equal(GroundingBundleBuilder.ForPath(Path()).Json, ExtractBundle(_model.LastRequest!.UserPrompt));
        Assert.Single(_shared.Saved);
        Assert.Empty(_narrations.Saved);
    }

    [Fact]
    public async Task A_consent_with_nothing_personal_on_the_route_changes_nothing()
    {
        Grant(ConsentScope.Notes);
        _model.Chunks = [Answer(0, "Beta played bass in Alpha.", Hop0.Id.Value)];

        await Run();

        Assert.Equal(NarrationPrompt.PathSystemPrompt, _model.LastRequest!.SystemPrompt);
        Assert.Single(_shared.Saved);
    }

    [Fact]
    public async Task A_revocation_applies_to_the_next_request()
    {
        Grant(ConsentScope.Notes);
        _notes.ArtistNotes[B] = "PRIVATE-MARKER";
        _model.Chunks = [Answer(0, "Beta played bass in Alpha.", Hop0.Id.Value)];
        await Run();
        Assert.Contains("PRIVATE-MARKER", _model.LastRequest!.UserPrompt, StringComparison.Ordinal);

        _consents.Rows[0] = _consents.Rows[0] with { Consent = _consents.Rows[0].Consent with { RevokedAt = Now.AddSeconds(-1) } };
        _narrations.Saved.Clear(); // the store deletes them with the revocation (integration test)
        await Run();

        Assert.DoesNotContain("PRIVATE-MARKER", _model.LastRequest!.UserPrompt, StringComparison.Ordinal);
        Assert.Single(_shared.Saved);
    }

    [Fact]
    public async Task Nothing_personal_is_read_without_an_own_key_an_account_or_a_sign_in()
    {
        Grant(ConsentScope.Notes);
        Grant(ConsentScope.PersonalLinks);

        Assert.Null(await Source().ForPathAsync(Path(), runsOnOwnKey: false, CancellationToken.None));
        Assert.Equal(0, _consents.Reads);

        _accounts.Exists = false;
        Assert.Null(await Source().ForPathAsync(Path(), runsOnOwnKey: true, CancellationToken.None));
        Assert.Equal(0, _consents.Reads);

        _accounts.Exists = true;
        _user.IsAuthenticated = false;
        Assert.Null(await Source().ForPathAsync(Path(), runsOnOwnKey: true, CancellationToken.None));
        Assert.Equal(0, _consents.Reads);
    }

    // D-57: with consent but without a usable key of their own, nothing personal is read and no model is called at all.
    [Theory]
    [InlineData(OwnAiKeyState.NotSet, "no_key")]
    [InlineData(OwnAiKeyState.OtherEndpoint, "key_other_endpoint")]
    public async Task With_consent_but_no_usable_own_key_nothing_personal_is_read_and_nothing_is_sent(OwnAiKeyState state, string code)
    {
        Grant(ConsentScope.Notes);
        _notes.ArtistNotes[B] = "PRIVATE-MARKER";
        _keys.State = state;

        var events = await Run();

        Assert.Equal(code, Assert.IsType<NarrationFailed>(Assert.Single(events)).Code);
        Assert.Equal(0, _model.Calls);
        Assert.Equal(0, _consents.Reads);
    }

    [Fact]
    public async Task A_personal_narration_goes_out_on_the_owners_own_key()
    {
        Grant(ConsentScope.Notes);
        _notes.ArtistNotes[B] = "Saw them live in Leiden.";
        _model.Chunks = [Answer(0, "Beta played bass in Alpha.", Hop0.Id.Value)];

        await Run();

        Assert.Contains("Leiden", _model.LastRequest!.UserPrompt, StringComparison.Ordinal);
        Assert.Equal(CallerKeys.OwnKey, _model.LastRequest.Key.Reveal());
    }

    /// <summary>
    /// ADR 0011 §9 property: over many generated combinations of sign-in, own key, per-scope consent (none, active, revoked, future) and
    /// personal content carrying unique markers, a marker reaches the bundle exactly when its scope is allowed — never otherwise.
    /// </summary>
    [Fact]
    public async Task Property_a_personal_marker_reaches_the_bundle_only_when_its_scope_is_allowed()
    {
        var random = new Random(20261206);
        for (var i = 0; i < 300; i++)
        {
            var signedIn = random.Next(4) > 0;
            var ownKey = random.Next(4) > 0;
            var states = new[] { random.Next(4), random.Next(4) }; // per scope: 0 none, 1 active, 2 revoked, 3 granted in the future
            _user.IsAuthenticated = signedIn;
            _consents.Rows.Clear();
            foreach (var (scope, state) in new[] { (ConsentScope.Notes, states[0]), (ConsentScope.PersonalLinks, states[1]) })
            {
                if (state == 0) continue;
                _consents.Rows.Add(new ScopedConsent(Guid.NewGuid(), scope, state switch
                {
                    1 => new AiConsent(Now.AddHours(-random.Next(1, 1000)), null),
                    2 => new AiConsent(Now.AddDays(-2), Now.AddSeconds(-random.Next(0, 1000))),
                    _ => new AiConsent(Now.AddSeconds(random.Next(1, 1000)), null),
                }));
            }

            var noteMarker = $"NOTE-{i}-{random.Next():x}";
            var linkMarker = $"LINK-{i}-{random.Next():x}";
            _notes.ArtistNotes.Clear();
            _notes.ArtistNotes[new[] { A, B, C }[random.Next(3)]] = "before " + noteMarker + " after";
            _marks.Links.Clear();
            _marks.Links.Add(new PersonalLinkRecord(Guid.NewGuid(), Me, A, C, linkMarker, Now, Now));

            var data = await Source().ForPathAsync(Path(), ownKey, CancellationToken.None);
            var json = GroundingBundleBuilder.ForPath(Path(), data).Json;

            Assert.Equal(signedIn && ownKey && states[0] == 1, json.Contains(noteMarker, StringComparison.Ordinal));
            Assert.Equal(signedIn && ownKey && states[1] == 1, json.Contains(linkMarker, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_long_note_is_cut_on_a_character_boundary()
    {
        var note = new string('a', GroundingBundleBuilder.MaxNoteCharacters - 1) + "😀" + "tail";
        var data = new PersonalPromptData(Me, [new PersonalNoteInput(B, note)], [], [Guid.NewGuid()]);

        var json = GroundingBundleBuilder.ForPath(Path(), data).Json;

        using var document = System.Text.Json.JsonDocument.Parse(json);
        var cut = document.RootElement.GetProperty("yourNotes")[0].GetProperty("note").GetString();
        Assert.Equal(new string('a', GroundingBundleBuilder.MaxNoteCharacters - 1) + " […]", cut);
        Assert.Equal(GroundingBundleBuilder.ForPath(Path()).Json, GroundingBundleBuilder.ForPath(Path(), new PersonalPromptData(Me, [], [], [])).Json);
    }

    private static string ExtractBundle(string userPrompt)
    {
        var start = userPrompt.IndexOf("<route>\n", StringComparison.Ordinal) + "<route>\n".Length;
        return userPrompt[start..userPrompt.IndexOf("\n</route>", StringComparison.Ordinal)];
    }

    private static string Answer(int hop, string text, Guid evidence) =>
        $$"""{"schemaVersion":"1.0","segments":[{"hopIndex":{{hop}},"text":"{{text}}","evidenceRelationIds":["{{evidence}}"]}]}""";

    private sealed class Model : ILanguageModel
    {
        public IReadOnlyList<string> Chunks { get; set; } = [];
        public int Calls { get; set; }
        public LanguageModelRequest? LastRequest { get; private set; }

        public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = request;
            await Task.Yield();
            foreach (var text in Chunks) yield return new ModelText(text);
            yield return new ModelUsage(1000, 200);
        }
    }

    private sealed class SharedStore : INarrationStore
    {
        public List<StoredNarration> Saved { get; } = [];

        public Task<StoredNarration?> FindAsync(NarrationCacheKey key, CancellationToken cancellationToken) =>
            Task.FromResult(Saved.FirstOrDefault(n => n.Key == key));

        public Task SaveAsync(StoredNarration narration, CancellationToken cancellationToken)
        {
            Saved.Add(narration);
            return Task.CompletedTask;
        }
    }

    private sealed class Narrations : IPersonalNarrationStore
    {
        public List<(UserId Owner, StoredNarration Narration, IReadOnlyList<Guid> ConsentIds)> Saved { get; } = [];

        public Task<StoredNarration?> FindAsync(UserId owner, NarrationCacheKey key, CancellationToken cancellationToken) =>
            Task.FromResult(Saved.Where(s => s.Owner == owner && s.Narration.Key == key).Select(s => s.Narration).FirstOrDefault());

        public Task SaveAsync(UserId owner, StoredNarration narration, IReadOnlyList<Guid> consentIds, CancellationToken cancellationToken)
        {
            Saved.Add((owner, narration, consentIds));
            return Task.CompletedTask;
        }
    }

    private sealed class Consents : IPersonalConsentStore
    {
        public List<ScopedConsent> Rows { get; } = [];
        public int Reads { get; private set; }

        public Task<IReadOnlyList<ScopedConsent>> GetAsync(UserId owner, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<ScopedConsent>>([.. Rows]);
        }

        public Task<ScopedConsent> GrantAsync(UserId owner, ConsentScope scope, Guid newId, DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> RevokeAsync(UserId owner, ConsentScope scope, DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Accounts : IPersonalAccountStore
    {
        public bool Exists { get; set; } = true;

        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken) =>
            Task.FromResult(Exists ? new User(Me, identity, Now) : null);

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A narration never creates an account.");
    }

    private sealed class CurrentUser : ICurrentUser
    {
        public bool IsAuthenticated { get; set; }
        public string? Subject { get; set; }
        public string? Issuer { get; set; }
        public string? Name { get; set; }
        public bool IsAdministrator { get; set; }
    }

    private sealed class Ledger : IAiUsageLedger
    {
        public Task<CallDecision> TryReserveAsync(UsageReservation reservation, Func<UsageSnapshot, CallDecision> decide, CancellationToken cancellationToken) =>
            Task.FromResult(decide(new UsageSnapshot(0, 0m)));

        public Task SettleAsync(Guid requestId, ModelUsage usage, decimal costEur, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ReleaseAsync(Guid requestId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<UsageSummary> GetUsageAsync(string bucket, DateOnly day, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Settings(AdminSettings current) : IAdminStore
    {
        public Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<StoredSettings?>(new StoredSettings(current, 1, new Actor("a", null), DateTimeOffset.UnixEpoch));

        public Task<int?> SaveSettingsAsync(AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids(Func<Guid> next) : IIdGenerator
    {
        public Guid NewId() => next();
    }
}
