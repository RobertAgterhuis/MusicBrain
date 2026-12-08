using Sonstellation.Domain.Access;

namespace Sonstellation.Domain.Tests;

/// <summary>
/// Critical tier (D-60, D-64, ADR 0021): the rights matrix, the user list's states, who has access, the guards on changing access, how an
/// invitation is bound at the first sign-in, and the temporary password. Each condition is shown to decide on its own (MC/DC).
/// </summary>
public sealed class AccessRulesTests
{
    private static readonly AccessRight[] Every = Enum.GetValues<AccessRight>();

    // --- rights-matrix-v1 -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_matrix_is_exactly_this_table()
    {
        var expected = new Dictionary<AccessRole, AccessRight[]>
        {
            [AccessRole.User] = [AccessRight.UseApp],
            [AccessRole.DataManager] = [AccessRight.UseApp, AccessRight.RunDataUpdates, AccessRight.RunMaintenance],
            [AccessRole.Administrator] =
            [
                AccessRight.UseApp, AccessRight.ManageUsers, AccessRight.ChangeSettings, AccessRight.RunDataUpdates, AccessRight.RunMaintenance,
                AccessRight.SeeAudit, AccessRight.HandleDeletedAccounts,
            ],
        };
        foreach (var role in Enum.GetValues<AccessRole>())
        {
            foreach (var right in Every)
            {
                Assert.Equal(expected[role].Contains(right), RightsMatrix.Allows(role, right));
            }

            Assert.Equal(expected[role], RightsMatrix.RightsOf(role));
        }
    }

    [Fact]
    public void A_role_or_right_the_matrix_does_not_name_is_denied()
    {
        // Deny by default: a right added to the enum tomorrow is nobody's until the table names it.
        Assert.False(RightsMatrix.Allows(AccessRole.Administrator, (AccessRight)999));
        Assert.False(RightsMatrix.Allows((AccessRole)999, AccessRight.UseApp));
    }

    [Fact]
    public void The_administrator_has_every_right_that_exists() =>
        Assert.Equal(Every, RightsMatrix.RightsOf(AccessRole.Administrator));

    // --- user-list-v1 -----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(UserStatus.Invited, UserListEvent.FirstSignIn, UserStatus.Active)]
    [InlineData(UserStatus.Active, UserListEvent.Disable, UserStatus.Disabled)]
    [InlineData(UserStatus.Disabled, UserListEvent.Enable, UserStatus.Active)]
    public void The_list_moves_only_along_these_lines(UserStatus from, UserListEvent what, UserStatus to) =>
        Assert.Equal(to, UserList.Next(from, what));

    [Theory]
    [InlineData(UserStatus.Invited, UserListEvent.Disable)] // an invitation is removed, not disabled
    [InlineData(UserStatus.Invited, UserListEvent.Enable)]
    [InlineData(UserStatus.Active, UserListEvent.FirstSignIn)]
    [InlineData(UserStatus.Active, UserListEvent.Enable)]
    [InlineData(UserStatus.Disabled, UserListEvent.FirstSignIn)] // a later sign-in never switches a disabled user back on
    [InlineData(UserStatus.Disabled, UserListEvent.Disable)]
    [InlineData(UserStatus.Active, (UserListEvent)99)]
    public void Every_other_move_is_refused(UserStatus from, UserListEvent what) => Assert.Null(UserList.Next(from, what));

    // --- access-v1 --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_active_entry_gives_its_role()
    {
        var access = AccessRules.Resolve(authenticated: true, breakGlassRole: false, UserStatus.Active, AccessRole.DataManager);
        Assert.True(access.HasAccess);
        Assert.Equal(AccessRole.DataManager, access.Role);
        Assert.False(access.BreakGlass);
        Assert.True(access.Has(AccessRight.RunDataUpdates));
        Assert.False(access.Has(AccessRight.ManageUsers));
    }

