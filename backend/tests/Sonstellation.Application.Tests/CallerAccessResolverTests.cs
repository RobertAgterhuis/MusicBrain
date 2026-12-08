using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Rules access-v1 and invitation-binding-v1 for the caller of a request (D-60, D-64): the user list is the gate, an invitation is bound once
/// and only on what the provider vouches for, and a token's role counts for the break-glass account alone.
/// </summary>
public sealed class CallerAccessResolverTests
{
    private const string Issuer = "https://kc.test/realms/s";
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private static readonly AccessSettings Keycloak = AccessSettings.Default;
    private static readonly AccessSettings ExternalId = new(IdentityProviderKind.EntraExternalId, false);
    private readonly FakeAccessStore _store = new();

    [Fact]
    public async Task A_bound_active_entry_gives_its_role_and_is_read_once_per_request()
    {
        var entry = _store.Add("a@example.org", UserStatus.Active, AccessRole.DataManager, Issuer, "sub-1");
        var resolver = Resolver(new Caller("sub-1"));

        var access = await resolver.GetAsync(default);
        await resolver.GetAsync(default);
        var actor = await resolver.RequireAsync(AccessRight.RunDataUpdates, default);

        Assert.Equal(new CallerAccess(AccessRole.DataManager, false), access);
        Assert.Equal(entry.Id, (await resolver.EntryAsync(default))!.Id);
        Assert.Equal(new Actor("sub-1", "Somebody"), actor);
        Assert.Equal(["find:True"], _store.Calls);
        Assert.Empty(_store.Audit);
    }

    [Theory]
    [InlineData(UserStatus.Disabled)]
    [InlineData(UserStatus.Invited)] // bound entries are never Invited in practice; if one were, it gives nothing
    public async Task A_bound_entry_that_is_not_active_gives_nothing(UserStatus status)
    {
        _store.Add("a@example.org", status, AccessRole.Administrator, Issuer, "sub-1");
        var resolver = Resolver(new Caller("sub-1"));

        Assert.Equal(CallerAccess.None, await resolver.GetAsync(default));
        var refused = await Assert.ThrowsAsync<AccessDeniedException>(() => resolver.RequireAsync(AccessRight.UseApp, default));
        Assert.True(refused.NoAccess);
    }

    [Fact]
    public async Task Signed_in_at_the_provider_but_not_on_the_list_gives_nothing_whatever_the_token_says_about_an_address()
    {
        _store.Add("a@example.org", UserStatus.Invited, AccessRole.Administrator);
        var resolver = Resolver(new Caller("stranger") { Address = "a@example.org", AddressProof = "true" });

        Assert.Equal(CallerAccess.None, await resolver.GetAsync(default));
        Assert.Null(await resolver.EntryAsync(default));
        // Keycloak binds by subject: the address claim is not even looked at.
        Assert.Equal(["find:True"], _store.Calls);
        Assert.Equal(UserStatus.Invited, _store.Entries[0].Status);
    }

    [Fact]
    public async Task An_entry_bound_at_another_issuer_is_somebody_else()
    {
        _store.Add("a@example.org", UserStatus.Active, AccessRole.Administrator, "https://other.test", "sub-1");

        Assert.Equal(CallerAccess.None, await Resolver(new Caller("sub-1")).GetAsync(default));
    }

