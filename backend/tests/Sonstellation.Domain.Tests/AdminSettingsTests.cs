using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Domain.Tests;

/// <summary>FR-110 settings rules: validation per field, deterministic diff for the audit, wire names.</summary>
public sealed class AdminSettingsTests
{
    private static readonly AdminSettings D = AdminSettings.Defaults;

    [Fact]
    public void Defaults_follow_D07_and_D09_and_are_valid()
    {
        Assert.Equal(AiProvider.Anthropic, D.Provider);
        Assert.Equal("claude-sonnet-5-5", D.NarrationModel);
        Assert.Equal("claude-haiku-5-5", D.QueryModel);
        Assert.Equal(50, D.NarrationsPerUserPerDay);
        Assert.Equal(20, D.QueriesPerUserPerDay);
        Assert.Empty(D.Validate());
    }

    /// <summary>D-57: no installation key and no global cap — neither is a setting, a credential kind or an audited field any more.</summary>
    [Fact]
    public void There_is_no_installation_ai_key_and_no_global_cap()
    {
        Assert.DoesNotContain(AdminWireNames.AllKinds.Select(k => k.WireName()), k => k is "anthropic" or "openai-compatible");
        var fields = typeof(AdminSettings.Fields).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.DoesNotContain("monthlyCapEur", fields);
        Assert.DoesNotContain("providerDpaConfirmed", fields);
    }