    [Theory]
    [InlineData(false, UserStatus.Active, AccessRole.Administrator)] // no validated token
    [InlineData(true, UserStatus.Invited, AccessRole.Administrator)] // not signed in for the first time yet
    [InlineData(true, UserStatus.Disabled, AccessRole.Administrator)]
    [InlineData(true, null, null)] // signed in at the provider, not on the list
    [InlineData(true, UserStatus.Active, null)] // an entry without a role gives nothing
    public void Without_a_token_or_an_active_entry_there_is_no_access(bool authenticated, UserStatus? status, AccessRole? role)
    {
        var access = AccessRules.Resolve(authenticated, breakGlassRole: false, status, role);
        Assert.Equal(CallerAccess.None, access);
        Assert.False(access.HasAccess);
        Assert.All(Every, right => Assert.False(access.Has(right)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(UserStatus.Disabled, AccessRole.User)]
    [InlineData(UserStatus.Active, AccessRole.User)]
    public void The_break_glass_role_is_an_administrator_whatever_the_list_says(UserStatus? status, AccessRole? role)
    {
        var access = AccessRules.Resolve(authenticated: true, breakGlassRole: true, status, role);
        Assert.Equal(new CallerAccess(AccessRole.Administrator, BreakGlass: true), access);
        Assert.All(Every, right => Assert.True(access.Has(right)));
    }

    [Fact]
    public void The_break_glass_role_without_a_validated_token_is_nothing() =>
        Assert.Equal(CallerAccess.None, AccessRules.Resolve(authenticated: false, breakGlassRole: true, UserStatus.Active, AccessRole.Administrator));

    // --- access-guard-v1 --------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AccessChange.SetRole, AccessRole.Administrator)]
    [InlineData(AccessChange.SetRole, AccessRole.User)]
    [InlineData(AccessChange.Disable, null)]
    [InlineData(AccessChange.Enable, null)]
    [InlineData(AccessChange.Remove, null)]
    public void Nobody_changes_their_own_access(AccessChange change, AccessRole? newRole)
    {
        // Also with other administrators around, and also when the change would give more.
        Assert.Equal(GuardVerdict.OwnAccess, AccessGuard.Check(true, UserStatus.Active, AccessRole.User, change, newRole, otherActiveAdministrators: 5));
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.Check(false, UserStatus.Active, AccessRole.User, change, newRole, otherActiveAdministrators: 5));
    }

    [Theory]
    [InlineData(AccessChange.Disable, null)]
    [InlineData(AccessChange.Remove, null)]
    [InlineData(AccessChange.SetRole, AccessRole.User)]
    [InlineData(AccessChange.SetRole, AccessRole.DataManager)]
    [InlineData(AccessChange.SetRole, null)]
    public void The_last_active_administrator_is_never_removed_disabled_or_demoted(AccessChange change, AccessRole? newRole)
    {
        Assert.Equal(GuardVerdict.LastAdministrator,
            AccessGuard.Check(false, UserStatus.Active, AccessRole.Administrator, change, newRole, otherActiveAdministrators: 0));
        // One other active administrator is enough.
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.Check(false, UserStatus.Active, AccessRole.Administrator, change, newRole, otherActiveAdministrators: 1));
        // A count that cannot be right is read as "none".
        Assert.Equal(GuardVerdict.LastAdministrator,
            AccessGuard.Check(false, UserStatus.Active, AccessRole.Administrator, change, newRole, otherActiveAdministrators: -1));
    }

