using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Paths;
using static Sonstellation.Application.Tests.NarrationTestData;

namespace Sonstellation.Application.Tests;

// FR-052 / ADR 0007: cache first, then the limits, then only grounded segments; the ledger always ends settled or released.
public sealed class PathNarratorTests
{
    private readonly Model _model = new();
    private readonly NarrationStore _store = new();
    private readonly Ledger _ledger = new();
    private readonly Settings _settings = new();
    private readonly CallerKeys _keys = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
    private int _nextId;

    private PathNarrator Narrator() =>
        new(_model, _store, _ledger, _settings, _keys, new Ids(() => new Guid(++_nextId, 0, 0, new byte[8])), _time, NullLogger<PathNarrator>.Instance);

    private static string Segment(int? hop, string text, params Guid[] ids) =>
        $$"""{"hopIndex":{{(hop is null ? "null" : hop.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))}},"text":"{{text}}","evidenceRelationIds":[{{string.Join(",", ids.Select(i => $"\"{i}\""))}}]}""";

    private static string Answer(params string[] segments) => $$"""{"schemaVersion":"1.0","segments":[{{string.Join(",", segments)}}]}""";

    private async Task<List<NarrationEvent>> Run(PathResult? path = null, string? bucket = "user:1")
    {
        var events = new List<NarrationEvent>();
        var caller = bucket is null ? null : new NarrationCaller(bucket);
        await foreach (var e in Narrator().NarrateAsync(path ?? Path(), caller, CancellationToken.None)) events.Add(e);
        return events;
    }

    // D-57: the core rule at the narrator. A model is called with the asker's own key and with nothing else.
    [Fact]
    public async Task The_model_is_called_with_the_callers_own_key_for_the_endpoint_in_use()
    {
        _settings.Current = AdminSettings.Defaults with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };
        _model.Chunks = [Answer(Segment(0, "Once.", Hop0.Id.Value))];
        await Run();

