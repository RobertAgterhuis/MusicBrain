using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Sonstellation.Api.Authorization;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-60 (ADR 0021): the handler behind every endpoint's right, at the two edges the pipeline never reaches — a principal without any
/// identity, and no request in scope. Neither may open anything by accident.
/// </summary>
public sealed class RightHandlerTests
{
    private sealed class Access(CallerAccess answer) : ICallerAccess
    {
        public List<CancellationToken> Asked { get; } = [];

        public Task<CallerAccess> GetAsync(CancellationToken cancellationToken)
        {
            Asked.Add(cancellationToken);
            return Task.FromResult(answer);
        }

        public Task<UserEntry?> EntryAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Actor> RequireAsync(AccessRight right, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static async Task<bool> SucceedsAsync(ICallerAccess access, ClaimsPrincipal user, HttpContext? request)
    {
        var requirement = new RightRequirement(AccessRight.ManageUsers);
        var context = new AuthorizationHandlerContext([requirement], user, resource: null);
        await new RightHandler(access, new HttpContextAccessor { HttpContext = request }).HandleAsync(context);
        return context.HasSucceeded;
    }

    private static ClaimsPrincipal SignedIn() => new(new ClaimsIdentity([new Claim("sub", "s-1")], authenticationType: "test"));

    [Fact]
    public async Task A_principal_without_an_identity_gets_nothing_and_the_list_is_not_even_asked()
    {
        var access = new Access(new CallerAccess(AccessRole.Administrator, BreakGlass: false));

        Assert.False(await SucceedsAsync(access, new ClaimsPrincipal(), new DefaultHttpContext()));
        Assert.False(await SucceedsAsync(access, new ClaimsPrincipal(new ClaimsIdentity()), new DefaultHttpContext()));
        Assert.Empty(access.Asked);
    }

    [Fact]
    public async Task Without_a_request_in_scope_the_list_still_decides()
    {
        var administrator = new Access(new CallerAccess(AccessRole.Administrator, BreakGlass: false));
        var user = new Access(new CallerAccess(AccessRole.User, BreakGlass: false));

        Assert.True(await SucceedsAsync(administrator, SignedIn(), request: null));
        Assert.False(await SucceedsAsync(user, SignedIn(), request: null));
        Assert.False(await SucceedsAsync(new Access(CallerAccess.None), SignedIn(), request: null));
        Assert.Equal([CancellationToken.None], administrator.Asked);
    }

    [Fact]
    public async Task With_a_request_the_question_ends_when_the_request_does()
    {
        using var aborted = new CancellationTokenSource();
        var access = new Access(new CallerAccess(AccessRole.Administrator, BreakGlass: false));

        Assert.True(await SucceedsAsync(access, SignedIn(), new DefaultHttpContext { RequestAborted = aborted.Token }));
        Assert.Equal([aborted.Token], access.Asked);
    }
}
