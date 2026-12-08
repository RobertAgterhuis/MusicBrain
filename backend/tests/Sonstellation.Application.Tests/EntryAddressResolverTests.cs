using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Slice 4.9 (ADR 0021 "Addresses of adopted entries"): the worker asks the provider for the address of every bound entry that has none —
/// accounts adopted from before the user list — by the account's id, and records it under rule list-address-v1.
/// </summary>
public sealed class EntryAddressResolverTests
{
    private const string Realm = "https://kc.test/realms/sonstellation";
    private static readonly DateTimeOffset Start = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeAccessStore _store = new();
    private readonly Accounts _accounts = new();
    private DateTimeOffset _now = Start;

    [Fact]
    public async Task A_bound_entry_without_an_address_gets_the_one_its_account_carries()
    {
        var adopted = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        _accounts.Addresses["kc-ann"] = "ann@example.org";

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, Recorded: 1, Unknown: 0), outcome);
        Assert.Equal("ann@example.org", _store.Get(adopted.Id).Email);
    }

    [Fact]
    public async Task Only_bound_entries_of_this_realm_that_lack_an_address_are_asked_about()
    {
        _store.Add("has@example.org", UserStatus.Active, AccessRole.User, Realm, "kc-has");
        _store.Add("invited@example.org", UserStatus.Invited, AccessRole.User, null, "kc-invited", AccountState.Created);
        _store.Add(null, UserStatus.Active, AccessRole.User, "https://login.example.org/tenant/v2.0", "kc-elsewhere");
        _accounts.Addresses["kc-elsewhere"] = "somebody.else@example.org";

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 0, 0), outcome);
        Assert.Empty(_accounts.Asked);
        Assert.DoesNotContain(_store.Entries, e => e.Email == "somebody.else@example.org");
    }

    [Fact]
    public async Task An_account_that_is_gone_or_carries_no_address_leaves_the_entry_as_it_is_and_the_others_are_still_resolved()
    {
        var gone = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-gone");
        var ann = _store.Add(null, UserStatus.Disabled, AccessRole.Administrator, Realm, "kc-ann");
        _accounts.Addresses["kc-ann"] = "ann@example.org";

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, Recorded: 1, Unknown: 1), outcome);
        Assert.Null(_store.Get(gone.Id).Email);
        Assert.Equal(("ann@example.org", UserStatus.Disabled, AccessRole.Administrator), (_store.Get(ann.Id).Email, _store.Get(ann.Id).Status, _store.Get(ann.Id).Role));
    }

    [Fact]
    public async Task An_invitation_sent_while_the_address_was_unknown_is_folded_into_the_persons_own_entry()
    {
        var adopted = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        _store.Add("ann@example.org", UserStatus.Invited, AccessRole.Administrator, account: AccountState.Pending);
        _accounts.Addresses["kc-ann"] = "ann@example.org";

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, Recorded: 1, Unknown: 0), outcome);
        var only = Assert.Single(_store.Entries);
        Assert.Equal((adopted.Id, "ann@example.org", AccessRole.User), (only.Id, only.Email, only.Role));
    }

    [Fact]
    public async Task An_address_another_person_holds_is_not_recorded_and_counts_as_unknown()
    {
        var adopted = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        _store.Add("ann@example.org", UserStatus.Active, AccessRole.User, Realm, "kc-other");
        _accounts.Addresses["kc-ann"] = "ann@example.org";

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, Recorded: 0, Unknown: 1), outcome);
        Assert.Null(_store.Get(adopted.Id).Email);
        Assert.Equal(2, _store.Entries.Count);
    }

    [Fact]
    public async Task It_looks_at_once_then_again_only_after_the_interval_so_an_address_added_at_the_provider_later_is_picked_up()
    {
        var adopted = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        var resolver = Resolver();
        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 0, 1), await resolver.RunIfDueAsync(default));

        _accounts.Addresses["kc-ann"] = "ann@example.org";
        _now = Start + EntryAddressResolver.LookInterval - TimeSpan.FromSeconds(1);
        Assert.Equal(AddressResolutionCheck.NotDue, (await resolver.RunIfDueAsync(default)).Check);
        Assert.Null(_store.Get(adopted.Id).Email);

        _now = Start + EntryAddressResolver.LookInterval;
        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 1, 0), await resolver.RunIfDueAsync(default));
        Assert.Equal("ann@example.org", _store.Get(adopted.Id).Email);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_is_tried_again_after_the_retry_interval_and_what_was_recorded_stays()
    {
        var ann = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        var bob = _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-bob");
        _accounts.Addresses["kc-ann"] = "ann@example.org";
        _accounts.Addresses["kc-bob"] = "bob@example.org";
        _accounts.FailsOn = "kc-bob";
        var resolver = Resolver();

        var outcome = await resolver.RunIfDueAsync(default);

        Assert.Equal((AddressResolutionCheck.Failed, JobErrorCodes.IdentityUnavailable, 1), (outcome.Check, outcome.ErrorCode, outcome.Recorded));
        Assert.Equal("ann@example.org", _store.Get(ann.Id).Email);

        _accounts.FailsOn = null;
        _now = Start + EntryAddressResolver.RetryInterval - TimeSpan.FromSeconds(1);
        Assert.Equal(AddressResolutionCheck.NotDue, (await resolver.RunIfDueAsync(default)).Check);
        _now = Start + EntryAddressResolver.RetryInterval;
        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 1, 0), await resolver.RunIfDueAsync(default));
        Assert.Equal("bob@example.org", _store.Get(bob.Id).Email);
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_is_the_callers_to_report_and_is_not_read_again_before_the_retry_interval()
    {
        _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        _accounts.Addresses["kc-ann"] = "ann@example.org";
        _store.ListFails = new InvalidOperationException("database down");
        var resolver = Resolver();

        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.RunIfDueAsync(default));
        _store.ListFails = null;
        Assert.Equal(AddressResolutionCheck.NotDue, (await resolver.RunIfDueAsync(default)).Check);
        _now = Start + EntryAddressResolver.RetryInterval;
        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 1, 0), await resolver.RunIfDueAsync(default));
    }

    [Fact]
    public async Task A_worker_without_provider_access_asks_nothing_and_stops_looking()
    {
        _store.Add(null, UserStatus.Active, AccessRole.User, Realm, "kc-ann");
        _accounts.Missing = true;
        var resolver = Resolver();

        Assert.Equal(AddressResolutionCheck.NothingToAsk, (await resolver.RunIfDueAsync(default)).Check);
        _now = Start + EntryAddressResolver.LookInterval + EntryAddressResolver.LookInterval;
        Assert.Equal(AddressResolutionCheck.NotDue, (await resolver.RunIfDueAsync(default)).Check);
        Assert.Single(_accounts.Asked);
    }

    [Fact]
    public async Task One_look_asks_about_a_bounded_number_of_entries()
    {
        for (var i = 0; i < EntryAddressResolver.MaxPerLook + 5; i++) _store.Add(null, UserStatus.Active, AccessRole.User, Realm, $"kc-{i:D4}");

        var outcome = await Resolver().RunIfDueAsync(default);

        Assert.Equal(EntryAddressResolver.MaxPerLook, _accounts.Asked.Count);
        Assert.Equal(new AddressResolution(AddressResolutionCheck.Looked, 0, EntryAddressResolver.MaxPerLook), outcome);
    }

    private EntryAddressResolver Resolver() => new(_store, _accounts, new Clock(() => _now));

    private sealed class Clock(Func<DateTimeOffset> now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now();
    }

    private sealed class Accounts : IInvitationAccounts
    {
        public Dictionary<string, string> Addresses { get; } = [];

        public List<string> Asked { get; } = [];

        public string? FailsOn { get; set; }

        public bool Missing { get; set; }

        public bool Issues(string issuer) => issuer == Realm;

        public Task<string?> FindAddressAsync(string subject, CancellationToken cancellationToken)
        {
            Asked.Add(subject);
            if (Missing) throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "no access");
            if (subject == FailsOn) throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "down");
            return Task.FromResult(Addresses.GetValueOrDefault(subject));
        }

        public Task<InvitationAccount?> FindAsync(string address, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string> CreateAsync(string address, string temporaryPassword, Guid entryId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetTemporaryPasswordAsync(string accountId, string temporaryPassword, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
