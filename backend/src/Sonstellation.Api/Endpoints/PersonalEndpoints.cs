using Sonstellation.Domain.Admin;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// The personal layer (Phase 3). The group requires a signed-in user (ADR 0004 §5, policy <c>SignedIn</c>); every operation is owner-scoped in
/// the application layer (owner-access-v1) and by forced row-level security. Endpoints of later slices still answer 501.
/// </summary>
internal static class PersonalEndpoints
{
    public static RouteGroupBuilder MapPersonal(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Personal").RequireRight(Domain.Access.AccessRight.UseApp)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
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
        me.MapGet("/notes/{kind}/{target:guid}", GetNote).WithName("getNote")
            .WithSummary("Your note on an artist, release group or relation (FR-092); kind: artist, release-group or relation.");
        me.MapPut("/notes/{kind}/{target:guid}", SaveNote).WithName("saveNote")
            .WithSummary("Create your note (no version) or change it (the version you loaded; a stale one answers 409) (FR-092).");
        me.MapDelete("/notes/{kind}/{target:guid}", DeleteNote).WithName("deleteNote")
            .WithSummary("Delete your note with the version you loaded (FR-092); its history goes with it.");
        me.MapGet("/notes/{kind}/{target:guid}/history", NoteHistory).WithName("getNoteHistory")
            .WithSummary("The saved versions of your note, newest first, at most 50 (FR-092).");
        me.MapPut("/maps/{mapId:guid}/share", ShareMap).WithName("shareMap").WithSummary("Turn on the map's read-only share link (D-41); sharing again keeps the same link.");
        me.MapDelete("/maps/{mapId:guid}/share", RevokeShare).WithName("revokeMapShare").WithSummary("Revoke the share link at once (D-41).");
        me.MapGet("/notes", ListNotes).WithName("listNotes").WithSummary("Your notes (FR-092).");
        me.MapGet("/links", ListLinks).WithName("listPersonalLinks").WithSummary("Your personal links that touch an artist, with the other artist (FR-093).");
        me.MapPost("/links", CreateLink).WithName("createPersonalLink")
            .WithSummary("Link two artists with your own label (FR-093, personal-link-v1); an existing link between them answers 409.");
        me.MapPut("/links/{linkId:guid}", UpdateLink).WithName("updatePersonalLink").WithSummary("Change a personal link's label (FR-093).");
        me.MapDelete("/links/{linkId:guid}", DeleteLink).WithName("deletePersonalLink").WithSummary("Delete a personal link (FR-093).");
        me.MapGet("/artists/{mbid:guid}/marks", GetMarks).WithName("getArtistMarks").WithSummary("Your favourite flag and tags on an artist (FR-094).");
        me.MapPut("/artists/{mbid:guid}/marks", SetMarks).WithName("setArtistMarks")
            .WithSummary("Replace your favourite flag and tags on an artist (FR-094, tag-v1); tags left without artists are removed.");
        me.MapGet("/tags", ListTags).WithName("listTags").WithSummary("Your tags with the number of artists carrying each (FR-094).");
        me.MapGet("/maps/{mapId:guid}/playlist", GetMapPlaylist).WithName("getMapPlaylist")
            .WithSummary("Your map as a playlist (FR-095, playlist-v1): per service, in map order, the artist pages it has and the artists it lacks.");
        me.MapPost("/maps/{mapId:guid}/export/obsidian", ExportObsidian).WithName("exportObsidian")
            .WithSummary("Export one of your maps as an Obsidian vault ZIP (FR-096, obsidian-export-v2); exportedAt=false gives the same bytes for the same map.")
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
        me.MapPost("/vault/import", ImportVault).WithName("importVault")
            .WithSummary("Bring notes back from an exported Obsidian vault ZIP (FR-097, vault-import-v1): only notes the vault alone changed are applied; conflicts and ignored files are reported.")
            // Bearer-token API: no cookie, so no cross-site form post can carry the caller's identity (antiforgery is for cookie auth).
            .DisableAntiforgery()
            .RequireRateLimiting(VaultImportRateLimit.Policy)
            .WithMetadata(new RequestSizeLimitAttribute(VaultArchive.MaxUploadBytes + 64 * 1024));
        me.MapPost("/export", ExportMyData).WithName("exportMyData")
            .WithSummary("Download all your personal data (NFR-06): every row you own in every personal table, your AI usage and your notes as Markdown.")
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
        me.MapGet("/consents", GetConsents).WithName("getAiConsents")
            .WithSummary("Your AI consent per scope (FR-111, ADR 0011): off by default; the provider and whether you have a usable key of your own.");
        me.MapGet("/ai", GetOwnAi).WithName("getOwnAi")
            .WithSummary("Your own AI key's state (never the key), your monthly cap and this month's usage and estimated cost (D-57, own-ai-key-v1).");
        me.MapPut("/ai/key", SetOwnAiKey).WithName("setOwnAiKey")
            .WithSummary("Store or replace your own AI key for the provider this installation uses (D-57); write-only, encrypted, never returned.")
            .WithMetadata(new RequestSizeLimitAttribute(OwnAiLimits.MaxBodyBytes));
        me.MapDelete("/ai/key", RemoveOwnAiKey).WithName("removeOwnAiKey")
            .WithSummary("Remove your own AI key (D-57); from then on no model is called for you. Repeating it is harmless.");
        me.MapPut("/ai/cap", SetOwnAiCap).WithName("setOwnAiCap")
            .WithSummary("Set your own monthly AI cap in euro (D-57): 0 to 1000 in whole cents; 0 stops every model call.")
            .WithMetadata(new RequestSizeLimitAttribute(OwnAiLimits.MaxBodyBytes));
        me.MapPut("/consents/{scope}", GrantConsent).WithName("grantAiConsent")
            .WithSummary("Allow your notes (scope notes) or personal-link labels (scope personalLinks) in AI narrations of your routes (FR-111).");
        me.MapDelete("/consents/{scope}", RevokeConsent).WithName("revokeAiConsent")
            .WithSummary("Withdraw a consent at once (FR-111); narrations made with your personal data are deleted.");
        me.MapDelete("", DeleteMyAccount).WithName("deleteMyAccount")
            .WithSummary("Delete your account and every row you own in one transaction (NFR-06); repeating it is harmless. Sign out afterwards.");
        return api;
    }

