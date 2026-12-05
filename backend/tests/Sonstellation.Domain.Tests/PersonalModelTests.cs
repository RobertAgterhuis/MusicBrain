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
        var user = new User(owner, "https://id.example/realms/sonstellation", "sub-1", "Robin", "en", new AiConsent(Granted, null));

        Assert.Equal(owner, user.Id);
        Assert.Equal(owner, new Trail(Guid.NewGuid(), owner, Granted, [step]).Owner);
        Assert.Equal(owner, new Map(Guid.NewGuid(), owner, "Grunge", null, [new MapNode(artist, 0, 0)], MapVisibility.Private).Owner);
        Assert.Equal(owner, new Note(Guid.NewGuid(), owner, artist, "notes", 1, Granted).Owner);
        Assert.Equal(owner, new PersonalLink(Guid.NewGuid(), owner, artist, artist, "same riff", null).Owner);
        Assert.Equal(owner, new Tag(Guid.NewGuid(), owner, "desert rock").Owner);
    }
}