    [Theory]
    [InlineData(UserStatus.Active, AccessRole.Administrator, AccessChange.SetRole, AccessRole.Administrator)] // stays an administrator
    [InlineData(UserStatus.Active, AccessRole.Administrator, AccessChange.Enable, null)]
    [InlineData(UserStatus.Active, AccessRole.Administrator, (AccessChange)99, null)]
    [InlineData(UserStatus.Invited, AccessRole.Administrator, AccessChange.Remove, null)] // never signed in: not an active administrator
    [InlineData(UserStatus.Disabled, AccessRole.Administrator, AccessChange.Remove, null)]
    [InlineData(UserStatus.Active, AccessRole.DataManager, AccessChange.Remove, null)]
    [InlineData(UserStatus.Active, AccessRole.User, AccessChange.Disable, null)]
    public void Changes_that_take_no_active_administrator_away_are_allowed_with_none_other(
        UserStatus status, AccessRole role, AccessChange change, AccessRole? newRole) =>
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.Check(false, status, role, change, newRole, otherActiveAdministrators: 0));

    [Fact]
    public void The_last_active_administrator_cannot_delete_their_own_account_either()
    {
        Assert.Equal(GuardVerdict.LastAdministrator, AccessGuard.CheckLeaving(UserStatus.Active, AccessRole.Administrator, 0));
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.CheckLeaving(UserStatus.Active, AccessRole.Administrator, 1));
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.CheckLeaving(UserStatus.Active, AccessRole.User, 0));
        Assert.Equal(GuardVerdict.Allowed, AccessGuard.CheckLeaving(UserStatus.Disabled, AccessRole.Administrator, 0));
    }

    // --- invitation-binding-v1 --------------------------------------------------------------------------------------------------------

    [Fact]
    public void Each_provider_kind_has_its_own_way_to_bind_and_only_keycloak_gets_accounts_made()
    {
        Assert.Equal(BindingMode.Subject, IdentityProviders.Binding(IdentityProviderKind.Keycloak));
        Assert.Equal(BindingMode.VerifiedAddress, IdentityProviders.Binding(IdentityProviderKind.EntraExternalId));
        Assert.True(IdentityProviders.CreatesAccounts(IdentityProviderKind.Keycloak));
        Assert.False(IdentityProviders.CreatesAccounts(IdentityProviderKind.EntraExternalId));
        Assert.Throws<ArgumentOutOfRangeException>(() => IdentityProviders.Binding((IdentityProviderKind)99));
    }

    [Fact]
    public void An_invitation_is_bound_by_the_recorded_subject_only_where_the_installation_made_the_account()
    {
        Assert.True(InvitationBinding.BindsBySubject(BindingMode.Subject));
        Assert.False(InvitationBinding.BindsBySubject(BindingMode.VerifiedAddress));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    [InlineData("TRUE")]
    public void An_address_the_token_proves_verified_is_trusted(string proof) =>
        Assert.Equal("ada@example.org", InvitationBinding.TrustedAddress(BindingMode.VerifiedAddress, " Ada@Example.ORG ", proof, providerVerifiesAddress: false));

    [Fact]
    public void An_address_is_trusted_without_a_proof_claim_only_when_the_operator_states_the_provider_verifies_every_address() =>
        Assert.Equal("ada@example.org", InvitationBinding.TrustedAddress(BindingMode.VerifiedAddress, "ada@example.org", null, providerVerifiesAddress: true));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData(" true")]
    public void An_address_without_proof_is_never_trusted(string? proof) =>
        Assert.Null(InvitationBinding.TrustedAddress(BindingMode.VerifiedAddress, "ada@example.org", proof, providerVerifiesAddress: false));

    [Fact]
    public void An_address_is_never_trusted_where_invitations_are_bound_by_subject()
    {
        // Keycloak mode: a verified e-mail claim, even with the operator's statement, binds nothing.
        Assert.Null(InvitationBinding.TrustedAddress(BindingMode.Subject, "ada@example.org", "true", providerVerifiesAddress: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-address")]
    [InlineData("two@signs@example.org")]
    [InlineData("ada@localhost")]
    [InlineData("ada​@example.org")]
    public void A_claim_that_is_no_address_is_no_address_whatever_the_proof(string? claim) =>
        Assert.Null(InvitationBinding.TrustedAddress(BindingMode.VerifiedAddress, claim, "true", providerVerifiesAddress: true));

    [Fact]
    public void A_list_address_is_trimmed_lower_case_and_at_most_254_characters()
    {
        Assert.Equal("ada.lovelace+maps@example.org", ListAddress.Normalise("  Ada.Lovelace+Maps@Example.org "));
        var local = new string('a', 64);
        var longest = $"{local}@{new string('b', 63)}.{new string('c', 63)}.{new string('d', 57)}.org";
        Assert.Equal(254, longest.Length);
        Assert.Equal(longest, ListAddress.Normalise(longest));
        Assert.Null(ListAddress.Normalise($"{local}@{new string('b', 63)}.{new string('c', 63)}.{new string('d', 58)}.org"));
        Assert.Null(ListAddress.Normalise(null));
    }

    // --- list-address-v1 ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_entry_that_has_an_address_keeps_it_whoever_holds_the_other_one()
    {
        Assert.Equal(AddressVerdict.Unchanged, ListAddressRecord.Decide(hasAddress: true, "kc-ann", null));
        Assert.Equal(AddressVerdict.Unchanged, ListAddressRecord.Decide(hasAddress: true, "kc-ann", new AddressHolder(UserStatus.Invited, false, null)));
    }

    [Fact]
    public void An_address_nobody_holds_is_recorded() =>
        Assert.Equal(AddressVerdict.Record, ListAddressRecord.Decide(hasAddress: false, "kc-ann", null));

    [Theory]
    // An invitation nobody used, with no account yet or with this very account: the same person, asked twice.
    [InlineData(UserStatus.Invited, false, null, AddressVerdict.ReplaceInvitation)]
    [InlineData(UserStatus.Invited, false, "kc-ann", AddressVerdict.ReplaceInvitation)]
    // An invitation that waits for another account is somebody else as far as the list can tell.
    [InlineData(UserStatus.Invited, false, "kc-bob", AddressVerdict.Conflict)]
    // A bound entry is a person with access and data: never removed for an address, whatever its status or subject.
    [InlineData(UserStatus.Invited, true, null, AddressVerdict.Conflict)]
    [InlineData(UserStatus.Active, true, "kc-bob", AddressVerdict.Conflict)]
    [InlineData(UserStatus.Active, false, null, AddressVerdict.Conflict)]
    [InlineData(UserStatus.Disabled, false, "kc-ann", AddressVerdict.Conflict)]
    [InlineData(UserStatus.Active, true, "kc-ann", AddressVerdict.Conflict)]
    public void An_address_somebody_holds_is_taken_over_only_from_an_unused_invitation_for_the_same_person(
        UserStatus status, bool bound, string? holderSubject, AddressVerdict expected) =>
        Assert.Equal(expected, ListAddressRecord.Decide(hasAddress: false, "kc-ann", new AddressHolder(status, bound, holderSubject)));

    [Fact]
    public void Subjects_are_compared_exactly_and_an_entry_without_a_subject_matches_only_an_invitation_without_one()
    {
        Assert.Equal(AddressVerdict.Conflict, ListAddressRecord.Decide(false, "kc-ann", new AddressHolder(UserStatus.Invited, false, "KC-ANN")));
        Assert.Equal(AddressVerdict.Conflict, ListAddressRecord.Decide(false, null, new AddressHolder(UserStatus.Invited, false, "kc-ann")));
        Assert.Equal(AddressVerdict.ReplaceInvitation, ListAddressRecord.Decide(false, null, new AddressHolder(UserStatus.Invited, false, null)));
        Assert.Equal("list-address-v1", ListAddressRecord.Version);
    }

    // --- temporary-password-v1 --------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_temporary_password_is_four_groups_of_five_unambiguous_characters_from_twenty_random_bytes()
    {
        var entropy = Enumerable.Range(0, TemporaryPassword.EntropyBytes).Select(i => (byte)i).ToArray();
        // Each byte picks one of 32 characters by its low five bits; no 0/O and no 1/I.
        Assert.Equal("23456-789AB-CDEFG-HJKLM", TemporaryPassword.From(entropy));
        Assert.Equal(20, TemporaryPassword.EntropyBytes);
        Assert.Equal(32, TemporaryPassword.Alphabet.Length);
        Assert.Equal(TemporaryPassword.Alphabet.Length, TemporaryPassword.Alphabet.Distinct().Count());
        Assert.DoesNotContain(TemporaryPassword.Alphabet, c => "01IO".Contains(c, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_low_five_bits_of_a_byte_count_and_the_last_character_is_reachable()
    {
        var high = Enumerable.Repeat((byte)0xFF, TemporaryPassword.EntropyBytes).ToArray();
        Assert.Equal("ZZZZZ-ZZZZZ-ZZZZZ-ZZZZZ", TemporaryPassword.From(high));
        var wrapped = Enumerable.Repeat((byte)0x20, TemporaryPassword.EntropyBytes).ToArray();
        Assert.Equal("22222-22222-22222-22222", TemporaryPassword.From(wrapped));
    }

    [Theory]
    [InlineData(19)]
    [InlineData(21)]
    [InlineData(0)]
    public void Any_other_amount_of_randomness_is_refused(int count) =>
        Assert.Throws<ArgumentException>(() => TemporaryPassword.From(new byte[count]));

    // --- wire names -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Roles_statuses_and_rights_have_stable_names_and_parse_back()
    {
        Assert.Equal(["user", "data-manager", "administrator"], Enum.GetValues<AccessRole>().Select(AccessNames.Of));
        Assert.Equal(["invited", "active", "disabled"], Enum.GetValues<UserStatus>().Select(AccessNames.Of));
        Assert.Equal(
            ["use-app", "manage-users", "change-settings", "run-data-updates", "run-maintenance", "see-audit", "handle-deleted-accounts"],
            Every.Select(AccessNames.Of));
        foreach (var role in Enum.GetValues<AccessRole>()) Assert.Equal(role, AccessNames.ParseRole(AccessNames.Of(role)));
        foreach (var status in Enum.GetValues<UserStatus>()) Assert.Equal(status, AccessNames.ParseStatus(AccessNames.Of(status)));
        Assert.Null(AccessNames.ParseRole("Administrator"));
        Assert.Null(AccessNames.ParseRole(null));
        Assert.Null(AccessNames.ParseStatus("gone"));
        Assert.Null(AccessNames.ParseStatus(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessNames.Of((AccessRole)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessNames.Of((UserStatus)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessNames.Of((AccessRight)99));
    }

    [Theory]
    [InlineData("keycloak", IdentityProviderKind.Keycloak)]
    [InlineData("entra-external-id", IdentityProviderKind.EntraExternalId)]
    public void A_provider_kind_is_named_in_configuration(string name, IdentityProviderKind kind) =>
        Assert.Equal(kind, IdentityProviders.Parse(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Keycloak")]
    [InlineData("entra")]
    public void An_unknown_provider_kind_is_no_kind(string? name) => Assert.Null(IdentityProviders.Parse(name));

    [Theory]
    [InlineData(Admin.AuditAction.UserInvited)]
    [InlineData(Admin.AuditAction.UserRoleChanged)]
    [InlineData(Admin.AuditAction.UserDisabled)]
    [InlineData(Admin.AuditAction.UserEnabled)]
    [InlineData(Admin.AuditAction.UserRemoved)]
    [InlineData(Admin.AuditAction.UserFirstSignIn)]
    [InlineData(Admin.AuditAction.UserPasswordReissued)]
    [InlineData(Admin.AuditAction.UserAdopted)]
    [InlineData(Admin.AuditAction.UserAddressRecorded)]
    public void A_change_of_the_user_list_is_audited_by_entry_id_never_by_address(Admin.AuditAction action)
    {
        var (id, entry, at) = (Guid.NewGuid(), Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa"), new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var actor = new Admin.Actor("sub-1", "Somebody");

        var audit = Admin.AuditEntry.UserList(id, at, actor, action, entry, "user", "administrator");

        Assert.Equal(new Admin.AuditEntry(id, at, actor, action, "user:0193c4b2-0000-7000-8000-0000000000aa", "user", "administrator"), audit);
    }

    [Fact]
    public void Nobody_is_no_break_glass_account() =>
        Assert.Equal((false, false, (AccessRole?)null), (CallerAccess.None.BreakGlass, CallerAccess.None.HasAccess, CallerAccess.None.Role));

    [Theory]
    [InlineData(IdentityProviderKind.Keycloak, "keycloak")]
    [InlineData(IdentityProviderKind.EntraExternalId, "entra-external-id")]
    public void A_provider_kind_has_the_name_it_is_read_from(IdentityProviderKind kind, string name)
    {
        Assert.Equal(name, IdentityProviders.Name(kind));
        Assert.Equal(kind, IdentityProviders.Parse(IdentityProviders.Name(kind)));
    }

    [Fact]
    public void An_unknown_provider_kind_has_no_name() =>
        Assert.Contains("Unknown provider kind.", Assert.Throws<ArgumentOutOfRangeException>(() => IdentityProviders.Name((IdentityProviderKind)99)).Message, StringComparison.Ordinal);

    [Fact]
    public void A_refused_entropy_length_says_how_many_bytes_it_takes() =>
        Assert.Contains("20 random bytes", Assert.Throws<ArgumentException>(() => TemporaryPassword.From(new byte[19])).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(Admin.AuditAction.SettingChanged)]
    [InlineData(Admin.AuditAction.InstallationAdopted)]
    public void Another_action_is_not_a_user_list_change(Admin.AuditAction action) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Admin.AuditEntry.UserList(Guid.NewGuid(), DateTimeOffset.UnixEpoch, new Admin.Actor("s", null), action, Guid.NewGuid(), null, null));
}
