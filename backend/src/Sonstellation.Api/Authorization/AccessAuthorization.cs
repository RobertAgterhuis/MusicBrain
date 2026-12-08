using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Sonstellation.Application.Access;
using Sonstellation.Domain.Access;

namespace Sonstellation.Api.Authorization;

/// <summary>
/// D-60 / D-64 (ADR 0021): every endpoint names the right it needs; the right comes from the caller's entry of the user list (rule
/// rights-matrix-v1), never from a role in the token — except the break-glass account's. Signing in at the provider gives nothing by itself.
/// </summary>
public sealed record RightRequirement(AccessRight Right) : IAuthorizationRequirement;

/// <summary>Endpoint metadata: the right the endpoint asks for (read by the tests that walk every endpoint).</summary>
public sealed record RequiredRight(AccessRight Right);

/// <summary>Endpoint metadata: open on purpose, with the reason (health, a shared-map link, setup's own gate).</summary>
public sealed record OpenEndpoint(string Why);

internal sealed class RightHandler(ICallerAccess access, IHttpContextAccessor http) : AuthorizationHandler<RightRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, RightRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        var caller = await access.GetAsync(http.HttpContext?.RequestAborted ?? CancellationToken.None).ConfigureAwait(false);
        if (caller.Has(requirement.Right)) context.Succeed(requirement);
    }
}

/// <summary>The fallback of every endpoint that names nothing: refused. An endpoint is open only when it says so (<see cref="OpenEndpoint"/>).</summary>
public sealed record NothingNamedRequirement : IAuthorizationRequirement;

/// <summary>
/// A refusal as problem+json with a stable <c>code</c>: <c>no_access</c> — signed in, but the user list gives this caller nothing (not on it, or
/// disabled: the same answer for both, so it tells an outsider nothing about the list) — or <c>right_required</c> — on the list, but not for this.
/// </summary>
internal static class AccessProblems
{
    public const string NoAccess = "no_access";
    public const string RightRequired = "right_required";

    public const string SignInCode = "sign_in_required";

    public static IResult SignInRequired() => TypedResults.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Sign in first.",
        detail: "This needs a signed-in caller.",
        extensions: new Dictionary<string, object?> { ["code"] = SignInCode });

    public static IResult Forbidden(bool noAccess) => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: noAccess ? "No access." : "Not allowed.",
        detail: noAccess
            ? "You are signed in, but this installation's user list gives you no access. Ask an administrator."
            : "Your role does not include this.",
        extensions: new Dictionary<string, object?> { ["code"] = noAccess ? NoAccess : RightRequired });
}

/// <summary>Turns the authorization middleware's bare 401 and 403 into <see cref="AccessProblems"/>; everything else is the framework's own answer.</summary>
internal sealed class AccessResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (!authorizeResult.Forbidden)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
            // The bearer challenge sets 401 and WWW-Authenticate and writes no body: give it the code clients already know (D-57).
            if (authorizeResult.Challenged && !context.Response.HasStarted)
            {
                context.Response.Headers.CacheControl = "no-store";
                await AccessProblems.SignInRequired().ExecuteAsync(context).ConfigureAwait(false);
            }

            return;
        }

        var caller = await context.RequestServices.GetRequiredService<ICallerAccess>().GetAsync(context.RequestAborted).ConfigureAwait(false);
        context.Response.Headers.CacheControl = "no-store";
        // No route at all (the fallback policy also judges those): somebody the list lets in hears 404, as before. Everybody else gets
        // the same answer as for a route that exists, so the API's shape is no oracle for outsiders.
        if (context.GetEndpoint() is null && caller.HasAccess)
        {
            await TypedResults.Problem(statusCode: StatusCodes.Status404NotFound).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await AccessProblems.Forbidden(noAccess: !caller.HasAccess).ExecuteAsync(context).ConfigureAwait(false);
    }
}

internal static class AccessAuthorizationExtensions
{
    /// <summary>Signed in at the provider, nothing more: only for the endpoint that tells a caller what the user list gives them.</summary>
    public const string AuthenticatedPolicy = "Authenticated";

    /// <summary>
    /// The endpoint (or every endpoint of the group) needs <paramref name="right"/>: checked by the authorization middleware, and once more
    /// right before the handler runs — a second line that holds even if a policy were dropped from the pipeline.
    /// </summary>
    public static TBuilder RequireRight<TBuilder>(this TBuilder builder, AccessRight right)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new RightRequirement(right)).Build());
        builder.WithMetadata(new RequiredRight(right));
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            await ctx.HttpContext.RequestServices.GetRequiredService<ICallerAccess>().RequireAsync(right, ctx.HttpContext.RequestAborted).ConfigureAwait(false);
            return await next(ctx).ConfigureAwait(false);
        });
        return builder;
    }

    /// <summary>Open to anyone, on purpose; <paramref name="why"/> is kept as metadata.</summary>
    public static TBuilder Open<TBuilder>(this TBuilder builder, string why)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AllowAnonymous();
        builder.WithMetadata(new OpenEndpoint(why));
        return builder;
    }

    /// <summary>
    /// Maps a refusal of the application layer (<see cref="AccessDeniedException"/>) to the same answer the middleware gives. On the outermost
    /// group, so it also catches the re-check of <see cref="RequireRight{TBuilder}"/>.
    /// </summary>
    public static RouteGroupBuilder MapAccessDenied(this RouteGroupBuilder group) => group.AddEndpointFilter(async (ctx, next) =>
    {
        try
        {
            return await next(ctx).ConfigureAwait(false);
        }
        catch (AccessDeniedException denied)
        {
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            return AccessProblems.Forbidden(denied.NoAccess);
        }
    });
}
