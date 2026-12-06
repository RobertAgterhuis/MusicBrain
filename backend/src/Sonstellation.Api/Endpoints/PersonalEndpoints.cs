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
        me.MapPost("/trail/steps", RecordStep).WithName("recordTrailStep")
            .WithSummary("Record a signed-in visit to an artist page as a step of the current trail (FR-091, rule trail-session-v1).");
        me.MapGet("/trails", ListTrails).WithName("listTrails").WithSummary("Your latest trails, newest first (FR-091); unkept ones are deleted after 90 days (D-38).");
        me.MapPost("/trails/{trailId:guid}/keep", KeepTrail).WithName("keepTrail").WithSummary("Keep a trail as a map (FR-091).");
        me.MapGet("/maps", ListMaps).WithName("listMaps").WithSummary("Your saved maps (FR-091).");
        me.MapPost("/maps", CreateMap).WithName("createMap").WithSummary("Create a map from artists you choose (FR-091).");
        me.MapGet("/maps/{mapId:guid}", GetMap).WithName("getMap").WithSummary("One of your maps with its artists and the relations among them (FR-091).");
        me.MapPut("/maps/{mapId:guid}", UpdateMap).WithName("updateMap").WithSummary("Change a map's name, description or artists; a stale version answers 409.");
        me.MapDelete("/maps/{mapId:guid}", DeleteMap).WithName("deleteMap").WithSummary("Delete a map (its share link stops working).");
        me.MapPut("/maps/{mapId:guid}/share", ShareMap).WithName("shareMap").WithSummary("Turn on the map's read-only share link (D-41); sharing again keeps the same link.");
        me.MapDelete("/maps/{mapId:guid}/share", RevokeShare).WithName("revokeMapShare").WithSummary("Revoke the share link at once (D-41).");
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

    /// <summary>D-41: a shared map for anyone with its link. Not indexed, never cached (a revoked link stops at once), no referrer onwards.</summary>
    public static RouteGroupBuilder MapShared(this RouteGroupBuilder api)
    {
        api.MapGet("/shared/maps/{token}", GetSharedMap).WithTags("Personal").WithName("getSharedMap")
            .WithSummary("A map shared by its owner through a read-only link (D-41); no account needed.")
            .RequireRateLimiting(SharedRateLimit.Policy)
            .AddEndpointFilter(async (ctx, next) =>
            {
                var headers = ctx.HttpContext.Response.Headers;
                headers.CacheControl = "no-store";
                headers["X-Robots-Tag"] = "noindex";
                headers["Referrer-Policy"] = "no-referrer";
                return await next(ctx);
            });
        return api;
    }

    private static async Task<Results<Ok<TrailStepResponse>, ValidationProblem>> RecordStep(
        PersonalMapService maps, TrailStepRequest request, CancellationToken ct)
    {
        var head = await maps.RecordStepAsync(request.Artist, request.Lens ?? "", request.Year, ct);
        return head is null
            ? TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["step"] = ["Unknown artist, lens or year."] })
            : TypedResults.Ok(new TrailStepResponse(head.Id, head.StepCount));
    }

    private static async Task<Ok<IReadOnlyList<TrailDto>>> ListTrails(PersonalMapService maps, CancellationToken ct) =>
        TypedResults.Ok<IReadOnlyList<TrailDto>>([.. (await maps.ListTrailsAsync(ct)).Select(t => new TrailDto(
            t.Trail.Id, t.Trail.StartedAt, t.Trail.LastStepAt, t.Trail.StepCount, t.Trail.KeptMapId, [.. t.Artists.Select(CatalogMappers.Summary)]))]);

    private static async Task<Results<Created<MapCreatedResponse>, ValidationProblem, NotFound>> KeepTrail(
        PersonalMapService maps, Guid trailId, KeepTrailRequest request, CancellationToken ct) =>
        Created(await maps.KeepTrailAsync(trailId, request.Name, request.Description, ct));

    private static async Task<Ok<IReadOnlyList<MapSummaryDto>>> ListMaps(PersonalMapService maps, CancellationToken ct) =>
        TypedResults.Ok<IReadOnlyList<MapSummaryDto>>([.. (await maps.ListMapsAsync(ct)).Select(m =>
            new MapSummaryDto(m.Id, m.Name, m.ArtistCount, m.IsShared ? "shared_link" : "private", m.UpdatedAt))]);

    private static async Task<Results<Created<MapCreatedResponse>, ValidationProblem, NotFound>> CreateMap(
        PersonalMapService maps, MapRequest request, CancellationToken ct) =>
        Created(await maps.CreateMapAsync(request.Name, request.Description, request.Artists ?? [], ct));

    private static async Task<Results<Ok<MapResponse>, NotFound>> GetMap(PersonalMapService maps, Guid mapId, CancellationToken ct) =>
        await maps.GetMapAsync(mapId, ct) is { } view ? TypedResults.Ok(ToResponse(view)) : TypedResults.NotFound();

    private static async Task<Results<NoContent, ValidationProblem, NotFound, ProblemHttpResult>> UpdateMap(
        PersonalMapService maps, Guid mapId, MapRequest request, CancellationToken ct)
    {
        if (request.Version is not { } version) return PhaseZero.Invalid("version", "The version you loaded is required.");
        return await maps.UpdateMapAsync(mapId, version, request.Name, request.Description, request.Artists ?? [], ct) switch
        {
            MapChange.Invalid invalid => Invalid(invalid),
            MapChange.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The map changed meanwhile.",
                detail: "It was saved elsewhere after you loaded it. Reload and apply your change again."),
            MapChange.Done => TypedResults.NoContent(),
            _ => TypedResults.NotFound(),
        };
    }

    private static async Task<Results<NoContent, NotFound>> DeleteMap(PersonalMapService maps, Guid mapId, CancellationToken ct) =>
        await maps.DeleteMapAsync(mapId, ct) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<Ok<ShareResponse>, NotFound>> ShareMap(PersonalMapService maps, Guid mapId, CancellationToken ct) =>
        await maps.ShareAsync(mapId, ct) is { } token ? TypedResults.Ok(new ShareResponse(token)) : TypedResults.NotFound();

    private static async Task<Results<NoContent, NotFound>> RevokeShare(PersonalMapService maps, Guid mapId, CancellationToken ct) =>
        await maps.RevokeShareAsync(mapId, ct) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<Ok<SharedMapResponse>, NotFound>> GetSharedMap(PersonalMapService maps, string token, CancellationToken ct)
    {
        if (await maps.GetSharedMapAsync(token, ct) is not { } view) return TypedResults.NotFound();
        return TypedResults.Ok(new SharedMapResponse(view.Map.Name, view.Map.Description, view.Map.UpdatedAt,
            [.. view.Artists.Select(CatalogMappers.Summary)], [.. view.Relations.Select(CatalogMappers.Relation)], view.RelationsComplete,
            view.DataVersion.Value));
    }

    private static MapResponse ToResponse(MapView view) => new(
        view.Map.Id, view.Map.Name, view.Map.Description, view.Map.Version, view.Map.ShareToken is null ? "private" : "shared_link",
        view.Map.ShareToken, view.Map.CreatedAt, view.Map.UpdatedAt, [.. view.Artists.Select(CatalogMappers.Summary)],
        [.. view.Relations.Select(CatalogMappers.Relation)], view.RelationsComplete, view.DataVersion.Value);

    private static Results<Created<MapCreatedResponse>, ValidationProblem, NotFound> Created(MapChange change) => change switch
    {
        MapChange.Done done => TypedResults.Created($"/api/v1/me/maps/{done.Id}", new MapCreatedResponse(done.Id)),
        MapChange.Invalid invalid => Invalid(invalid),
        _ => TypedResults.NotFound(),
    };

    private static ValidationProblem Invalid(MapChange.Invalid invalid) => TypedResults.ValidationProblem(
        invalid.Errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray()));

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

/// <summary>D-41: the rate-limit policy of the anonymous shared-map read (RateLimiting:SharedPermitPerMinutePerIp, default 60).</summary>
public static class SharedRateLimit
{
    public const string Policy = "shared";
}
