using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Infrastructure.Access;

namespace Sonstellation.Api.Endpoints;

/// <summary>D-60 / D-64: what the user list gives the caller. The one endpoint a signed-in person without access may call — it is how the web tier knows to show the "no access" page.</summary>
internal static class AccessEndpoints
{
    public static RouteGroupBuilder MapAccess(this RouteGroupBuilder api)
    {
        api.MapGet("/access", GetAccess).WithName("getAccess").WithTags("Access")
            .WithSummary("What the user list gives the signed-in caller: access or not, the role and its rights (D-60). A first sign-in binds an invitation.")
            .RequireAuthorization(AccessAuthorizationExtensions.AuthenticatedPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        return api;
    }

    private static async Task<Ok<AccessResponse>> GetAccess(ICallerAccess access, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var caller = await access.GetAsync(ct);
        return TypedResults.Ok(new AccessResponse(caller.HasAccess, caller.Role is { } role ? AccessNames.Of(role) : null, Rights(caller)));
    }

    public static string RoleName(CallerAccess access) =>
        access.Role is { } role ? AccessNames.Of(role) : throw new InvalidOperationException("A caller without access has no role.");

    public static IReadOnlyList<string> Rights(CallerAccess access) =>
        access.Role is { } role ? [.. RightsMatrix.RightsOf(role).Select(AccessNames.Of)] : [];
}

/// <summary>D-60: the screen "Users and rights". Every operation needs the right manage-users; the application layer checks it again and keeps the guards (rule access-guard-v1). Mapped inside the admin group (no-store).</summary>
internal static class UserEndpoints
{
    public const string AlreadyListedCode = "already_listed";
    public const string OwnAccessCode = "own_access";
    public const string LastAdministratorCode = "last_administrator";
    public const string NotApplicableCode = "not_applicable";

