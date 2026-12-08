using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-111, ADR 0011 §9): rule personal-data-consent-v2 — each condition independently flips the outcome (MC/DC).</summary>
public sealed class ConsentRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly AiConsent Active = new(Now.AddDays(-1), null);

    [Theory]
    [InlineData(true, true, "active", true, true)] // every condition holds
    [InlineData(false, true, "active", true, false)] // not signed in
    [InlineData(true, false, "active", true, false)] // not the owner's content
    [InlineData(true, true, "none", true, false)] // never consented
    [InlineData(true, true, "revoked", true, false)] // consent revoked before now
    [InlineData(true, true, "future", true, false)] // granted after now
    [InlineData(true, true, "active", false, false)] // the call would not run on the user's own key (D-57)
    public void Personal_data_only_when_every_condition_holds(bool signedIn, bool ownsContent, string consent, bool ownKey, bool expected)
    {
        var c = consent switch
        {
            "active" => Active,
            "revoked" => new AiConsent(Now.AddDays(-2), Now.AddMinutes(-1)),
            "future" => new AiConsent(Now.AddMinutes(1), null),
            _ => null,
        };

        Assert.Equal(expected, PersonalDataConsent.MayIncludePersonalData(signedIn, ownsContent, c, ownKey, Now));
    }

    [Fact]
    public void Scopes_have_wire_names_both_ways()
    {
        Assert.Equal("notes", PersonalDataConsent.WireName(ConsentScope.Notes));
        Assert.Equal("personalLinks", PersonalDataConsent.WireName(ConsentScope.PersonalLinks));
        Assert.Equal(ConsentScope.Notes, PersonalDataConsent.FromWireName("notes"));
        Assert.Equal(ConsentScope.PersonalLinks, PersonalDataConsent.FromWireName("personalLinks"));
        Assert.Null(PersonalDataConsent.FromWireName("Notes"));
        Assert.Null(PersonalDataConsent.FromWireName(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => PersonalDataConsent.WireName((ConsentScope)9));
        Assert.Equal("personal-data-consent-v2", PersonalDataConsent.RuleVersion);
    }
}
