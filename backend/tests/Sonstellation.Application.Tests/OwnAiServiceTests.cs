using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>
/// D-57: a user's own AI key and cap. The key is write-only, always stored for the caller's own account and for the provider endpoint in
/// use at that moment; what comes back is its state, never the key.
/// </summary>
public sealed class OwnAiServiceTests
{
    private const string Key = "sk-own-0123456789abcdefWXYZ";
    private const string Issuer = "https://id.example/realms/sonstellation";
    private static readonly UserId Me = new(Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 23, 30, 0, TimeSpan.Zero));
    private readonly CurrentUser _user = new() { IsAuthenticated = true, Issuer = Issuer, Subject = "sub-1" };
    private readonly Store _store = new();
    private readonly Ledger _ledger = new();
    private readonly Settings _settings = new();

    private OwnAiService Service() =>
        new(new PersonalAccountService(new Accounts(), _user, TestAccess.Of(_user), _time, new Ids()), _store, _ledger, _settings, _user, _time);

    [Fact]
    public async Task Without_a_key_the_overview_says_not_set_with_the_default_cap_and_both_kinds_at_zero()
    {
        var o = await Service().GetAsync(default);

        Assert.Equal((AiProvider.Anthropic, null, OwnAiKeyState.NotSet, null, null), (o.Provider, o.BaseUrl, o.KeyState, o.KeyHint, o.KeySetAt));
        Assert.Equal((OwnAiKey.DefaultMonthlyCapEur, true), (o.MonthlyCapEur, o.CapIsDefault));
        Assert.Equal(["path", "query"], o.Usage.Lines.Select(l => l.Kind));
        Assert.All(o.Usage.Lines, l => Assert.Equal((0, 0, 0m), (l.CallsToday, l.CallsThisMonth, l.CostEur)));
        Assert.Equal((AdminSettings.Defaults.NarrationsPerUserPerDay, AdminSettings.Defaults.QueriesPerUserPerDay), (o.NarrationsPerDay, o.QueriesPerDay));
        Assert.Equal(AdminSettings.Defaults.PriceTable, o.Prices);
        Assert.Equal(("user:sub-1", new DateOnly(2026, 12, 8)), _ledger.Asked);
    }

    [Fact]
    public async Task A_key_is_stored_trimmed_for_the_callers_account_and_the_endpoint_in_use_and_only_its_state_comes_back()
    {
        _settings.Current = AdminSettings.Defaults with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };

        Assert.True(await Service().SetKeyAsync($"  {Key}\n", default));

        var (owner, binding, secret, at) = Assert.Single(_store.Sets);
        Assert.Equal((Me, new AiKeyBinding("openai-compatible", "http://localhost:11434/v1"), Key, _time.GetUtcNow()), (owner, binding, secret.Reveal(), at));
        var o = await Service().GetAsync(default);
        Assert.Equal((OwnAiKeyState.Usable, "WXYZ", (DateTimeOffset?)_time.GetUtcNow(), "http://localhost:11434/v1"), (o.KeyState, o.KeyHint, o.KeySetAt, o.BaseUrl));
        Assert.DoesNotContain(Key, System.Text.Json.JsonSerializer.Serialize(o), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("tab\tinside")]
    [InlineData("sleutel-é")]
    public async Task What_is_not_a_key_is_refused_and_nothing_is_stored(string? value)
    {
        Assert.False(await Service().SetKeyAsync(value, default));
        Assert.False(await Service().SetKeyAsync(new string('k', OwnAiKey.MaxLength + 1), default));
        Assert.Empty(_store.Sets);
    }

    [Fact]
    public async Task When_the_administrator_changes_the_provider_or_address_the_stored_key_is_not_usable_and_says_so()
    {
        await Service().SetKeyAsync(Key, default);

        _settings.Current = AdminSettings.Defaults with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "https://llm.example/v1" };

        Assert.Equal(OwnAiKeyState.OtherEndpoint, (await Service().GetAsync(default)).KeyState);
    }

    [Fact]
    public async Task Removing_reports_whether_there_was_a_key()
    {
        Assert.False(await Service().RemoveKeyAsync(default));
        await Service().SetKeyAsync(Key, default);
        Assert.True(await Service().RemoveKeyAsync(default));
        Assert.Equal(OwnAiKeyState.NotSet, (await Service().GetAsync(default)).KeyState);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("12.34", true)]
    [InlineData("1000", true)]
    [InlineData("-0.01", false)]
    [InlineData("1000.01", false)]
    [InlineData("1.005", false)]
    public async Task The_cap_is_the_users_own_within_the_rules_bounds(string cap, bool accepted)
    {
        var value = decimal.Parse(cap, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(accepted, await Service().SetMonthlyCapAsync(value, default));

        var o = await Service().GetAsync(default);
        Assert.Equal(accepted ? (value, false) : (OwnAiKey.DefaultMonthlyCapEur, true), (o.MonthlyCapEur, o.CapIsDefault));
    }

    [Fact]
    public async Task Usage_is_the_callers_own_bucket_with_known_kinds_first()
    {
        _ledger.Summary = new UsageSummary("2026-12", 1.25m,
        [
            new UsageLine("zzz", 1, 2, 10, 20, 0.25m),
            new UsageLine("query", 3, 9, 1000, 200, 1.00m),
        ]);

        var o = await Service().GetAsync(default);

        Assert.Equal(["path", "query", "zzz"], o.Usage.Lines.Select(l => l.Kind));
        Assert.Equal((1.25m, "2026-12", 9), (o.Usage.SpentEur, o.Usage.Month, o.Usage.Lines[1].CallsThisMonth));
    }

    [Fact]
    public async Task Nothing_works_without_a_sign_in()
    {
        _user.IsAuthenticated = false;
        var s = Service();

        await Assert.ThrowsAsync<SignInRequiredException>(() => s.GetAsync(default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => s.SetKeyAsync(Key, default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => s.RemoveKeyAsync(default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => s.SetMonthlyCapAsync(1m, default));
        Assert.Empty(_store.Sets);
        Assert.Null(_ledger.Asked);
    }

    // D-57: the ledger bucket is the token subject or nothing; there is no anonymous bucket and nothing of a client address in it.
    [Fact]
    public void The_ledger_bucket_is_the_signed_in_subject_or_nothing()
    {
        Assert.Equal("user:sub-1", AiCallers.For(_user)!.Bucket);
        var longSubject = new string('s', 91);
        var hashed = AiCallers.For(new CurrentUser { IsAuthenticated = true, Subject = longSubject })!.Bucket;
        Assert.Equal(("user:".Length + 64, false), (hashed.Length, hashed.Contains(longSubject, StringComparison.Ordinal)));
        Assert.Equal("user:" + new string('s', 90), AiCallers.For(new CurrentUser { IsAuthenticated = true, Subject = new string('s', 90) })!.Bucket);
        Assert.Null(AiCallers.For(new CurrentUser { IsAuthenticated = false, Subject = "sub-1" }));
        Assert.Null(AiCallers.For(new CurrentUser { IsAuthenticated = true, Subject = "" }));
        Assert.Null(AiCallers.For(new CurrentUser { IsAuthenticated = true, Subject = null }));
        Assert.Throws<ArgumentNullException>(() => AiCallers.For(null!));
    }

    // NFR-08 / D-57: a key the provider refused was sent (it counts as a call today) but nothing was generated: settled at zero.
    [Fact]
    public async Task A_refused_key_is_settled_at_zero_unless_the_provider_reported_usage_or_text_arrived()
    {
        var price = new ModelPrice("m", 2m, 10m);
        var id = Guid.NewGuid();

        await ModelCallSettlement.SettleAsync(_ledger, id, price, null, false, 0.05m, receivedText: false, nothingSent: false, 1000, keyRefused: true);
        Assert.Equal(("settled", 0m), _ledger.Rows[id]);

        await ModelCallSettlement.SettleAsync(_ledger, id, price, null, false, 0.05m, receivedText: true, nothingSent: false, 1000, keyRefused: true);
        Assert.Equal(("settled", 0.05m), _ledger.Rows[id]);

        await ModelCallSettlement.SettleAsync(_ledger, id, price, new ModelUsage(1_000_000, 0), false, 0.05m, receivedText: false, nothingSent: false, 1000, keyRefused: true);
        Assert.Equal(("settled", 2m), _ledger.Rows[id]);

        await ModelCallSettlement.SettleAsync(_ledger, id, price, null, false, 0.05m, receivedText: false, nothingSent: false, 1000);
        Assert.Equal(("settled", 0.002m), _ledger.Rows[id]);

        await ModelCallSettlement.SettleAsync(_ledger, id, price, null, false, 0.05m, receivedText: false, nothingSent: true, 1000, keyRefused: true);
        Assert.Equal(("released", (decimal?)null), _ledger.Rows[id]);
    }

    private sealed class CurrentUser : ICurrentUser
    {
        public bool IsAuthenticated { get; set; }
        public string? Subject { get; set; }
        public string? Issuer { get; set; }
        public string? Name { get; set; }
        public bool IsAdministrator { get; set; }
    }

    private sealed class Accounts : IPersonalAccountStore
    {
        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult(new User(Me, identity, now));
    }

    private sealed class Store : IOwnAiStore
    {
        private OwnAiKeyRecord? _key;
        private decimal? _cap;

        public List<(UserId Owner, AiKeyBinding Binding, Secret Key, DateTimeOffset At)> Sets { get; } = [];

        public Task<OwnAiKeyRecord?> GetKeyAsync(UserId owner, CancellationToken cancellationToken) => Task.FromResult(owner == Me ? _key : null);

        public Task SetKeyAsync(UserId owner, AiKeyBinding binding, Secret key, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Sets.Add((owner, binding, key, now));
            _key = new OwnAiKeyRecord(binding, key.Hint, now);
            return Task.CompletedTask;
        }

        public Task<bool> RemoveKeyAsync(UserId owner, CancellationToken cancellationToken)
        {
            var had = _key is not null;
            _key = null;
            return Task.FromResult(had);
        }

        public Task<decimal?> GetMonthlyCapAsync(UserId owner, CancellationToken cancellationToken) => Task.FromResult(_cap);

        public Task SetMonthlyCapAsync(UserId owner, decimal capEur, DateTimeOffset now, CancellationToken cancellationToken)
        {
            _cap = capEur;
            return Task.CompletedTask;
        }
    }

    private sealed class Ledger : IAiUsageLedger
    {
        public (string Bucket, DateOnly Day)? Asked { get; private set; }
        public UsageSummary Summary { get; set; } = new("2026-12", 0m, []);
        public Dictionary<Guid, (string Status, decimal? Cost)> Rows { get; } = [];

        public Task<UsageSummary> GetUsageAsync(string bucket, DateOnly day, CancellationToken cancellationToken)
        {
            Asked = (bucket, day);
            return Task.FromResult(Summary);
        }

        public Task<CallDecision> TryReserveAsync(UsageReservation reservation, Func<UsageSnapshot, CallDecision> decide, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SettleAsync(Guid requestId, ModelUsage usage, decimal costEur, CancellationToken cancellationToken)
        {
            Rows[requestId] = ("settled", costEur);
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid requestId, CancellationToken cancellationToken)
        {
            Rows[requestId] = ("released", null);
            return Task.CompletedTask;
        }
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
