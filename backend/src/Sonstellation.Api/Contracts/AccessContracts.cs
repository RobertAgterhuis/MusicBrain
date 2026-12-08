namespace Sonstellation.Api.Contracts;

/// <summary>D-60 / D-64: what the user list gives the signed-in caller. hasAccess false = not on the list or disabled (the answer does not say which); role and rights are then empty.</summary>
public sealed record AccessResponse(bool HasAccess, string? Role, IReadOnlyList<string> Rights);

/// <summary>D-60: one entry of the user list. email is null for somebody who was on the installation before the list existed; account says how far the worker is with an invited person's sign-in account: none, pending, created, linked or failed (accountError then holds a code).</summary>
public sealed record ListedUserDto(
    Guid Id,
    string? Email,
    string Status,
    string Role,
    string Account,
    string? AccountError,
    string? InvitedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ActivatedAt,
    [property: System.ComponentModel.Description("This entry is the caller's own: its role and status cannot be changed by the caller (rule access-guard-v1).")]
    bool IsYou,
    [property: System.ComponentModel.Description("The only active administrator: cannot be removed, disabled or given another role.")]
    bool IsLastAdministrator);

/// <summary>D-60: the role × right table as the installation applies it (rule rights-matrix-v1), for the read-only matrix on the screen.</summary>
public sealed record RoleRightsDto(string Role, IReadOnlyList<string> Rights);

/// <summary>D-60: the user list, the matrix and how invitations work here: createsAccounts true = the worker makes the sign-in account and the inviter gets a one-time temporary password; false = the provider's own sign-up, the entry is the invitation.</summary>
public sealed record UserListResponse(IReadOnlyList<ListedUserDto> Users, IReadOnlyList<RoleRightsDto> Matrix, IReadOnlyList<string> AllRights, string Provider, bool CreatesAccounts);

/// <summary>D-60: invite somebody by e-mail address with a role (user, data-manager or administrator).</summary>
public sealed record InviteUserRequest(string? Email, string? Role);

/// <summary>D-60: the new entry and, where the worker creates the account, the temporary password — shown once, never stored in the clear, to be changed at the first sign-in.</summary>
public sealed record InvitedUserResponse(ListedUserDto User, string? TemporaryPassword);

/// <summary>D-60: the role to give an entry.</summary>
public sealed record UserRoleRequest(string? Role);

/// <summary>D-60: active or disabled.</summary>
public sealed record UserStatusRequest(string? Status);
