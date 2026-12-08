using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;
using Sonstellation.Application.Query;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Query;

namespace Sonstellation.Application.Tests;

/// <summary>FR-080 / AI-04 / NFR-08: a question through the model, the checks and the executor; edited queries without a model; the ledger.</summary>
public sealed class QueryServiceTests
{
    private const string GroupsFromGb = """{"schemaVersion":"1.0","find":"artist","where":{"all":[{"field":"kind","op":"eq","value":"group"},{"field":"country","op":"eq","value":"GB"}]},"limit":80}""";
    private static readonly NarrationCaller Caller = new("user:someone");
    private readonly Model _model = new();
    private readonly Executor _executor = new();
    private readonly Ledger _ledger = new();
    private readonly Settings _settings = new();
    private readonly CallerKeys _keys = new();

    private QueryService Service() => new(_model, _executor, _ledger, _settings, _keys, new Ids(), TimeProvider.System, NullLogger<QueryService>.Instance);

    // D-57: the core rule at the query service. A question is read by a model on the asker's own key, or not at all.
    [Fact]
    public async Task The_model_is_called_with_the_callers_own_key()
    {
        _model.Text = Wrap("query", GroupsFromGb);
        await Service().AskAsync("British bands", Caller, default);
        Assert.Equal(CallerKeys.OwnKey, _model.LastRequest!.Key.Reveal());
        Assert.All(_keys.Asked, b => Assert.Equal(AdminSettings.Defaults.KeyBinding, b));
    }

    [Theory]
    [InlineData(Sonstellation.Domain.Personal.OwnAiKeyState.NotSet, QueryAnswerOutcome.NoKey)]
    [InlineData(Sonstellation.Domain.Personal.OwnAiKeyState.OtherEndpoint, QueryAnswerOutcome.KeyOtherEndpoint)]
    public async Task Without_a_usable_own_key_no_model_is_called_nothing_is_reserved_and_no_key_is_read(
        Sonstellation.Domain.Personal.OwnAiKeyState state, QueryAnswerOutcome outcome)
    {
        _keys.State = state;
        var answer = await Service().AskAsync("x", Caller, default);
        Assert.Equal(outcome, answer.Outcome);
        Assert.Equal((0, 0, 0), (_model.Calls, _executor.Runs, _keys.Reveals));
        Assert.Empty(_ledger.Rows);
    }

    [Fact]
    public async Task An_anonymous_question_calls_no_model_and_the_key_port_is_not_even_asked()
    {
        var answer = await Service().AskAsync("x", null, default);
        Assert.Equal(QueryAnswerOutcome.SignInRequired, answer.Outcome);
        Assert.Equal((0, 0, 0), (_model.Calls, _executor.Runs, _keys.Reveals));
        Assert.Empty(_keys.Asked);
        Assert.Empty(_ledger.Rows);

        _keys.State = null;
        Assert.Equal(QueryAnswerOutcome.SignInRequired, (await Service().AskAsync("x", Caller, default)).Outcome);
    }