    [Fact]
    public void A_users_key_is_bound_to_the_provider_and_only_for_openai_compatible_to_its_base_url()
    {
        Assert.Equal(new Sonstellation.Domain.Personal.AiKeyBinding("anthropic", ""), D.KeyBinding);
        // A base URL left in the settings while the provider is Anthropic is not part of the binding: the key goes to Anthropic.
        Assert.Equal(new Sonstellation.Domain.Personal.AiKeyBinding("anthropic", ""), (D with { OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" }).KeyBinding);
        Assert.Equal(new Sonstellation.Domain.Personal.AiKeyBinding("openai-compatible", "http://localhost:11434/v1"),
            (D with { Provider = AiProvider.OpenAiCompatible, OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" }).KeyBinding);
    }

    public static TheoryData<AdminSettings, string> Invalid => new()
    {
        { D with { NarrationModel = "" }, AdminSettings.Fields.NarrationModel },
        { D with { NarrationModel = "model name" }, AdminSettings.Fields.NarrationModel },
        { D with { QueryModel = new string('a', AdminSettings.MaxModelLength + 1) }, AdminSettings.Fields.QueryModel },
        { D with { Provider = AiProvider.OpenAiCompatible }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "ftp://ollama.local" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "http://attacker.example/v1" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "http://169.254.169.254/latest" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "https://user:pw@ollama.local" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "https://ollama.local/v1?key=1" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "https://ollama.local/v1#x" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "/v1" }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { OpenAiCompatibleBaseUrl = "https://ollama.local/" + new string('a', 500) }, AdminSettings.Fields.OpenAiCompatibleBaseUrl },
        { D with { NarrationsPerUserPerDay = -1 }, AdminSettings.Fields.NarrationsPerUserPerDay },
        { D with { NarrationsPerUserPerDay = AdminSettings.MaxDailyQuota + 1 }, AdminSettings.Fields.NarrationsPerUserPerDay },
        { D with { QueriesPerUserPerDay = -1 }, AdminSettings.Fields.QueriesPerUserPerDay },
        { D with { QueriesPerUserPerDay = AdminSettings.MaxDailyQuota + 1 }, AdminSettings.Fields.QueriesPerUserPerDay },
        { D with { Prices = [new("m", 1m, 1m), new("m", 2m, 2m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new("", 1m, 1m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new("model name", 1m, 1m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new(new string('a', AdminSettings.MaxModelLength + 1), 1m, 1m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new("m", -0.0001m, 1m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new("m", 1m, AdminSettings.MaxPricePerMillion + 0.0001m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [new("m", 0.00001m, 1m)] }, AdminSettings.Fields.Prices },
        { D with { Prices = [.. Enumerable.Range(0, AdminSettings.MaxPrices + 1).Select(i => new ModelPrice($"m{i}", 1m, 1m))] }, AdminSettings.Fields.Prices },
        { D with { WikimediaContact = "not a contact" }, AdminSettings.Fields.WikimediaContact },
        { D with { WikimediaContact = "http://example.org/contact" }, AdminSettings.Fields.WikimediaContact },
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://example.org/contact")]
    [InlineData("maintainer@example.org")]
    public void A_wikimedia_contact_is_optional_and_empty_means_none(string? contact) =>
        Assert.Empty((D with { WikimediaContact = contact }).Validate());

    [Fact]
    public void A_changed_wikimedia_contact_is_in_the_diff() =>
        Assert.Equal([new SettingChange(AdminSettings.Fields.WikimediaContact, null, "maintainer@example.org")],
            AdminSettings.Diff(D, D with { WikimediaContact = "maintainer@example.org" }));

    [Fact]
    public void Price_table_defaults_sorts_and_looks_up_by_exact_model()
    {
        Assert.Equal(["claude-haiku-5-5", "claude-sonnet-5-5"], D.PriceTable.Select(p => p.Model));
        Assert.Equal(new ModelPrice("claude-sonnet-5-5", 2m, 10m), D.PriceFor("claude-sonnet-5-5"));
        Assert.Null(D.PriceFor("Claude-Sonnet-5-5"));
        var custom = D with { Prices = [new("z-model", 1m, 2m), new("a-model", 0m, 0m)] };
        Assert.Equal(["a-model", "z-model"], custom.PriceTable.Select(p => p.Model));
        Assert.Null(custom.PriceFor("claude-sonnet-5-5"));
        Assert.Empty(custom.Validate());
        Assert.Empty((D with { Prices = [new("m", AdminSettings.MaxPricePerMillion, 0.0001m)] }).Validate());
        Assert.Empty((D with { Prices = [.. Enumerable.Range(0, AdminSettings.MaxPrices).Select(i => new ModelPrice($"m{i}", 1m, 1m))] }).Validate());
    }

    [Fact]
    public void Price_changes_are_audited_as_one_line()
    {
        var after = D with { Prices = [new("claude-sonnet-5-5", 2.5m, 10m)] };
        var change = Assert.Single(AdminSettings.Diff(D, after));
        Assert.Equal(AdminSettings.Fields.Prices, change.Field);
        Assert.Equal("claude-haiku-5-5 0.1/0.5; claude-sonnet-5-5 2/10", change.OldValue);
        Assert.Equal("claude-sonnet-5-5 2.5/10", change.NewValue);
        Assert.Empty(AdminSettings.Diff(D, D with { Prices = [.. AdminSettings.DefaultPrices.Reverse()] }));
        Assert.Throws<ArgumentNullException>(() => AdminSettings.PriceText(null!));
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Each_rule_names_its_field(AdminSettings settings, string field) =>
        Assert.Equal([field], settings.Validate().Select(e => e.Field));

    [Fact]
    public void Boundaries_and_an_openai_compatible_endpoint_are_valid()
    {
        Assert.Empty((D with
        {
            Provider = AiProvider.OpenAiCompatible,
            OpenAiCompatibleBaseUrl = "http://localhost:11434/v1",
            NarrationModel = "llama3.1:8b-instruct",
            QueryModel = "org/model_v2-q4",
            NarrationsPerUserPerDay = 0,
            QueriesPerUserPerDay = AdminSettings.MaxDailyQuota,
        }).Validate());
        Assert.Empty((D with { OpenAiCompatibleBaseUrl = "https://example.openai.azure.com/openai" }).Validate());
        Assert.Empty((D with { OpenAiCompatibleBaseUrl = "http://127.0.0.1:11434/v1" }).Validate());
        Assert.Empty((D with { OpenAiCompatibleBaseUrl = "http://[::1]:11434/v1" }).Validate());
    }

    [Fact]
    public void Several_broken_rules_come_back_in_the_fixed_field_order()
    {
        var errors = (D with { QueriesPerUserPerDay = -1, NarrationModel = "", NarrationsPerUserPerDay = -1 }).Validate();

        Assert.Equal(
            [AdminSettings.Fields.NarrationModel, AdminSettings.Fields.NarrationsPerUserPerDay, AdminSettings.Fields.QueriesPerUserPerDay],
            errors.Select(e => e.Field));
    }

    [Fact]
    public void Diff_lists_every_changed_field_in_order_as_invariant_text()
    {
        var after = new AdminSettings(AiProvider.OpenAiCompatible, "n2", "q2", "http://localhost:11434/v1", 51, 21);

        var changes = AdminSettings.Diff(D, after);

        Assert.Equal(
        [
            new SettingChange(AdminSettings.Fields.Provider, "anthropic", "openai-compatible"),
            new SettingChange(AdminSettings.Fields.NarrationModel, "claude-sonnet-5-5", "n2"),
            new SettingChange(AdminSettings.Fields.QueryModel, "claude-haiku-5-5", "q2"),
            new SettingChange(AdminSettings.Fields.OpenAiCompatibleBaseUrl, null, "http://localhost:11434/v1"),
            new SettingChange(AdminSettings.Fields.NarrationsPerUserPerDay, "50", "51"),
            new SettingChange(AdminSettings.Fields.QueriesPerUserPerDay, "20", "21"),
        ], changes);
    }

    [Fact]
    public void Diff_of_equal_settings_is_empty()
    {
        Assert.Empty(AdminSettings.Diff(D, D with { }));
        Assert.Throws<ArgumentNullException>(() => AdminSettings.Diff(null!, D));
        Assert.Throws<ArgumentNullException>(() => AdminSettings.Diff(D, null!));
    }

    [Fact]
    public void Wire_names_round_trip_and_unknown_names_are_refused()
    {
        foreach (var kind in AdminWireNames.AllKinds)
        {
            Assert.True(AdminWireNames.TryParseKind(kind.WireName(), out var parsed));
            Assert.Equal(kind, parsed);
        }

        foreach (var provider in Enum.GetValues<AiProvider>())
        {
            Assert.True(AdminWireNames.TryParseProvider(provider.WireName(), out var parsed));
            Assert.Equal(provider, parsed);
        }

        Assert.Equal(["spotify", "youtube", "discogs", "lastfm"], AdminWireNames.AllKinds.Select(k => k.WireName()));
        Assert.False(AdminWireNames.TryParseKind("Spotify", out _));
        Assert.False(AdminWireNames.TryParseKind("anthropic", out _));
        Assert.False(AdminWireNames.TryParseKind(null, out _));
        Assert.False(AdminWireNames.TryParseProvider("openai", out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => ((CredentialKind)99).WireName());
        Assert.Throws<ArgumentOutOfRangeException>(() => ((AiProvider)99).WireName());
    }

    [Fact]
    public void Audit_entries_for_credentials_never_carry_values()
    {
        var actor = new Actor("sub-1", null);
        var set = AuditEntry.Credential(Guid.Empty, DateTimeOffset.UnixEpoch, actor, CredentialKind.Spotify, cleared: false);
        var cleared = AuditEntry.Credential(Guid.Empty, DateTimeOffset.UnixEpoch, actor, CredentialKind.LastFm, cleared: true);

        Assert.Equal((AuditAction.CredentialSet, "spotify", (string?)null, (string?)null), (set.Action, set.Target, set.OldValue, set.NewValue));
        Assert.Equal((AuditAction.CredentialCleared, "lastfm"), (cleared.Action, cleared.Target));
        Assert.Equal("sub-1", actor.Display);
        Assert.Equal("maintainer", new Actor("sub-1", "maintainer").Display);
        Assert.Throws<ArgumentNullException>(() => AuditEntry.Setting(Guid.Empty, DateTimeOffset.UnixEpoch, actor, null!));
    }
}
