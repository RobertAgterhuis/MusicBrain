using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;

namespace Sonstellation.Application.Tests;

/// <summary>
/// What the user list says about a test's caller, without a list: a signed-in caller has the given role (read when asked, so a test may
/// change it), anybody else has nothing. The real resolver has its own tests (<see cref="CallerAccessResolverTests"/>).
/// </summary>
internal sealed class TestAccess(ICurrentUser user, Func<AccessRole?> role) : ICallerAccess
{
    public List<AccessRight> Asked { get; } = [];

    public static TestAccess Of(ICurrentUser user, AccessRole? role = AccessRole.User) => new(user, () => role);

    public static TestAccess Of(ICurrentUser user, Func<AccessRole?> role) => new(user, role);

    /// <summary>Administrator when <paramref name="administrator"/>, else an ordinary user.</summary>
    public static TestAccess Of(ICurrentUser user, bool administrator) => Of(user, administrator ? AccessRole.Administrator : AccessRole.User);

    public Task<CallerAccess> GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult(user.IsAuthenticated && role() is { } r ? new CallerAccess(r, false) : CallerAccess.None);

    public Task<UserEntry?> EntryAsync(CancellationToken cancellationToken) => Task.FromResult<UserEntry?>(null);

    public async Task<Actor> RequireAsync(AccessRight right, CancellationToken cancellationToken)
    {
        Asked.Add(right);
        var access = await GetAsync(cancellationToken);
        if (!access.Has(right) || string.IsNullOrEmpty(user.Subject)) throw new AccessDeniedException(right, !access.HasAccess);
        return new Actor(user.Subject, user.Name);
    }
}