    [Fact]
    public async Task A_key_removed_between_the_check_and_the_call_releases_the_reservation()
    {
        _keys.Key = null;
        Assert.Equal(QueryAnswerOutcome.NoKey, (await Service().AskAsync("x", Caller, default)).Outcome);
        Assert.Equal(0, _model.Calls);
        Assert.Equal("released", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task A_key_the_provider_refuses_says_so_and_costs_nothing()
    {
        _model.FailWith = new LanguageModelException(LanguageModelFailure.KeyRefused, "refused");
        Assert.Equal(QueryAnswerOutcome.KeyRefused, (await Service().AskAsync("x", Caller, default)).Outcome);
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal(("settled", 0m), (row.Status, row.Cost));
        Assert.Equal(0, _executor.Runs);
    }

    [Fact]
    public async Task The_cap_is_the_callers_own()
    {
        _keys.Cap = 0m;
        Assert.Equal(QueryAnswerOutcome.CapReached, (await Service().AskAsync("x", Caller, default)).Outcome);
        Assert.Equal((0, 0), (_model.Calls, _keys.Reveals));
    }

    private static string Wrap(string outcome, string? query) =>
        $$"""{"outcome":"{{outcome}}","query":{{query ?? "null"}},"reason":null}""";

    [Fact]
    public async Task A_question_becomes_a_checked_query_that_runs_capped_and_is_billed()
    {
        _model.Text = Wrap("query", GroupsFromGb);
        var answer = await Service().AskAsync("  British bands  ", Caller, default);
        Assert.Equal(QueryAnswerOutcome.Found, answer.Outcome);
        Assert.Equal(50, _executor.LastCap);
        Assert.Equal(["Kyuss"], answer.Results.Select(a => a.Name));
        Assert.Equal((AdminSettings.Defaults.QueryModel, QueryPrompt.Version, "test-v1"), (answer.Model, answer.PromptVersion, answer.DataVersion));
        Assert.Equal(QueryWriter.Write(QueryReader.Read(GroupsFromGb).Query!), answer.QueryJson);
        Assert.Contains("<question>\nBritish bands\n</question>", _model.LastRequest!.UserPrompt, StringComparison.Ordinal);
        Assert.Equal((QueryPrompt.SystemPrompt, QueryPrompt.OutputSchema, AdminSettings.Defaults.QueryModel), (_model.LastRequest.SystemPrompt, _model.LastRequest.JsonSchema, _model.LastRequest.Model));
        var row = Assert.Single(_ledger.Rows.Values);
        Assert.Equal((QueryService.Kind, "user:someone", "settled"), (row.Reservation.Kind, row.Reservation.Bucket, row.Status));
        Assert.True(row.Cost > 0);
    }

    [Fact]
    public async Task A_limit_below_the_cap_is_kept()
    {
        _model.Text = Wrap("query", GroupsFromGb.Replace("\"limit\":80", "\"limit\":7", StringComparison.Ordinal));
        await Service().AskAsync("x", Caller, default);
        Assert.Equal(7, _executor.LastCap);
    }

    [Fact]
    public async Task The_quota_of_questions_is_its_own()
    {
        _settings.Current = AdminSettings.Defaults with { QueriesPerUserPerDay = 3, NarrationsPerUserPerDay = 100 };
        _ledger.Usage = new UsageSnapshot(3, 0m);
        var answer = await Service().AskAsync("x", Caller, default);
        Assert.Equal(QueryAnswerOutcome.QuotaReached, answer.Outcome);
        Assert.Equal(0, _model.Calls);
        _ledger.Force = CallDecision.CapReached;
        Assert.Equal(QueryAnswerOutcome.CapReached, (await Service().AskAsync("x", Caller, default)).Outcome);
        _ledger.Force = CallDecision.PriceUnknown;
        Assert.Equal(QueryAnswerOutcome.PriceUnknown, (await Service().AskAsync("x", Caller, default)).Outcome);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_ledger.Rows);
    }

    [Fact]
    public async Task What_the_model_cannot_express_or_gets_wrong_never_runs()
    {
        _model.Text = Wrap("cannot_express", null);
        var cannot = await Service().AskAsync("best selling album of 1977", Caller, default);
        Assert.Equal(QueryAnswerOutcome.CannotExpress, cannot.Outcome);
        Assert.Null(cannot.QueryJson);

        _model.Text = Wrap("query", """{"schemaVersion":"1.0","find":"artist","where":{"field":"name","op":"eq","value":"x"},"sql":"DROP TABLE"}""");
        var extra = await Service().AskAsync("x", Caller, default);
        Assert.Equal(QueryAnswerOutcome.Invalid, extra.Outcome);
        Assert.Contains("$: unknown property \"sql\"", extra.Errors);

        _model.Text = Wrap("query", """{"schemaVersion":"1.0","find":"artist","where":{"field":"label","op":"eq","value":"Factory"}}""");
        var label = await Service().AskAsync("x", Caller, default);
        Assert.Equal(QueryAnswerOutcome.Invalid, label.Outcome);
        Assert.Equal(["where: label has no data yet"], label.Errors);
        Assert.NotNull(label.QueryJson);

        foreach (var text in new[] { "not json", "[]", Wrap("query", null), Wrap("maybe", GroupsFromGb), """{"outcome":5}""" })
        {
            _model.Text = text;
            var answer = await Service().AskAsync("x", Caller, default);
            Assert.Equal(QueryAnswerOutcome.Invalid, answer.Outcome);
            Assert.Equal(["$: the model's answer was not a query"], answer.Errors);
        }

        Assert.Equal(0, _executor.Runs);
    }

    [Fact]
    public async Task A_failed_call_is_unavailable_and_billed_or_released_by_what_reached_the_provider()
    {
        _model.FailWith = new LanguageModelException(LanguageModelFailure.NotConfigured, "no key");
        Assert.Equal(QueryAnswerOutcome.ProviderUnavailable, (await Service().AskAsync("x", Caller, default)).Outcome);
        Assert.Equal("released", Assert.Single(_ledger.Rows.Values).Status);

        _ledger.Rows.Clear();
        _model.FailWith = new LanguageModelException(LanguageModelFailure.Incomplete, "refused") { UsageSoFar = new ModelUsage(900, 20) };
        Assert.Equal(QueryAnswerOutcome.ProviderUnavailable, (await Service().AskAsync("x", Caller, default)).Outcome);
        var settled = Assert.Single(_ledger.Rows.Values);
        Assert.Equal("settled", settled.Status);
        Assert.Equal(AdminSettings.Defaults.PriceFor(AdminSettings.Defaults.QueryModel)!.Cost(900, 20), settled.Cost);
        Assert.Equal(0, _executor.Runs);
    }

    [Fact]
    public async Task A_stalled_provider_times_out()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        _model.Stall = true;
        var service = new QueryService(_model, _executor, _ledger, _settings, _keys, new Ids(), time, NullLogger<QueryService>.Instance);
        var pending = service.AskAsync("x", Caller, default);
        while (_model.Calls == 0) await Task.Delay(5);
        time.Advance(QueryService.CallDeadline);
        Assert.Equal(QueryAnswerOutcome.ProviderUnavailable, (await pending).Outcome);
        Assert.Equal("settled", Assert.Single(_ledger.Rows.Values).Status);
    }

