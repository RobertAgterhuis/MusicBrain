using Sonstellation.Application.Access;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>FR-090: the first signed-in request creates the account; no identity, no account (ADR 0004 §5).</summary>
public sealed class PersonalAccountServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid NewId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa");

    [Fact]
    public async Task A_signed_in_caller_gets_their_account_created_with_the_injected_id_and_time()
    {
        var store = new Store();
        var me = await Service(store, new Caller(true, "https://kc.test/realms/s", "sub-1", Admin: true)).GetMeAsync(default);

        Assert.Equal(new UserId(NewId), me.Id);
        Assert.Equal(Now, me.CreatedAt);
        Assert.True(me.IsAdministrator);
        var call = Assert.Single(store.Calls);
        Assert.Equal(("https://kc.test/realms/s", "sub-1", NewId, Now), (call.Identity.Issuer, call.Identity.Subject, call.NewId, call.Now));
    }

    [Theory]
    [InlineData(false, "https://kc.test/realms/s", "sub-1")] // a principal that is not authenticated
    [InlineData(true, null, "sub-1")] // no issuer
    [InlineData(true, "https://kc.test/realms/s", null)] // no subject
    [InlineData(true, "https://kc.test/realms/s", " ")] // blank subject
    public async Task Without_a_complete_identity_no_account_is_touched(bool authenticated, string? issuer, string? subject)
    {
        var store = new Store();
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(store, new Caller(authenticated, issuer, subject)).GetMeAsync(default));
        Assert.Empty(store.Calls);
    }

    [Fact]
    public async Task Signed_in_but_not_on_the_user_list_no_account_is_made()
    {
        var store = new Store();
        var caller = new Caller(true, "https://kc.test/realms/s", "sub-1");

        var refused = await Assert.ThrowsAsync<AccessDeniedException>(() => Service(store, caller, listed: false).GetMeAsync(default));

        Assert.Equal((AccessRight.UseApp, true), (refused.Right, refused.NoAccess));
        Assert.Empty(store.Calls);
    }

    [Theory]
    [InlineData(AccessRole.User, false)]
    [InlineData(AccessRole.DataManager, false)]
    [InlineData(AccessRole.Administrator, true)]
    public async Task The_account_carries_the_role_of_the_user_list(AccessRole role, bool administrator)
    {
        var caller = new Caller(true, "https://kc.test/realms/s", "sub-1");
        var me = await new PersonalAccountService(new Store(), caller, TestAccess.Of(caller, role), new FixedTime(Now), new FixedIds(NewId)).GetMeAsync(default);

        Assert.Equal((role, administrator), (me.Access.Role, me.IsAdministrator));
    }

    private static PersonalAccountService Service(Store store, Caller caller, bool listed = true) =>
        new(store, caller, TestAccess.Of(caller, listed ? caller.Admin ? AccessRole.Administrator : AccessRole.User : null), new FixedTime(Now),
            new FixedIds(NewId));

    private sealed record Caller(bool IsAuthenticated, string? Issuer, string? Subject, bool Admin = false) : ICurrentUser
    {
        public string? Name => null;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedIds(Guid id) : IIdGenerator
    {
        public Guid NewId() => id;
    }

    private sealed class Store : IPersonalAccountStore
    {
        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken) => Task.FromResult<User?>(null);

        public List<(OidcIdentity Identity, Guid NewId, DateTimeOffset Now)> Calls { get; } = [];

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls.Add((identity, newId, now));
            return Task.FromResult(new User(new UserId(newId), identity, now));
        }
    }
}
