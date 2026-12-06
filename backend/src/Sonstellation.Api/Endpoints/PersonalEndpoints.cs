using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Personal;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// The personal layer (Phase 3). The group requires a signed-in user (ADR 0004 §5, policy <c>SignedIn</c>); every operation is owner-scoped in
/// the application layer (owner-access-v1) and by forced row-level security. Endpoints of later slices still answer 501.
/// </summary>
internal static class PersonalEndpoints
{
    public static RouteGroupBuilder MapPersonal(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Personal").RequireAuthorization(SignedInPolicy.Name)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                try
                {
                    return await next(ctx);
                }
                catch (SignInRequiredException)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in required.");
                }
            });
        me.MapGet("", GetMe).WithName("getMe")
            .WithSummary("The signed-in account (FR-090); the first call creates it from the token's issuer and subject only (NFR-06).");
        me.MapGet("/maps", ListMaps).WithName("listMaps").WithSummary("Your saved maps (FR-091).");
        me.MapGet("/notes", ListNotes).WithName("listNotes").WithSummary("Your notes (FR-092).");
        me.MapGet("/links", ListLinks).WithName("listPersonalLinks").WithSummary("Your personal links (FR-093).");
        me.MapPost("/maps/{mapId:guid}/export/obsidian", ExportObsidian).WithName("exportObsidian")
            .WithSummary("Export a map as an Obsidian vault ZIP (FR-096): deterministic file names and content.")
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
        me.MapPost("/export", ExportMyData).WithName("exportMyData").WithSummary("Export all your personal data (NFR-06).")
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
        me.MapDelete("", DeleteMyAccount).WithName("deleteMyAccount").WithSummary("Delete your account and every row you own (NFR-06).");
        return api;
    }

    private static async Task<Ok<MeResponse>> GetMe(PersonalAccountService accounts, CancellationToken ct)
    {
        var me = await accounts.GetMeAsync(ct);
        return TypedResults.Ok(new MeResponse(me.Id.Value, me.CreatedAt, me.IsAdministrator));
    }

    private static Results<Ok<IReadOnlyList<MapSummaryDto>>, ProblemHttpResult> ListMaps() => PhaseZero.NotYet("FR-091", "Phase 3");

    private static Results<Ok<IReadOnlyList<NoteDto>>, ProblemHttpResult> ListNotes() => PhaseZero.NotYet("FR-092", "Phase 3");

    private static Results<Ok<IReadOnlyList<PersonalLinkDto>>, ProblemHttpResult> ListLinks() => PhaseZero.NotYet("FR-093", "Phase 3");

    private static ProblemHttpResult ExportObsidian(Guid mapId)
    {
        _ = mapId;
        return PhaseZero.NotYet("FR-096", "Phase 3");
    }

    private static ProblemHttpResult ExportMyData() => PhaseZero.NotYet("NFR-06 export", "Phase 3");

    private static Results<NoContent, ProblemHttpResult> DeleteMyAccount() => PhaseZero.NotYet("NFR-06 delete", "Phase 3");
}