    public static RouteGroupBuilder MapUsers(this RouteGroupBuilder admin)
    {
        var users = admin.MapGroup("/users").RequireRight(AccessRight.ManageUsers);
        users.MapGet("", List).WithName("listUsers")
            .WithSummary("The user list with each entry's status and role, and the rights matrix (D-60).");
        users.MapPost("", Invite).WithName("inviteUser")
            .WithSummary("Invite somebody by e-mail address with a role (D-60). Where the worker creates the account the answer carries a temporary password, once. 409 already_listed.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        users.MapPut("/{userId:guid}/role", SetRole).WithName("setUserRole")
            .WithSummary("Change an entry's role (audited). 409 own_access for the caller's own entry, last_administrator for the only active administrator.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        users.MapPut("/{userId:guid}/status", SetStatus).WithName("setUserStatus")
            .WithSummary("Disable or enable an entry (audited): a disabled user has no access, their own data is kept. 409 as for the role.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        users.MapDelete("/{userId:guid}", Remove).WithName("removeUser")
            .WithSummary("Remove an entry from the list (audited): no access any more; the sign-in account and the person's own data are not touched. 409 as for the role.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        users.MapPost("/{userId:guid}/password", Reissue).WithName("reissueUserPassword")
            .WithSummary("A new temporary password for an invitation that was never used (audited); shown once. 409 not_applicable for anything else.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        return admin;
    }

    private static async Task<Ok<UserListResponse>> List(UserAdministrationService users, CancellationToken ct)
    {
        var view = await users.ListAsync(ct);
        return TypedResults.Ok(new UserListResponse(
            [.. view.Users.Select(ToDto)],
            [.. Enum.GetValues<AccessRole>().Select(role => new RoleRightsDto(AccessNames.Of(role), [.. RightsMatrix.RightsOf(role).Select(AccessNames.Of)]))],
            [.. Enum.GetValues<AccessRight>().Select(AccessNames.Of)],
            IdentityProviders.Name(view.Provider), IdentityProviders.CreatesAccounts(view.Provider)));
    }

    private static async Task<Results<Created<InvitedUserResponse>, ValidationProblem, ProblemHttpResult>> Invite(
        UserAdministrationService users, InviteUserRequest request, CancellationToken ct) =>
        await users.InviteAsync(request.Email, request.Role, ct) switch
        {
            InviteResult.Invalid invalid => PhaseZero.Invalid(invalid.Field, invalid.Code),
            InviteResult.AlreadyListed => Conflict(AlreadyListedCode, "Already on the list.", "This address is on the user list already."),
            InviteResult.Invited invited => TypedResults.Created((string?)null,
                new InvitedUserResponse(ToDto(new ListedUser(invited.Entry, false, false)), invited.TemporaryPassword)),
            _ => throw new InvalidOperationException("Unknown invitation outcome."),
        };

    private static async Task<Results<Ok<ListedUserDto>, ValidationProblem, NotFound, ProblemHttpResult>> SetRole(
        UserAdministrationService users, Guid userId, UserRoleRequest request, CancellationToken ct)
    {
        if (AccessNames.ParseRole(request.Role) is not { } role) return PhaseZero.Invalid("role", "One of: user, data-manager, administrator.");
        return Changed(await users.SetRoleAsync(userId, role, ct));
    }

    private static async Task<Results<Ok<ListedUserDto>, ValidationProblem, NotFound, ProblemHttpResult>> SetStatus(
        UserAdministrationService users, Guid userId, UserStatusRequest request, CancellationToken ct) =>
        AccessNames.ParseStatus(request.Status) switch
        {
            UserStatus.Active => Changed(await users.EnableAsync(userId, ct)),
            UserStatus.Disabled => Changed(await users.DisableAsync(userId, ct)),
            _ => PhaseZero.Invalid("status", "One of: active, disabled."),
        };

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Remove(UserAdministrationService users, Guid userId, CancellationToken ct)
    {
        var result = await users.RemoveAsync(userId, ct);
        return result.Outcome switch
        {
            EntryChangeOutcome.Changed => TypedResults.NoContent(),
            EntryChangeOutcome.NotFound => TypedResults.NotFound(),
            _ => Refused(result.Outcome),
        };
    }

    private static async Task<Results<Ok<InvitedUserResponse>, NotFound, ProblemHttpResult>> Reissue(
        UserAdministrationService users, Guid userId, CancellationToken ct) =>
        await users.ReissueAsync(userId, ct) switch
        {
            ReissueResult.NotFound => TypedResults.NotFound(),
            ReissueResult.NotApplicable => Refused(EntryChangeOutcome.NotApplicable),
            ReissueResult.Reissued reissued => TypedResults.Ok(
                new InvitedUserResponse(ToDto(new ListedUser(reissued.Entry, false, false)), reissued.TemporaryPassword)),
            _ => throw new InvalidOperationException("Unknown reissue outcome."),
        };

    private static Results<Ok<ListedUserDto>, ValidationProblem, NotFound, ProblemHttpResult> Changed(EntryChangeResult result) => result.Outcome switch
    {
        EntryChangeOutcome.Changed or EntryChangeOutcome.Unchanged when result.Entry is { } entry => TypedResults.Ok(ToDto(new ListedUser(entry, false, false))),
        EntryChangeOutcome.NotFound => TypedResults.NotFound(),
        _ => Refused(result.Outcome),
    };

    private static ProblemHttpResult Refused(EntryChangeOutcome outcome) => outcome switch
    {
        EntryChangeOutcome.OwnAccess => Conflict(OwnAccessCode, "Not your own access.", "Nobody changes their own role or status; ask another administrator."),
        EntryChangeOutcome.LastAdministrator => Conflict(LastAdministratorCode, "The last administrator stays.",
            "This is the only active administrator. Make somebody else an administrator first."),
        _ => Conflict(NotApplicableCode, "Not possible for this entry.", "The entry's status does not allow this."),
    };

    private static ProblemHttpResult Conflict(string code, string title, string detail) => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict, title: title, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static ListedUserDto ToDto(ListedUser u) => new(u.Entry.Id, u.Entry.Email, AccessNames.Of(u.Entry.Status), AccessNames.Of(u.Entry.Role),
        PostgresAccessStore.Name(u.Entry.Account), u.Entry.AccountError, u.Entry.InvitedBy, u.Entry.CreatedAt, u.Entry.ActivatedAt, u.IsYou,
        u.IsLastAdministrator);
}
