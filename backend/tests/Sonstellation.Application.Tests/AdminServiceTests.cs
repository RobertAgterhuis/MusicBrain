using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Admin;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;

namespace Sonstellation.Application.Tests;

/// <summary>FR-110 use cases: the role check comes first, saves are idempotent and versioned, every change is audited without secrets.</summary>
public sealed class AdminServiceTests
{
    private const string Key = "sk-ant-api03-0123456789abcdWXYZ";
    private readonly Store _store = new();
    private readonly Credentials _credentials = new();
    private readonly User _user = new() { IsAuthenticated = true, Subject = "sub-1", Name = "robert", IsAdministrator = true };
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
    private int _ids;

    private AdminService Service() => new(_store, _credentials, _user, _time, new Ids(() => new Guid(++_ids, 0, 0, new byte[8])));

    public static TheoryData<bool, bool, string?> NotAdmin => new()
    {
        { false, true, "sub-1" },
        { true, false, "sub-1" },
        { true, true, null },
        { true, true, "" },
    };

    [Theory]
    [MemberData(nameof(NotAdmin))]
    public async Task Every_use_case_refuses_anyone_but_an_authenticated_admin_with_a_subject(bool authenticated, bool admin, string? subject)
    {
        _user.IsAuthenticated = authenticated;
        _user.IsAdministrator = admin;
        _user.Subject = subject;
        var s = Service();

        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.GetSettingsAsync(default));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.UpdateSettingsAsync(AdminSettings.Defaults, 0, default));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.GetCredentialsAsync(default));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.SetCredentialAsync(CredentialKind.Anthropic, Key, default));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.ClearCredentialAsync(CredentialKind.Anthropic, default));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => s.GetAuditAsync(10, default));
        Assert.Empty(_store.Audit);
    }

    [Fact]
    public async Task Without_a_saved_row_the_defaults_come_back_at_version_zero()
    {
        var current = await Service().GetSettingsAsync(default);

        Assert.Equal(new StoredSettings(AdminSettings.Defaults, 0, null, null), current);
    }

    [Fact]
    public async Task A_save_writes_one_audit_row_per_changed_field_with_who_and_when()
    {
        var result = await Service().UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 40m, QueriesPerUserPerDay = 5 }, 0, default);

        var saved = Assert.IsType<SettingsUpdate.Saved>(result);
        Assert.Equal(1, saved.Current.Version);
        Assert.Equal(new Actor("sub-1", "robert"), saved.Current.UpdatedBy);
        Assert.Equal(_time.GetUtcNow(), saved.Current.UpdatedAt);
        Assert.Equal(
        [
            (AuditAction.SettingChanged, "monthlyCapEur", "25.00", "40.00"),
            (AuditAction.SettingChanged, "queriesPerUserPerDay", "20", "5"),
        ], _store.Audit.Select(a => (a.Action, a.Target, a.OldValue, a.NewValue)));
        Assert.All(_store.Audit, a => Assert.Equal(("sub-1", _time.GetUtcNow()), (a.Actor.Subject, a.At)));
        Assert.Equal(2, _store.Audit.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public async Task Saving_the_same_values_again_writes_nothing()
    {
        var s = Service();
        await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 40m }, 0, default);

        var again = await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 40m }, 1, default);

        Assert.Equal(1, Assert.IsType<SettingsUpdate.Unchanged>(again).Current.Version);
        Assert.Single(_store.Audit);
        Assert.Equal(1, _store.Saves);
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_writes_nothing()
    {
        var s = Service();
        await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 40m }, 0, default);

        var stale = await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 30m }, 0, default);

        Assert.Equal(40m, Assert.IsType<SettingsUpdate.Conflict>(stale).Current.Settings.MonthlyCapEur);
        Assert.Single(_store.Audit);
    }

    [Fact]
    public async Task A_conflict_found_by_the_store_itself_reports_the_current_settings()
    {
        _store.LoseNextSave = true;

        var result = await Service().UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 40m }, 0, default);

        Assert.IsType<SettingsUpdate.Conflict>(result);
        Assert.Empty(_store.Audit);
    }

    [Fact]
    public async Task A_new_endpoint_clears_the_openai_compatible_key_so_it_never_follows_to_another_host()
    {
        var s = Service();
        var local = AdminSettings.Defaults with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };
        await s.UpdateSettingsAsync(local, 0, default);
        await s.SetCredentialAsync(CredentialKind.OpenAiCompatible, Key, default);
        await s.SetCredentialAsync(CredentialKind.Anthropic, Key, default);

        var moved = await s.UpdateSettingsAsync(local with { OpenAiCompatibleBaseUrl = "https://example.openai.azure.com/openai" }, 1, default);

        Assert.True(Assert.IsType<SettingsUpdate.Saved>(moved).CredentialCleared);
        Assert.False(_credentials.Values.ContainsKey(CredentialKind.OpenAiCompatible));
        Assert.True(_credentials.Values.ContainsKey(CredentialKind.Anthropic));
        Assert.Equal((AuditAction.CredentialCleared, "openai-compatible"), (_credentials.Audit[^1].Action, _credentials.Audit[^1].Target));
    }

    [Fact]
    public async Task A_confirmed_agreement_holds_for_one_provider_endpoint_and_is_cleared_when_it_changes()
    {
        var s = Service();
        var confirmed = AdminSettings.Defaults with { ProviderDpaConfirmed = true };
        var saved = Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(confirmed, 0, default));
        Assert.True(saved.Current.Settings.ProviderDpaConfirmed);
        Assert.Contains(saved.Changes, c => c is { Field: "providerDpaConfirmed", OldValue: "false", NewValue: "true" });

        // Another provider in the same save, even with the box still ticked: the confirmation does not follow (ADR 0011 §6).
        var local = confirmed with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };
        var moved = Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(local, 1, default));
        Assert.False(moved.Current.Settings.ProviderDpaConfirmed);
        Assert.Contains(moved.Changes, c => c is { Field: "providerDpaConfirmed", OldValue: "true", NewValue: "false" });

        // Confirmed again for the new endpoint in a separate save; then a new base URL clears it too.
        Assert.True(Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(local, 2, default)).Current.Settings.ProviderDpaConfirmed);
        var elsewhere = await s.UpdateSettingsAsync(local with { OpenAiCompatibleBaseUrl = "http://127.0.0.1:11434/v1" }, 3, default);
        Assert.False(Assert.IsType<SettingsUpdate.Saved>(elsewhere).Current.Settings.ProviderDpaConfirmed);
    }

    [Fact]
    public async Task Other_changes_or_an_endpoint_without_a_key_clear_nothing()
    {
        var s = Service();
        var local = AdminSettings.Defaults with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };
        Assert.False(Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(local, 0, default)).CredentialCleared);
        await s.SetCredentialAsync(CredentialKind.OpenAiCompatible, Key, default);

        Assert.False(Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(local with { MonthlyCapEur = 9m }, 1, default)).CredentialCleared);
        Assert.True(_credentials.Values.ContainsKey(CredentialKind.OpenAiCompatible));
    }

    [Fact]
    public async Task A_wikimedia_contact_is_kept_when_left_out_set_trimmed_and_cleared_when_blank()
    {
        var s = Service();
        var set = Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(AdminSettings.Defaults with { WikimediaContact = " robert@example.org " }, 0, default));
        Assert.Equal("robert@example.org", set.Current.Settings.WikimediaContact);

        var kept = await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 9m }, 1, default);
        Assert.Equal("robert@example.org", Assert.IsType<SettingsUpdate.Saved>(kept).Current.Settings.WikimediaContact);

        var cleared = Assert.IsType<SettingsUpdate.Saved>(await s.UpdateSettingsAsync(AdminSettings.Defaults with { MonthlyCapEur = 9m, WikimediaContact = " " }, 2, default));
        Assert.Null(cleared.Current.Settings.WikimediaContact);
        Assert.Equal([new SettingChange("wikimediaContact", "robert@example.org", null)], cleared.Changes);
    }

    [Fact]
    public async Task Invalid_settings_are_refused_before_anything_is_read_or_written()
    {
        var result = await Service().UpdateSettingsAsync(AdminSettings.Defaults with { NarrationModel = "", MonthlyCapEur = -1 }, 0, default);

        Assert.Equal(["narrationModel", "monthlyCapEur"], Assert.IsType<SettingsUpdate.Invalid>(result).Errors.Select(e => e.Field));
        Assert.Equal(0, _store.Reads);
        await Assert.ThrowsAsync<ArgumentNullException>(() => Service().UpdateSettingsAsync(null!, 0, default));
    }

    [Fact]
    public async Task A_credential_is_stored_and_audited_without_its_value()
    {
        Assert.True(await Service().SetCredentialAsync(CredentialKind.Anthropic, $"  {Key}  ", default));

        Assert.Equal(Key, _credentials.Values[CredentialKind.Anthropic].Reveal());
        var audit = Assert.Single(_credentials.Audit);
        Assert.Equal((AuditAction.CredentialSet, "anthropic", (string?)null, (string?)null), (audit.Action, audit.Target, audit.OldValue, audit.NewValue));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_value_keeps_the_stored_credential(string? value)
    {
        var s = Service();
        await s.SetCredentialAsync(CredentialKind.Spotify, Key, default);

        Assert.False(await s.SetCredentialAsync(CredentialKind.Spotify, value, default));
        Assert.Equal(Key, _credentials.Values[CredentialKind.Spotify].Reveal());
        Assert.Single(_credentials.Audit);
    }

    [Fact]
    public async Task The_same_value_again_writes_nothing_and_a_new_value_replaces_it()
    {
        var s = Service();
        await s.SetCredentialAsync(CredentialKind.Discogs, Key, default);

        Assert.False(await s.SetCredentialAsync(CredentialKind.Discogs, Key, default));
        Assert.True(await s.SetCredentialAsync(CredentialKind.Discogs, Key + "2", default));
        Assert.Equal(2, _credentials.Audit.Count);
    }

    [Fact]
    public async Task Clearing_removes_and_audits_once()
    {
        var s = Service();
        Assert.False(await s.ClearCredentialAsync(CredentialKind.LastFm, default));
        await s.SetCredentialAsync(CredentialKind.LastFm, Key, default);

        Assert.True(await s.ClearCredentialAsync(CredentialKind.LastFm, default));
        Assert.False(await s.ClearCredentialAsync(CredentialKind.LastFm, default));
        Assert.Equal([AuditAction.CredentialSet, AuditAction.CredentialCleared], _credentials.Audit.Select(a => a.Action));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(50, 50)]
    [InlineData(10_000, AdminService.MaxAuditPage)]
    public async Task The_audit_page_size_is_clamped(int asked, int used)
    {
        await Service().GetAuditAsync(asked, default);

        Assert.Equal(used, _store.LastAuditLimit);
    }

    [Fact]
    public async Task Credential_status_comes_from_the_store()
    {
        Assert.Same(_credentials.Status, await Service().GetCredentialsAsync(default));
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated { get; set; }
        public string? Subject { get; set; }
        public string? Issuer { get; set; }
        public string? Name { get; set; }
        public bool IsAdministrator { get; set; }
    }

    private sealed class Ids(Func<Guid> next) : IIdGenerator
    {
        public Guid NewId() => next();
    }

    private sealed class Store : IAdminStore
    {
        private StoredSettings? _current;
        public List<AuditEntry> Audit { get; } = [];
        public int Reads { get; private set; }
        public int Saves { get; private set; }
        public int LastAuditLimit { get; private set; }
        public bool LoseNextSave { get; set; }

        public Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(_current);
        }

        public Task<int?> SaveSettingsAsync(
            AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit, CancellationToken cancellationToken)
        {
            if (LoseNextSave)
            {
                LoseNextSave = false;
                return Task.FromResult<int?>(null);
            }

            Saves++;
            _current = new StoredSettings(settings, expectedVersion + 1, actor, at);
            Audit.AddRange(audit);
            return Task.FromResult<int?>(expectedVersion + 1);
        }

        public Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken)
        {
            LastAuditLimit = limit;
            return Task.FromResult<IReadOnlyList<AuditEntry>>(Audit.Take(limit).ToList());
        }
    }

    private sealed class Credentials : ICredentialStore
    {
        public Dictionary<CredentialKind, Secret> Values { get; } = [];
        public List<AuditEntry> Audit { get; } = [];
        public IReadOnlyList<CredentialStatus> Status { get; } = [];

        public Task<Secret?> GetAsync(CredentialKind kind, CancellationToken cancellationToken) =>
            Task.FromResult(Values.GetValueOrDefault(kind));

        public Task<IReadOnlyList<CredentialStatus>> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult(Status);

        public Task SetAsync(CredentialKind kind, Secret secret, AuditEntry audit, CancellationToken cancellationToken)
        {
            Values[kind] = secret;
            Audit.Add(audit);
            return Task.CompletedTask;
        }

        public Task ClearAsync(CredentialKind kind, AuditEntry audit, CancellationToken cancellationToken)
        {
            Values.Remove(kind);
            Audit.Add(audit);
            return Task.CompletedTask;
        }
    }
}