    private static async Task<Results<Ok<MapPlaylistResponse>, NotFound>> GetMapPlaylist(PlaylistService playlists, Guid mapId, CancellationToken ct) =>
        await playlists.ForMapAsync(mapId, ct) is { } p
            ? TypedResults.Ok(new MapPlaylistResponse(p.MapId, p.MapName, PlaylistRules.RuleVersion, [.. p.Providers.Select(l => new ProviderPlaylistDto(
                PlaylistRules.WireName(l.Provider), [.. l.Entries.Select(e => new PlaylistEntryDto(e.Artist, e.Name, e.Page.AbsoluteUri))], l.Missing))]))
            : TypedResults.NotFound();

    private static async Task<Ok<ConsentOverviewResponse>> GetConsents(PersonalConsentService consents, CancellationToken ct) =>
        TypedResults.Ok(ToDto(await consents.GetAsync(ct)));

    private static async Task<Results<Ok<ConsentOverviewResponse>, ValidationProblem>> GrantConsent(
        PersonalConsentService consents, string scope, CancellationToken ct) =>
        PersonalDataConsent.FromWireName(scope) is { } parsed
            ? TypedResults.Ok(ToDto(await consents.GrantAsync(parsed, ct)))
            : PhaseZero.Invalid("scope", "One of: notes, personalLinks.");

    private static async Task<Results<Ok<ConsentOverviewResponse>, ValidationProblem>> RevokeConsent(
        PersonalConsentService consents, string scope, CancellationToken ct) =>
        PersonalDataConsent.FromWireName(scope) is { } parsed
            ? TypedResults.Ok(ToDto(await consents.RevokeAsync(parsed, ct)))
            : PhaseZero.Invalid("scope", "One of: notes, personalLinks.");

    private static ConsentOverviewResponse ToDto(ConsentOverview o) => new(
        [.. o.Scopes.Select(c => new ConsentStateDto(PersonalDataConsent.WireName(c.Scope), c.Active, c.ConsentId, c.GrantedAt, c.RevokedAt))],
        o.Provider.WireName(), o.OwnKey == OwnAiKeyState.Usable, PersonalDataConsent.RuleVersion);

    private static async Task<Ok<MeResponse>> GetMe(PersonalAccountService accounts, CancellationToken ct)
    {
        var me = await accounts.GetMeAsync(ct);
        return TypedResults.Ok(new MeResponse(me.Id.Value, me.CreatedAt, me.IsAdministrator, AccessEndpoints.RoleName(me.Access), AccessEndpoints.Rights(me.Access)));
    }

