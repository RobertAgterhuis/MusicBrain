using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-111, ADR 0011 §9, D-13): AI consent per condition (MC/DC); every personal record carries its owner.</summary>
public sealed class PersonalModelTests
{
    private static readonly DateTimeOffset Granted = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, null, false)] // before the grant
    [InlineData(0, null, true)] // at the grant, never revoked
    [InlineData(10, null, true)] // after the grant, never revoked
    [InlineData(10, 20, true)] // revoked later than the moment
    [InlineData(20, 20, false)] // revoked at the moment
    [InlineData(30, 20, false)] // revoked before the moment
    public void Consent_is_active_only_between_grant_and_revocation(int minutesAfterGrant, int? revokedAfterMinutes, bool expected)
    {
        var consent = new AiConsent(Granted, revokedAfterMinutes is { } r ? Granted.AddMinutes(r) : null);

        Assert.Equal(expected, consent.IsActiveAt(Granted.AddMinutes(minutesAfterGrant)));
    }

    [Fact]
    public void Every_personal_record_keeps_the_owner_it_was_created_with()
    {
        var owner = new UserId(Guid.Parse("0193c4b2-0000-7000-8000-000000000001"));
        var artist = new EntityRef(EntityKind.Artist, Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46"));
        var step = new TrailStep(1, artist, "facts", null, Granted);
        var user = new User(owner, OidcIdentity.From("https://id.example/realms/sonstellation", "sub-1")!, Granted, new AiConsent(Granted, null));

        Assert.Equal(owner, user.Id);
        Assert.Equal(owner, new Trail(Guid.NewGuid(), owner, Granted, [step]).Owner);
        Assert.Equal(owner, new Map(Guid.NewGuid(), owner, "Grunge", null, [new MapNode(artist, 0, 0)], MapVisibility.Private).Owner);
        Assert.Equal(owner, new Note(Guid.NewGuid(), owner, artist, "notes", 1, Granted).Owner);
        Assert.Equal(owner, new PersonalLink(Guid.NewGuid(), owner, artist, artist, "same riff", null).Owner);
        Assert.Equal(owner, new Tag(Guid.NewGuid(), owner, "desert rock").Owner);
    }

    private static readonly UserId Owner = new(Guid.Parse("0193c4b2-0000-7000-8000-000000000001"));
    private static readonly UserId Other = new(Guid.Parse("0193c4b2-0000-7000-8000-000000000002"));

    public static TheoryData<bool, UserId?, bool> OwnerCases => new()
    {
        { true, Owner, true }, // signed in, the owner
        { false, Owner, false }, // not signed in flips it (a stale id without a session never reaches a row)
        { true, null, false }, // signed in but no user id resolved flips it
        { true, Other, false }, // another user flips it
    };

    [Theory]
    [MemberData(nameof(OwnerCases))]
    public void Only_the_signed_in_owner_reaches_a_personal_record_mcdc(bool signedIn, UserId? caller, bool expected) =>
        Assert.Equal(expected, OwnerAccess.Allows(signedIn, caller, Owner));

    [Fact]
    public void The_owner_rule_is_versioned() => Assert.Equal("owner-access-v1", OwnerAccess.Version);

    [Theory]
    [InlineData(null, "sub")]
    [InlineData("", "sub")]
    [InlineData(" ", "sub")]
    [InlineData("https://id.example", null)]
    [InlineData("https://id.example", "")]
    [InlineData("https://id.example", "  ")]
    public void An_identity_needs_both_issuer_and_subject(string? issuer, string? subject) => Assert.Null(OidcIdentity.From(issuer, subject));

    [Fact]
    public void An_identity_part_longer_than_the_column_is_refused()
    {
        var max = new string('s', OidcIdentity.MaxLength);
        Assert.NotNull(OidcIdentity.From(max, max));
        Assert.Null(OidcIdentity.From(max + "s", "sub"));
        Assert.Null(OidcIdentity.From("https://id.example", max + "s"));
        var identity = OidcIdentity.From("https://id.example", "sub-1")!;
        Assert.Equal(("https://id.example", "sub-1"), (identity.Issuer, identity.Subject));
    }
}