    [Fact]
    public async Task The_first_sign_in_of_the_account_the_worker_made_binds_the_invitation_and_is_audited()
    {
        var entry = _store.Add("a@example.org", UserStatus.Invited, AccessRole.DataManager, null, "kc-user-1", AccountState.Created);
        var resolver = Resolver(new Caller("kc-user-1"));

        Assert.Equal(new CallerAccess(AccessRole.DataManager, false), await resolver.GetAsync(default));

        var bound = _store.Get(entry.Id);
        Assert.Equal((UserStatus.Active, Issuer, "kc-user-1", Now), (bound.Status, bound.Issuer, bound.Subject, bound.ActivatedAt!.Value));
        var audit = Assert.Single(_store.Audit);
        Assert.Equal((AuditAction.UserFirstSignIn, $"user:{entry.Id}", "kc-user-1", (string?)null, "active"),
            (audit.Action, audit.Target, audit.Actor.Subject, audit.OldValue, audit.NewValue));

        // The next request finds the bound entry and writes nothing.
        _store.Calls.Clear();
        Assert.Equal(new CallerAccess(AccessRole.DataManager, false), await Resolver(new Caller("kc-user-1")).GetAsync(default));
        Assert.Equal(["find:True"], _store.Calls);
        Assert.Single(_store.Audit);
    }

    [Fact]
    public async Task Two_first_requests_at_once_the_loser_reads_what_the_winner_bound()
    {
        var entry = _store.Add("a@example.org", UserStatus.Invited, AccessRole.User, null, "kc-user-1", AccountState.Created);
        _store.BeforeActivate = () => _store.Entries[0] = entry with { Status = UserStatus.Active, Issuer = Issuer };

        Assert.Equal(new CallerAccess(AccessRole.User, false), await Resolver(new Caller("kc-user-1")).GetAsync(default));
        Assert.Equal(["find:True", "activate", "find:False"], _store.Calls);
        Assert.Empty(_store.Audit);
    }

    [Fact]
    public async Task An_invitation_removed_between_the_read_and_the_first_sign_in_gives_nothing()
    {
        _store.Add("a@example.org", UserStatus.Invited, AccessRole.Administrator, null, "kc-user-1", AccountState.Created);
        _store.BeforeActivate = _store.Entries.Clear;

        Assert.Equal(CallerAccess.None, await Resolver(new Caller("kc-user-1")).GetAsync(default));
    }

    [Fact]
    public async Task An_invitation_whose_subject_another_issuer_presents_is_bound_to_that_issuer_only_once()
    {
        // The worker recorded the subject; the first valid token with it binds the entry to the token's issuer. The API accepts tokens of
        // one configured issuer only, so "another issuer" cannot arrive — and once bound, a different issuer is nobody.
        _store.Add("a@example.org", UserStatus.Invited, AccessRole.User, null, "kc-user-1", AccountState.Created);
        await Resolver(new Caller("kc-user-1")).GetAsync(default);

        Assert.Equal(CallerAccess.None, await Resolver(new Caller("kc-user-1") { Issuer = "https://evil.test" }).GetAsync(default));
    }

    [Theory]
    [InlineData("A@Example.org", "true", false, true)] // the provider's own proof
    [InlineData("a@example.org", null, true, true)] // the operator states the provider verifies every address
    [InlineData("a@example.org", null, false, false)] // no proof: an address anybody could have typed
    [InlineData("a@example.org", "false", false, false)]
    [InlineData(null, "true", true, false)] // no address claim
    [InlineData("other@example.org", "true", true, false)] // a verified address nobody invited
    public async Task Where_invitations_are_bound_by_address_only_a_verified_address_claims_one(string? address, string? proof, bool stated, bool bound)
    {
        var entry = _store.Add("a@example.org", UserStatus.Invited, AccessRole.User);
        var resolver = Resolver(new Caller("oid-1") { Address = address, AddressProof = proof }, ExternalId with { ProviderVerifiesAddress = stated });

        Assert.Equal(bound ? new CallerAccess(AccessRole.User, false) : CallerAccess.None, await resolver.GetAsync(default));

        var after = _store.Get(entry.Id);
        Assert.Equal(bound ? (UserStatus.Active, Issuer, "oid-1") : (UserStatus.Invited, null, null), (after.Status, after.Issuer, after.Subject));
        Assert.Equal(bound ? 1 : 0, _store.Audit.Count);
        // Never by subject there: a subject column is not an invitation in that mode.
        Assert.Equal("find:False", _store.Calls[0]);
    }