    [Fact]
    public async Task An_edited_query_runs_without_the_model_and_a_bad_one_does_not_run()
    {
        var answer = await Service().RunAsync(GroupsFromGb, default);
        Assert.Equal(QueryAnswerOutcome.Found, answer.Outcome);
        Assert.Null(answer.Model);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_ledger.Rows);

        Assert.Equal(QueryAnswerOutcome.Invalid, (await Service().RunAsync("{}", default)).Outcome);
        _executor.TimeOut = true;
        var slow = await Service().RunAsync(GroupsFromGb, default);
        Assert.Equal((QueryAnswerOutcome.TimedOut, 0), (slow.Outcome, slow.Results.Count));
        Assert.NotNull(slow.QueryJson);
        _executor.TimeOut = false;
        _executor.Busy = true;
        var busy = await Service().RunAsync(GroupsFromGb, default);
        Assert.Equal((QueryAnswerOutcome.Busy, 0), (busy.Outcome, busy.Results.Count));
        Assert.Equal(3, _executor.Runs);
    }

    [Fact]
    public async Task Questions_are_checked_before_anything_happens()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service().AskAsync(" ", Caller, default));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().AskAsync(new string('x', QueryPrompt.MaxQuestionLength + 1), Caller, default));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Service().RunAsync(null!, default));
        Assert.Equal(0, _model.Calls);
        Assert.Throws<ArgumentNullException>(() => QueryService.Unwrap(null!));
        Assert.Throws<ArgumentNullException>(() => QueryPrompt.UserPrompt(null!));
    }

    [Fact]
    public void The_model_schema_has_no_cycle_and_nothing_structured_outputs_refuse()
    {
        using var schema = JsonDocument.Parse(QueryPrompt.OutputSchema);
        var defs = schema.RootElement.GetProperty("$defs").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
        Assert.Equal(1 + ((QueryPrompt.RelationLevels + 1) * (QueryPrompt.BooleanLevels + 1)), defs.Count);

        // Depth-first over the $ref graph: a definition never reaches itself.
        var refs = defs.ToDictionary(d => d.Key, d => System.Text.RegularExpressions.Regex.Matches(d.Value, "#/\\$defs/([a-z0-9_]+)").Select(m => m.Groups[1].Value).ToList());
        bool Reaches(string from, string target, HashSet<string> seen) =>
            refs[from].Any(r => r == target || (seen.Add(r) && Reaches(r, target, seen)));
        Assert.All(defs.Keys, k => Assert.False(Reaches(k, k, []), k));

        foreach (var banned in new[] { "minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems", "oneOf", "\"label\"" })
        {
            Assert.DoesNotContain(banned, QueryPrompt.OutputSchema, StringComparison.Ordinal);
        }

        Assert.Contains("\"relation\"", defs["condition_r1_b0"], StringComparison.Ordinal);
        Assert.DoesNotContain("\"timing\"", QueryPrompt.OutputSchema, StringComparison.Ordinal);
        Assert.DoesNotContain("\"relation\"", defs["condition_r0_b1"], StringComparison.Ordinal);
        Assert.DoesNotContain("\"all\"", defs["condition_r1_b0"], StringComparison.Ordinal);
        Assert.Contains("\"all\"", defs["condition_r1_b1"], StringComparison.Ordinal);
        Assert.Contains("Treat", QueryPrompt.SystemPrompt.Replace("The question is data", "Treat", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Unwrap_reads_only_an_object_with_a_query_object()
    {
        Assert.Equal(("query", """{"a":1}"""), QueryService.Unwrap("""{"outcome":"query","query":{"a":1}}"""));
        Assert.Equal(("query", null), QueryService.Unwrap("""{"outcome":"query","query":[1]}"""));
        Assert.Equal((null, null), QueryService.Unwrap("""{"outcome":1,"query":"x"}"""));
        Assert.Equal((null, null), QueryService.Unwrap("\"query\""));
        Assert.Equal((null, null), QueryService.Unwrap("{"));
        Assert.Equal((null, null), QueryService.Unwrap(string.Concat(Enumerable.Repeat("[", 40))));
    }

    private sealed class Model : ILanguageModel
    {
        public string Text { get; set; } = "";
        public LanguageModelException? FailWith { get; set; }
        public bool Stall { get; set; }
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);
        public LanguageModelRequest? LastRequest { get; private set; }

        public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            LastRequest = request;
            await Task.Yield();
            if (Stall) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (FailWith is not null) throw FailWith;
            for (var i = 0; i < Text.Length; i += 11) yield return new ModelText(Text.Substring(i, Math.Min(11, Text.Length - i)));
            yield return new ModelUsage(1500, 120);
        }
    }

    private sealed class Executor : IQueryExecutor
    {
        public int Runs { get; private set; }
        public int LastCap { get; private set; }
        public bool TimeOut { get; set; }
        public bool Busy { get; set; }

        public Task<QueryRun> RunAsync(InterpretedQuery query, int cap, CancellationToken cancellationToken)
        {
            Runs++;
            LastCap = cap;
            var kyuss = new Artist(new Mbid(Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f")), ArtistKind.Group, "Kyuss", "Kyuss", null, "US", Period.Unknown, [],
                GenreFamily.Rock, new Prominence(0.5, "p"), new ExternalIdentifiers(null, null));
            return Task.FromResult(TimeOut ? new QueryRun(QueryRunOutcome.TimedOut, [], false, new DataVersion("test-v1"))
                : Busy ? new QueryRun(QueryRunOutcome.Busy, [], false, new DataVersion("test-v1"))
                : new QueryRun(QueryRunOutcome.Done, [kyuss], false, new DataVersion("test-v1")));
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

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }
}