    /// <summary>D-41: a shared map for anyone with its link. Not indexed, never cached (a revoked link stops at once), no referrer onwards.</summary>
    public static RouteGroupBuilder MapShared(this RouteGroupBuilder api)
    {
        api.MapGet("/shared/maps/{token}", GetSharedMap).WithTags("Personal").WithName("getSharedMap")
            .WithSummary("A map shared by its owner through a read-only link (D-41); no account needed.")
            .Open("D-41: a shared map is read by anyone who holds its secret link; the token is the key.")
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
            view.DataVersion.Value, Notes(view), [.. view.PersonalLinks.Select(l => new SharedPersonalLinkDto(l.Low, l.High, l.Label))]));
    }

    private static readonly Dictionary<string, EntityKind> NoteKinds = new(StringComparer.Ordinal)
    {
        ["artist"] = EntityKind.Artist,
        ["release-group"] = EntityKind.ReleaseGroup,
        ["relation"] = EntityKind.Relation,
    };

    private static EntityRef? NoteTarget(string kind, Guid target) => NoteKinds.TryGetValue(kind, out var k) ? new EntityRef(k, target) : null;

    private static NoteResponse ToResponse(NoteRecord note) => new(
        NoteKinds.First(p => p.Value == note.Target.Kind).Key, note.Target.Id, note.Body, note.Version, note.CreatedAt, note.UpdatedAt);

    private static async Task<Results<Ok<NoteResponse>, NotFound>> GetNote(PersonalNoteService notes, string kind, Guid target, CancellationToken ct) =>
        NoteTarget(kind, target) is { } t && await notes.GetAsync(t, ct) is { } note ? TypedResults.Ok(ToResponse(note)) : TypedResults.NotFound();

    private static async Task<Results<Ok<NoteResponse>, ValidationProblem, NotFound, ProblemHttpResult>> SaveNote(
        PersonalNoteService notes, string kind, Guid target, NoteRequest request, CancellationToken ct)
    {
        if (NoteTarget(kind, target) is not { } t) return TypedResults.NotFound();
        return await notes.SaveAsync(t, request.Body, request.Version, ct) switch
        {
            NoteChange.Saved saved => TypedResults.Ok(ToResponse(saved.Note)),
            NoteChange.Invalid invalid => TypedResults.ValidationProblem(
                invalid.Errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray())),
            NoteChange.Conflict => NoteConflict(),
            _ => TypedResults.NotFound(),
        };
    }

    private static async Task<Results<NoContent, ValidationProblem, NotFound, ProblemHttpResult>> DeleteNote(
        PersonalNoteService notes, string kind, Guid target, int? version, CancellationToken ct)
    {
        if (NoteTarget(kind, target) is not { } t) return TypedResults.NotFound();
        if (version is not { } v) return PhaseZero.Invalid("version", "The version you loaded is required.");
        return await notes.DeleteAsync(t, v, ct) switch
        {
            NoteChange.Deleted => TypedResults.NoContent(),
            NoteChange.Conflict => NoteConflict(),
            _ => TypedResults.NotFound(),
        };
    }

    private static async Task<Results<Ok<IReadOnlyList<NoteVersionDto>>, NotFound>> NoteHistory(
        PersonalNoteService notes, string kind, Guid target, CancellationToken ct)
    {
        if (NoteTarget(kind, target) is not { } t) return TypedResults.NotFound();
        return TypedResults.Ok<IReadOnlyList<NoteVersionDto>>([.. (await notes.HistoryAsync(t, ct)).Select(v => new NoteVersionDto(v.Version, v.Body, v.ChangedAt))]);
    }

    private static ProblemHttpResult NoteConflict() => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The note changed meanwhile.",
        detail: "It was saved elsewhere after you loaded it. Reload it and apply your change again.");

    private static List<MapNoteDto> Notes(MapView view) =>
        [.. view.Artists.Where(a => view.Notes.ContainsKey(a.Id.Value)).Select(a => new MapNoteDto(a.Id.Value, view.Notes[a.Id.Value]))];

    private static MapResponse ToResponse(MapView view) => new(
        view.Map.Id, view.Map.Name, view.Map.Description, view.Map.Version, view.Map.ShareToken is null ? "private" : "shared_link",
        view.Map.ShareToken, view.Map.CreatedAt, view.Map.UpdatedAt, [.. view.Artists.Select(CatalogMappers.Summary)],
        [.. view.Relations.Select(CatalogMappers.Relation)], view.RelationsComplete, view.DataVersion.Value, Notes(view),
        [.. view.PersonalLinks.Select(l => new PersonalLinkDto(l.Id, l.Low, l.High, l.Label))],
        [.. view.Artists.Select(a => a.Id.Value).Where(id => view.Marks.TryGetValue(id, out var m) && m.Favourite)],
        [.. view.Artists.Where(a => view.Marks.TryGetValue(a.Id.Value, out var m) && m.Tags.Count > 0)
            .Select(a => new ArtistTagsDto(a.Id.Value, view.Marks[a.Id.Value].Tags))]);

    private static Results<Created<MapCreatedResponse>, ValidationProblem, NotFound> Created(MapChange change) => change switch
    {
        MapChange.Done done => TypedResults.Created($"/api/v1/me/maps/{done.Id}", new MapCreatedResponse(done.Id)),
        MapChange.Invalid invalid => Invalid(invalid),
        _ => TypedResults.NotFound(),
    };

    private static ValidationProblem Invalid(MapChange.Invalid invalid) => TypedResults.ValidationProblem(
        invalid.Errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray()));

    private static Results<Ok<IReadOnlyList<NoteDto>>, ProblemHttpResult> ListNotes() => PhaseZero.NotYet("FR-092", "Phase 3");

    private static async Task<Results<Ok<IReadOnlyList<ArtistPersonalLinkDto>>, ValidationProblem>> ListLinks(
        PersonalMarkService marks, Guid? artist, CancellationToken ct)
    {
        if (artist is not { } a) return PhaseZero.Invalid("artist", "The artist is required.");
        var links = await marks.LinksAsync(a, ct) ?? [];
        return TypedResults.Ok<IReadOnlyList<ArtistPersonalLinkDto>>([.. links.Select(l => new ArtistPersonalLinkDto(l.Id, CatalogMappers.Summary(l.Other), l.Label))]);
    }

    private static async Task<Results<Created<PersonalLinkCreatedResponse>, ValidationProblem, NotFound, ProblemHttpResult>> CreateLink(
        PersonalMarkService marks, PersonalLinkRequest request, CancellationToken ct) =>
        await marks.CreateLinkAsync(request.From, request.To, request.Label, ct) switch
        {
            MarkChange.Done { Id: { } id } => TypedResults.Created($"/api/v1/me/links/{id}", new PersonalLinkCreatedResponse(id)),
            MarkChange.Invalid invalid => Invalid(invalid.Errors),
            MarkChange.Duplicate => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "You already linked these artists.",
                detail: "Change the label of the existing link instead."),
            MarkChange.LimitReached => PhaseZero.Invalid("to", $"At most {PersonalLinkRules.MaxPerUser} personal links."),
            _ => TypedResults.NotFound(),
        };

    private static async Task<Results<NoContent, ValidationProblem, NotFound>> UpdateLink(
        PersonalMarkService marks, Guid linkId, PersonalLinkLabelRequest request, CancellationToken ct) =>
        await marks.UpdateLinkAsync(linkId, request.Label, ct) switch
        {
            MarkChange.Done => TypedResults.NoContent(),
            MarkChange.Invalid invalid => Invalid(invalid.Errors),
            _ => TypedResults.NotFound(),
        };

    private static async Task<Results<NoContent, NotFound>> DeleteLink(PersonalMarkService marks, Guid linkId, CancellationToken ct) =>
        await marks.DeleteLinkAsync(linkId, ct) is MarkChange.Done ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<Ok<ArtistMarksDto>, NotFound>> GetMarks(PersonalMarkService marks, Guid mbid, CancellationToken ct) =>
        await marks.MarksAsync(mbid, ct) is { } m ? TypedResults.Ok(new ArtistMarksDto(m.Favourite, [.. m.Tags])) : TypedResults.NotFound();

    private static async Task<Results<Ok<ArtistMarksDto>, ValidationProblem, NotFound>> SetMarks(
        PersonalMarkService marks, Guid mbid, ArtistMarksDto request, CancellationToken ct)
    {
        var change = await marks.SetMarksAsync(mbid, request.Favourite, request.Tags, ct);
        return change switch
        {
            MarkChange.Done when await marks.MarksAsync(mbid, ct) is { } m => TypedResults.Ok(new ArtistMarksDto(m.Favourite, [.. m.Tags])),
            MarkChange.Invalid invalid => Invalid(invalid.Errors),
            MarkChange.LimitReached => PhaseZero.Invalid("tags", $"At most {TagRules.MaxPerUser} tags, {TagRules.MaxTaggedArtists} tagged artists and {TagRules.MaxFavourites} favourites."),
            _ => TypedResults.NotFound(),
        };
    }

    private static async Task<Ok<IReadOnlyList<TagCountDto>>> ListTags(PersonalMarkService marks, CancellationToken ct) =>
        TypedResults.Ok<IReadOnlyList<TagCountDto>>([.. (await marks.TagsAsync(ct)).Select(t => new TagCountDto(t.Name, t.Count))]);

    private static ValidationProblem Invalid(IReadOnlyList<(string Field, string Message)> errors) => TypedResults.ValidationProblem(
        errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray()));

    private static async Task<Results<FileContentHttpResult, ValidationProblem, NotFound>> ExportObsidian(
        PersonalMapService maps, SiteSettings site, LicensingSettings licensing, HttpContext context, Guid mapId, string? locale,
        bool? exportedAt, CancellationToken ct)
    {
        var language = locale ?? "en";
        if (language is not ("en" or "nl")) return PhaseZero.Invalid("locale", "Use en or nl.");
        var export = await maps.ExportObsidianAsync(mapId, new VaultOptions(site.PublicUrl, language, exportedAt ?? true, licensing.CommercialMode), ct)
            .ConfigureAwait(false);
        if (export is null) return TypedResults.NotFound();
        context.Response.Headers.CacheControl = "private, no-store";
        return TypedResults.File(export.Content, "application/zip", export.FileName);
    }

    private static async Task<Results<Ok<VaultImportResponse>, ProblemHttpResult>> ImportVault(
        VaultImportService vaults, IFormFile vault, CancellationToken ct)
    {
        if (vault.Length > VaultArchive.MaxUploadBytes) return Refused(StatusCodes.Status413PayloadTooLarge, "tooLarge");
        // Security review 3.10 (M1): an import holds the archive and its report in memory, so only a few run at once on this instance.
        if (!await VaultImportRateLimit.Running.WaitAsync(0, ct).ConfigureAwait(false)) return Refused(StatusCodes.Status429TooManyRequests, "busy");
        try
        {
            var bytes = new byte[vault.Length];
            await using (var upload = vault.OpenReadStream())
            {
                await upload.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            }

            var report = await vaults.ImportAsync(bytes, ct).ConfigureAwait(false);
            return TypedResults.Ok(new VaultImportResponse(VaultImport.RuleVersion, [.. report.Items.Select(i => new VaultImportItemDto(
                i.Path, Wire(i.Outcome), i.Artist, i.Reason, i.VaultText, i.CurrentText, i.CurrentVersion))]));
        }
        catch (VaultArchiveException e)
        {
            return Refused(StatusCodes.Status400BadRequest, e.Code);
        }
        finally
        {
            VaultImportRateLimit.Running.Release();
        }
    }

    private static ProblemHttpResult Refused(int status, string code) => TypedResults.Problem(
        statusCode: status, title: "The vault was not imported.", extensions: new Dictionary<string, object?> { ["code"] = code });

    private static string Wire(VaultItemOutcome outcome) => outcome switch
    {
        VaultItemOutcome.Applied => "applied",
        VaultItemOutcome.Deleted => "deleted",
        VaultItemOutcome.Unchanged => "unchanged",
        VaultItemOutcome.Conflict => "conflict",
        VaultItemOutcome.Invalid => "invalid",
        _ => "ignored",
    };

    private static async Task<FileContentHttpResult> ExportMyData(
        PersonalDataService data, ICurrentUser user, HttpContext context, CancellationToken ct)
    {
        var caller = AiCallers.For(user) ?? throw new SignInRequiredException();
        var export = await data.ExportAsync(caller.Bucket, ct).ConfigureAwait(false);
        context.Response.Headers.CacheControl = "private, no-store";
        return TypedResults.File(export.Content, "application/zip", export.FileName);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteMyAccount(PersonalDataService data, ICurrentUser user, CancellationToken ct)
    {
        var caller = AiCallers.For(user) ?? throw new SignInRequiredException();
        try
        {
            await data.DeleteAsync(caller.Bucket, ct).ConfigureAwait(false);
        }
        catch (LastAdministratorException)
        {
            // Rule access-guard-v1: somebody must be able to manage the installation.
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The last administrator cannot leave.",
                detail: "Make somebody else an administrator first.",
                extensions: new Dictionary<string, object?> { ["code"] = UserEndpoints.LastAdministratorCode });
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<OwnAiResponse>> GetOwnAi(OwnAiService ownAi, CancellationToken ct) =>
        TypedResults.Ok(ToDto(await ownAi.GetAsync(ct)));

    private static async Task<Results<Ok<OwnAiResponse>, ValidationProblem>> SetOwnAiKey(
        OwnAiService ownAi, OwnAiKeyRequest request, CancellationToken ct) =>
        await ownAi.SetKeyAsync(request.Key, ct)
            ? TypedResults.Ok(ToDto(await ownAi.GetAsync(ct)))
            // The message never repeats what was sent.
            : PhaseZero.Invalid("key", $"A key is 1 to {OwnAiKey.MaxLength} visible characters without spaces.");

    private static async Task<Ok<OwnAiResponse>> RemoveOwnAiKey(OwnAiService ownAi, CancellationToken ct)
    {
        await ownAi.RemoveKeyAsync(ct);
        return TypedResults.Ok(ToDto(await ownAi.GetAsync(ct)));
    }

    private static async Task<Results<Ok<OwnAiResponse>, ValidationProblem>> SetOwnAiCap(
        OwnAiService ownAi, OwnAiCapRequest request, CancellationToken ct) =>
        await ownAi.SetMonthlyCapAsync(request.MonthlyCapEur, ct)
            ? TypedResults.Ok(ToDto(await ownAi.GetAsync(ct)))
            : PhaseZero.Invalid("monthlyCapEur", $"Between 0 and {OwnAiKey.MaxMonthlyCapEur:0} euro, in whole cents.");

    private static OwnAiResponse ToDto(OwnAiOverview o) => new(
        o.Provider.WireName(),
        o.BaseUrl,
        o.NarrationModel,
        o.QueryModel,
        new OwnAiKeyDto(
            o.KeyState switch
            {
                OwnAiKeyState.Usable => "usable",
                OwnAiKeyState.OtherEndpoint => "other_endpoint",
                _ => "not_set",
            },
            o.KeyHint,
            o.KeySetAt),
        o.MonthlyCapEur,
        o.CapIsDefault,
        o.Usage.Month,
        o.Usage.SpentEur,
        [.. o.Usage.Lines.Select(l => new OwnAiUsageDto(l.Kind, l.CallsToday, l.CallsThisMonth, l.InputTokens, l.OutputTokens, l.CostEur))],
        o.NarrationsPerDay,
        o.QueriesPerDay,
        [.. o.Prices.Select(p => new ModelPriceDto(p.Model, p.InputEurPerMillion, p.OutputEurPerMillion))],
        OwnAiKey.RuleVersion);
}

/// <summary>D-57: a key or a cap is a few hundred bytes; the body limit keeps anything larger out before it is read.</summary>
internal static class OwnAiLimits
{
    public const long MaxBodyBytes = 4_096;
}

/// <summary>D-41: the rate-limit policy of the anonymous shared-map read (RateLimiting:SharedPermitPerMinutePerIp, default 60).</summary>
public static class SharedRateLimit
{
    public const string Policy = "shared";
}

/// <summary>FR-097: vault imports get their own window per signed-in user, and at most <see cref="Concurrent"/> run at once (security review 3.10, M1).</summary>
public static class VaultImportRateLimit
{
    public const string Policy = "vault-import";
    public const int Concurrent = 2;

    internal static readonly SemaphoreSlim Running = new(Concurrent, Concurrent);

    /// <summary>The partition: the token's issuer and subject when signed in, otherwise the network (the endpoint refuses anonymous callers anyway).</summary>
    public static string Partition(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var subject = context.User.FindFirst("sub")?.Value ?? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return subject is null
            ? "ip:" + ClientNetwork.Of(context.Connection.RemoteIpAddress)
            : "user:" + context.User.FindFirst("iss")?.Value + " " + subject;
    }
}

/// <summary>FR-096: the public address of the web tier, for links back from exported notes (Site__PublicUrl).</summary>
public sealed record SiteSettings(Uri PublicUrl);