    [Fact]
    public async Task Once_bound_the_address_claim_decides_nothing_any_more()
    {
        _store.Add("a@example.org", UserStatus.Active, AccessRole.User, Issuer, "oid-1");
        _store.Add("boss@example.org", UserStatus.Invited, AccessRole.Administrator);
        var settings = ExternalId with { ProviderVerifiesAddress = true };

        // The same person, whose address claim now reads as the invited administrator's: they stay who they were bound as.
        var access = await Resolver(new Caller("oid-1") { Address = "boss@example.org", AddressProof = "true" }, settings).GetAsync(default);

        Assert.Equal(new CallerAccess(AccessRole.User, false), access);
        Assert.Equal(UserStatus.Invited, _store.Entries[1].Status);
        Assert.Equal(["find:False"], _store.Calls);
    }

    [Fact]
    public async Task A_disabled_person_cannot_claim_another_invitation_by_address()
    {
        _store.Add("a@example.org", UserStatus.Disabled, AccessRole.User, Issuer, "oid-1");
        _store.Add("b@example.org", UserStatus.Invited, AccessRole.User);

        var access = await Resolver(new Caller("oid-1") { Address = "b@example.org", AddressProof = "true" }, ExternalId).GetAsync(default);

        Assert.Equal(CallerAccess.None, access);
        Assert.Equal(UserStatus.Invited, _store.Entries[1].Status);
    }

    [Theory]
    [InlineData(null)] // not on the list at all
    [InlineData(UserStatus.Disabled)]
    [InlineData(UserStatus.Active)]
    public async Task The_break_glass_role_is_administrator_whatever_the_list_says(UserStatus? status)
    {
        if (status is { } s) _store.Add("a@example.org", s, AccessRole.User, Issuer, "sub-1");
        var resolver = Resolver(new Caller("sub-1") { HasBreakGlassRole = true });

        var access = await resolver.GetAsync(default);

        Assert.True(access.BreakGlass);
        Assert.All(Enum.GetValues<AccessRight>(), right => Assert.True(access.Has(right)));
        Assert.Equal("sub-1", (await resolver.RequireAsync(AccessRight.ManageUsers, default)).Subject);
    }

    [Theory]
    [InlineData(false, Issuer, "sub-1")]
    [InlineData(true, null, "sub-1")]
    [InlineData(true, Issuer, null)]
    [InlineData(true, Issuer, " ")]
    public async Task Without_a_complete_identity_nothing_is_read_and_nothing_is_given_not_even_to_a_token_role(bool authenticated, string? issuer, string? subject)
    {
        var resolver = Resolver(new Caller(subject) { IsAuthenticated = authenticated, Issuer = issuer, HasBreakGlassRole = true });

        Assert.Equal(CallerAccess.None, await resolver.GetAsync(default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => resolver.RequireAsync(AccessRight.UseApp, default));
        Assert.Empty(_store.Calls);
    }

    [Fact]
    public async Task A_right_the_role_lacks_is_refused_as_a_missing_right_not_as_no_access()
    {
        _store.Add("a@example.org", UserStatus.Active, AccessRole.DataManager, Issuer, "sub-1");

        var refused = await Assert.ThrowsAsync<AccessDeniedException>(() => Resolver(new Caller("sub-1")).RequireAsync(AccessRight.ManageUsers, default));

        Assert.Equal((AccessRight.ManageUsers, false), (refused.Right, refused.NoAccess));
    }

    private CallerAccessResolver Resolver(Caller caller, AccessSettings? settings = null) =>
        new(_store, caller, settings ?? Keycloak, new FixedTime(Now), new Ids());

    private sealed record Caller(string? Subject) : ICurrentUser
    {
        public bool IsAuthenticated { get; init; } = true;

        public string? Issuer { get; init; } = CallerAccessResolverTests.Issuer;

        public string? Name => "Somebody";

        public bool HasBreakGlassRole { get; init; }

        public string? Address { get; init; }

        public string? AddressProof { get; init; }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }
}