        Assert.Equal(CallerKeys.OwnKey, _model.LastRequest!.Key.Reveal());
        Assert.All(_keys.Asked, b => Assert.Equal(new Sonstellation.Domain.Personal.AiKeyBinding("openai-compatible", "http://localhost:11434/v1"), b));
        Assert.Equal(1, _keys.Reveals);
    }

    [Theory]
    [InlineData(Sonstellation.Domain.Personal.OwnAiKeyState.NotSet, "no_key")]
    [InlineData(Sonstellation.Domain.Personal.OwnAiKeyState.OtherEndpoint, "key_other_endpoint")]
    public async Task Without_a_usable_own_key_no_model_is_called_nothing_is_reserved_and_no_key_is_read(
        Sonstellation.Domain.Personal.OwnAiKeyState state, string code)
    {
        _keys.State = state;
        var failed = Assert.IsType<NarrationFailed>(Assert.Single(await Run()));

        Assert.Equal(code, failed.Code);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_ledger.Rows);
        Assert.Equal(0, _keys.Reveals);
    }

    [Fact]
    public async Task An_anonymous_caller_gets_no_model_call_and_the_key_port_is_not_even_asked()
    {
        var failed = Assert.IsType<NarrationFailed>(Assert.Single(await Run(bucket: null)));

        Assert.Equal("sign_in_required", failed.Code);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_ledger.Rows);
        Assert.Empty(_keys.Asked);
        Assert.Equal(0, _keys.Reveals);
    }

    [Fact]
    public async Task A_caller_the_key_port_does_not_know_is_treated_as_not_signed_in()
    {
        _keys.State = null;
        Assert.Equal("sign_in_required", Assert.IsType<NarrationFailed>(Assert.Single(await Run())).Code);
        Assert.Equal(0, _model.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("user:2")]
    public async Task A_stored_story_is_shown_to_anyone_also_without_a_key(string? bucket)
    {
        _model.Chunks = [Answer(Segment(0, "Once.", Hop0.Id.Value))];
        var first = await Run();
        _model.Calls = 0;
        _keys.State = Sonstellation.Domain.Personal.OwnAiKeyState.NotSet;
        var reveals = _keys.Reveals;
        var second = await Run(bucket: bucket);

        Assert.True(Assert.IsType<NarrationStarted>(second[0]).Cached);
        Assert.Equal(first.Skip(1), second.Skip(1));
        Assert.Equal(0, _model.Calls);
        Assert.Single(_ledger.Rows);
        Assert.Equal(reveals, _keys.Reveals);
    }

    [Fact]
    public async Task A_key_removed_between_the_check_and_the_call_releases_the_reservation_and_calls_nothing()
    {
        _keys.Key = null;
        var failed = Assert.IsType<NarrationFailed>(Assert.Single(await Run()));

        Assert.Equal("no_key", failed.Code);
        Assert.Equal(0, _model.Calls);
        Assert.Equal("released", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task A_key_the_provider_refuses_says_so_costs_nothing_and_still_counts_as_a_call_today()
    {
        _model.FailWith = new LanguageModelException(LanguageModelFailure.KeyRefused, "refused");
        var events = await Run();

        var failed = Assert.IsType<NarrationFailed>(events[^1]);
        Assert.Equal("key_refused", failed.Code);
        Assert.DoesNotContain(CallerKeys.OwnKey, failed.Detail, StringComparison.Ordinal);
        Assert.Equal(("settled", 0m), (Assert.Single(_ledger.Rows.Values).Status, Assert.Single(_ledger.Rows.Values).Cost));
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task The_cap_is_the_callers_own()
    {
        _keys.Cap = 0.01m;
        Assert.Equal("cap_reached", Assert.IsType<NarrationFailed>(Assert.Single(await Run())).Code);
        Assert.Equal(0, _model.Calls);
        Assert.Equal(0, _keys.Reveals);
    }

    [Fact]
    public async Task Grounded_segments_are_streamed_ungrounded_ones_dropped_and_the_result_stored_and_settled()
    {
        _model.Chunks = [Answer(Segment(0, "Beta played bass in Alpha.", Hop0.Id.Value), Segment(1, "Invented.", Guid.NewGuid()),
            Segment(1, "Gamma is inferred.", Hop1.Id.Value))];
        var events = await Run();

        var start = Assert.IsType<NarrationStarted>(events[0]);
        Assert.False(start.Cached);
        Assert.Equal(("claude-sonnet-5-5", "narration-v2", "mb-1"), (start.Model, start.PromptVersion, start.DataVersion));
        var segments = events.OfType<NarrationSegmentEmitted>().ToList();
        Assert.Equal([0, 1], segments.Select(s => s.Index));
        Assert.Equal("Gamma is inferred.", segments[1].Segment.Text);
        Assert.Equal(new NarrationEnded(2, 1, 1.0), events[^1]);

        var stored = Assert.Single(_store.Saved);
        Assert.Equal((start.NarrationId, 2, 1, 1200L, 300L), (stored.Id, stored.Segments.Count, stored.SegmentsDropped, stored.InputTokens, stored.OutputTokens));
        Assert.Equal(GroundingBundleBuilder.ForPath(Path()).InputHash, stored.InputHash);

        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", 0.0054m), (row.Status, row.Cost));
        Assert.Equal(("user:1", new DateOnly(2026, 12, 5), "path", "claude-sonnet-5-5"), (row.Reservation.Bucket, row.Reservation.Day, row.Reservation.Kind,
            row.Reservation.Model));
        Assert.True(row.Reservation.ReservedEur > 0.04m, "the reservation covers the maximum output");
        Assert.Contains("single short sentence", _model.LastRequest!.SystemPrompt, StringComparison.Ordinal);
        Assert.Equal(NarrationPrompt.MaxOutputTokens, _model.LastRequest.MaxOutputTokens);
    }

    [Fact]
    public async Task A_stored_narration_is_replayed_without_a_model_call_or_quota()
    {
        _model.Chunks = [Answer(Segment(0, "Once.", Hop0.Id.Value))];
        var first = await Run();
        _model.Calls = 0;
        var second = await Run(bucket: "user:2");

        Assert.Equal(0, _model.Calls);
        Assert.Single(_ledger.Rows);
        var start = Assert.IsType<NarrationStarted>(second[0]);
        Assert.True(start.Cached);
        Assert.Equal(((NarrationStarted)first[0]).NarrationId, start.NarrationId);
        Assert.Equal(first.Skip(1), second.Skip(1));
    }

    [Fact]
    public async Task The_cache_key_follows_the_model_setting()
    {
        _model.Chunks = [Answer(Segment(0, "Once.", Hop0.Id.Value))];
        await Run();
        _settings.Current = AdminSettings.Defaults with { NarrationModel = "claude-haiku-5-5" };
        await Run();
        Assert.Equal(2, _model.Calls);
        Assert.Equal(2, _store.Saved.Count);
    }

    [Theory]
    [InlineData(CallDecision.QuotaReached, "quota_exceeded")]
    [InlineData(CallDecision.CapReached, "cap_reached")]
    [InlineData(CallDecision.PriceUnknown, "price_unknown")]
    public async Task A_refused_call_never_reaches_the_model(CallDecision decision, string code)
    {
        _ledger.Force = decision;
        var events = await Run();
        Assert.Equal(code, Assert.IsType<NarrationFailed>(Assert.Single(events)).Code);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_ledger.Rows);
    }

    [Fact]
    public async Task A_model_without_a_price_is_never_called()
    {
        _settings.Current = AdminSettings.Defaults with { NarrationModel = "unpriced-model" };
        var failed = Assert.IsType<NarrationFailed>(Assert.Single(await Run()));
        Assert.Equal("price_unknown", failed.Code);
        Assert.Contains("No price", failed.Detail, StringComparison.Ordinal);
        Assert.Equal(0, _model.Calls);
    }

    [Fact]
    public async Task The_policy_sees_the_settings_quota_and_cap()
    {
        _settings.Current = AdminSettings.Defaults with { NarrationsPerUserPerDay = 3 };
        _keys.Cap = 1m;
        _ledger.Usage = new UsageSnapshot(3, 0m);
        Assert.Equal("quota_exceeded", Assert.IsType<NarrationFailed>(Assert.Single(await Run())).Code);
        _ledger.Usage = new UsageSnapshot(0, 0.99m);
        Assert.Equal("cap_reached", Assert.IsType<NarrationFailed>(Assert.Single(await Run())).Code);
    }

    [Fact]
    public async Task An_unreachable_provider_is_billed_its_estimated_input_and_stores_nothing()
    {
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Unavailable, "down");
        var events = await Run();
        Assert.IsType<NarrationStarted>(events[0]);
        Assert.Equal("provider_unavailable", Assert.IsType<NarrationFailed>(events[^1]).Code);
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal("settled", row.Status);
        Assert.True(row.Cost > 0m && row.Cost < row.Reservation.ReservedEur);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task A_call_that_never_left_releases_the_reservation()
    {
        _model.FailWith = new LanguageModelException(LanguageModelFailure.NotConfigured, "no key");
        var events = await Run();
        Assert.Equal("provider_unavailable", Assert.IsType<NarrationFailed>(events[^1]).Code);
        Assert.Equal("released", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task A_stalled_stream_ends_at_the_deadline_as_unavailable()
    {
        _model.Stall = true;
        var run = Run();
        while (_model.Calls == 0) await Task.Yield();
        await Task.Delay(50);
        _time.Advance(PathNarrator.CallDeadline);
        var events = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("provider_unavailable", Assert.IsType<NarrationFailed>(events[^1]).Code);
        Assert.Equal("settled", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task Input_usage_reported_early_is_billed_when_the_answer_breaks_off()
    {
        _model.Chunks = [];
        _model.EarlyUsage = new ModelUsage(5000, 0);
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Unavailable, "reset");
        await Run();
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal("settled", row.Status);
        Assert.Equal(0.01m, row.Cost);
    }

    [Fact]
    public async Task A_partial_count_after_text_never_bills_less_than_the_reservation()
    {
        _model.EarlyUsage = new ModelUsage(1200, 0);
        _model.Chunks = [Answer(Segment(0, "One.", Hop0.Id.Value), Segment(1, "Two.", Hop1.Id.Value))];
        await foreach (var e in Narrator().NarrateAsync(Path(), new NarrationCaller("anon:x"), CancellationToken.None))
        {
            if (e is NarrationSegmentEmitted) break;
        }

        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", row.Reservation.ReservedEur), (row.Status, row.Cost));
    }

    [Fact]
    public async Task An_incomplete_answer_without_a_final_count_bills_the_reservation()
    {
        _model.EarlyUsage = new ModelUsage(1200, 0);
        _model.Chunks = [Answer(Segment(0, "Shown.", Hop0.Id.Value))[..^2]];
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Incomplete, "cut off");
        await Run();
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", row.Reservation.ReservedEur), (row.Status, row.Cost));
    }

    [Fact]
    public async Task A_partial_count_above_the_floor_is_billed_as_reported()
    {
        _model.Chunks = [];
        _model.EarlyUsage = new ModelUsage(1_000_000, 0);
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Unavailable, "reset");
        await Run();
        Assert.Equal(2m, Assert.Single(_ledger.Rows.Values).Cost);
    }

    [Fact]
    public async Task An_incomplete_answer_keeps_what_was_shown_is_billed_and_is_not_cached()
    {
        _model.Chunks = [Answer(Segment(0, "Shown.", Hop0.Id.Value))[..^2]];
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Incomplete, "max_tokens") { UsageSoFar = new ModelUsage(1000, 4096) };
        var events = await Run();
        Assert.Single(events.OfType<NarrationSegmentEmitted>());
        Assert.Equal("validation_failed", Assert.IsType<NarrationFailed>(events[^1]).Code);
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", 0.043m), (row.Status, row.Cost));
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task Text_without_reported_usage_is_billed_at_the_reservation()
    {
        _model.Chunks = [Answer(Segment(0, "Shown.", Hop0.Id.Value))];
        _model.Usage = null;
        await Run();
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", row.Reservation.ReservedEur), (row.Status, row.Cost));
    }

    [Fact]
    public async Task An_answer_with_nothing_grounded_is_a_validation_failure_and_not_cached()
    {
        _model.Chunks = [Answer(Segment(0, "See https://x.org", Hop0.Id.Value), Segment(7, "Wrong hop.", Hop0.Id.Value))];
        var events = await Run();
        Assert.Empty(events.OfType<NarrationSegmentEmitted>());
        Assert.Equal("validation_failed", Assert.IsType<NarrationFailed>(events[^1]).Code);
        Assert.Empty(_store.Saved);
        Assert.Equal("settled", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task A_client_that_goes_away_mid_stream_still_settles_the_call()
    {
        _model.Chunks = [Answer(Segment(0, "One.", Hop0.Id.Value), Segment(1, "Two.", Hop1.Id.Value))];
        await foreach (var e in Narrator().NarrateAsync(Path(), new NarrationCaller("anon:x"), CancellationToken.None))
        {
            if (e is NarrationSegmentEmitted) break;
        }

        Assert.Equal("settled", Assert.Single(_ledger.Rows.Values).Status);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task A_client_that_goes_away_right_after_start_still_pays_the_estimated_input()
    {
        await foreach (var e in Narrator().NarrateAsync(Path(), new NarrationCaller("anon:x"), CancellationToken.None))
        {
            Assert.IsType<NarrationStarted>(e);
            break;
        }

        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal("settled", row.Status);
        Assert.True(row.Cost > 0m);
    }

    [Fact]
    public async Task Only_a_found_path_is_narrated()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () => await Run(Path() with { Outcome = PathOutcome.NoPath }));
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
        {
            await foreach (var _ in Narrator().NarrateAsync(null!, new NarrationCaller("x"), CancellationToken.None)) { }
        });
    }

    [Fact]
    public void Coverage_and_estimate_are_deterministic()
    {
        Assert.Equal(0.5, PathNarrator.Coverage([new(0, "a", [Hop0.Id]), new(0, "b", [Hop0.Id]), new(null, "c", [Hop0.Id])], 2));
        Assert.Equal(0, PathNarrator.Coverage([], 0));
        Assert.Equal(1 + 64, PathNarrator.EstimateInputTokens("ab", "c"));
        Assert.Equal(((6 + 2) / 2) + 64, PathNarrator.EstimateInputTokens("東京", "ab"));
        Assert.Throws<ArgumentNullException>(() => PathNarrator.Coverage(null!, 1));
        Assert.Throws<ArgumentNullException>(() => PathNarrator.EstimateInputTokens(null!, ""));
        Assert.Throws<ArgumentNullException>(() => PathNarrator.EstimateInputTokens("", null!));
    }

    private sealed class Model : ILanguageModel
    {
        public IReadOnlyList<string> Chunks { get; set; } = [];
        public ModelUsage? Usage { get; set; } = new(1200, 300);
        public LanguageModelException? FailWith { get; set; }
        public ModelUsage? EarlyUsage { get; set; }
        public bool Stall { get; set; }
        private int _calls;

        public int Calls { get => Volatile.Read(ref _calls); set => _calls = value; }
        public LanguageModelRequest? LastRequest { get; private set; }

        public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            LastRequest = request;
            await Task.Yield();
            if (EarlyUsage is not null) yield return EarlyUsage;
            if (Stall) await Task.Delay(Timeout.Infinite, cancellationToken);
            foreach (var text in Chunks)
            {
                // Split into small pieces, like a real stream.
                for (var i = 0; i < text.Length; i += 7) yield return new ModelText(text.Substring(i, Math.Min(7, text.Length - i)));
            }

            if (FailWith is not null) throw FailWith;
            if (Usage is not null) yield return Usage;
        }
    }

    private sealed class NarrationStore : INarrationStore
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

    private sealed class Ledger : IAiUsageLedger
    {
        public Dictionary<Guid, (UsageReservation Reservation, string Status, decimal? Cost)> Rows { get; } = [];
        public UsageSnapshot Usage { get; set; } = new(0, 0m);
        public CallDecision? Force { get; set; }

        public Task<CallDecision> TryReserveAsync(UsageReservation reservation, Func<UsageSnapshot, CallDecision> decide, CancellationToken cancellationToken)
        {
            var decision = Force ?? decide(Usage);
            if (decision == CallDecision.Allowed) Rows[reservation.RequestId] = (reservation, "reserved", null);
            return Task.FromResult(decision);
        }

        public Task SettleAsync(Guid requestId, ModelUsage usage, decimal costEur, CancellationToken cancellationToken)
        {
            Rows[requestId] = (Rows[requestId].Reservation, "settled", costEur);
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid requestId, CancellationToken cancellationToken)
        {
            Rows[requestId] = (Rows[requestId].Reservation, "released", null);
            return Task.CompletedTask;
        }

        public Task<UsageSummary> GetUsageAsync(string bucket, DateOnly day, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Settings : IAdminStore
    {
        public AdminSettings? Current { get; set; }

        public Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Current is null ? null : new StoredSettings(Current, 1, new Actor("a", null), DateTimeOffset.UnixEpoch));

        public Task<int?> SaveSettingsAsync(AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Ids(Func<Guid> next) : IIdGenerator
    {
        public Guid NewId() => next();
    }
}
