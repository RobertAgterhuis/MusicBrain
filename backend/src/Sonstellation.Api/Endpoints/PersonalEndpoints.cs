using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Contracts;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// The personal layer (Phase 3, sketched). In Phase 3 this group requires an authenticated user (ADR 0004) and every operation is
/// owner-scoped in the application layer and by row-level security. Until then it only answers 501.
/// </summary>
internal static class PersonalEndpoints
{
    public static RouteGroupBuilder MapPersonal(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Personal");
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
