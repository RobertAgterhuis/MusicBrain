using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Admin;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// FR-110 admin settings (ADR 0004 §4, ADR 0009, ADR 0021). Every operation names the right it needs; the application layer checks it again.
/// Responses are never cached.
/// </summary>
internal static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdmin(this RouteGroupBuilder api)
    {
        // D-60: no single admin role any more — every part of the group names its own right (rights-matrix-v1).
        var admin = api.MapGroup("/admin").WithTags("Admin")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });
        var settings = admin.MapGroup("").RequireRight(AccessRight.ChangeSettings);
        settings.MapGet("/settings", GetSettings).WithName("getAdminSettings").WithSummary("Current AI settings (FR-110).");
        settings.MapPut("/settings", UpdateSettings).WithName("updateAdminSettings")
            .WithSummary("Change the AI settings (FR-110); every changed field is audited. A stale version answers 409.");
        settings.MapGet("/credentials", GetCredentials).WithName("listCredentials")
            .WithSummary("External-service credentials: set or not, hint, who and when. Never the value (ADR 0009).");
        settings.MapPut("/credentials/{kind}", SetCredential).WithName("setCredential")
            .WithSummary("Set a credential (write-only). An empty value keeps the stored one.");
        settings.MapDelete("/credentials/{kind}", ClearCredential).WithName("clearCredential").WithSummary("Remove a credential.");
        admin.MapGet("/audit", GetAudit).WithName("listAdminAudit").WithSummary("Audit trail of admin changes, newest first (FR-110).")
            .RequireRight(AccessRight.SeeAudit);
        var deletions = admin.MapGroup("").RequireRight(AccessRight.HandleDeletedAccounts);
        deletions.MapGet("/account-deletions", ListAccountDeletions).WithName("listAccountDeletions")
            .WithSummary("Deleted users whose sign-in account is still to be removed in the identity provider, oldest first (NFR-06, D-42).");
        deletions.MapDelete("/account-deletions/{deletionId:guid}", ResolveAccountDeletion).WithName("resolveAccountDeletion")
            .WithSummary("Confirm the sign-in account is removed; the entry goes and the audit names no user (D-42).");
        admin.MapGroup("").RequireRight(AccessRight.RunDataUpdates).MapJobs();
        admin.MapDataOps();
        admin.MapUsers();
        return api;
    }

    private static async Task<Ok<AdminSettingsResponse>> GetSettings(AdminService admin, CancellationToken ct) =>
        TypedResults.Ok(ToDto(await admin.GetSettingsAsync(ct)));

    private static async Task<Results<Ok<AdminSettingsResponse>, ValidationProblem, ProblemHttpResult>> UpdateSettings(
        AdminService admin, AdminSettingsRequest request, CancellationToken ct)
    {
        if (!AdminWireNames.TryParseProvider(request.Provider, out var provider))
        {
            return PhaseZero.Invalid(AdminSettings.Fields.Provider, "One of: anthropic, openai-compatible.");
        }

        var proposed = new AdminSettings(provider, request.NarrationModel, request.QueryModel,
            string.IsNullOrWhiteSpace(request.OpenAiCompatibleBaseUrl) ? null : request.OpenAiCompatibleBaseUrl.Trim(),
            request.NarrationsPerUserPerDay, request.QueriesPerUserPerDay,
            request.Prices?.Select(p => new ModelPrice(p.Model?.Trim() ?? "", p.InputEurPerMillion, p.OutputEurPerMillion)).ToList(),
            request.WikimediaContact);
        return await admin.UpdateSettingsAsync(proposed, request.Version, ct) switch
        {
            SettingsUpdate.Invalid invalid => TypedResults.ValidationProblem(
                invalid.Errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray())),
            SettingsUpdate.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Settings changed meanwhile.",
                detail: "Someone saved the settings after you loaded them. Reload and apply your change again."),
            SettingsUpdate.Unchanged unchanged => TypedResults.Ok(ToDto(unchanged.Current)),
            SettingsUpdate.Saved saved => TypedResults.Ok(ToDto(saved.Current)),
            _ => throw new InvalidOperationException("Unknown settings outcome."),
        };
    }

    private static async Task<Ok<IReadOnlyList<CredentialStatusDto>>> GetCredentials(AdminService admin, CancellationToken ct) =>
        TypedResults.Ok<IReadOnlyList<CredentialStatusDto>>((await admin.GetCredentialsAsync(ct)).Select(ToDto).ToList());

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> SetCredential(
        AdminService admin, string kind, CredentialRequest request, CancellationToken ct)
    {
        if (!AdminWireNames.TryParseKind(kind, out var parsed)) return UnknownKind(kind);
        if (request.Value is { Length: > Domain.Common.Secret.MaxLength })
        {
            return PhaseZero.Invalid("value", $"At most {Domain.Common.Secret.MaxLength} characters.");
        }

        await admin.SetCredentialAsync(parsed, request.Value, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ClearCredential(AdminService admin, string kind, CancellationToken ct)
    {
        if (!AdminWireNames.TryParseKind(kind, out var parsed)) return UnknownKind(kind);
        await admin.ClearCredentialAsync(parsed, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<IReadOnlyList<AuditEntryDto>>, ValidationProblem>> GetAudit(
        AdminService admin, CancellationToken ct, [Range(1, AdminService.MaxAuditPage)] int limit = 50)
    {
        if (limit is < 1 or > AdminService.MaxAuditPage) return PhaseZero.Invalid(nameof(limit), $"Between 1 and {AdminService.MaxAuditPage}.");
        return TypedResults.Ok<IReadOnlyList<AuditEntryDto>>((await admin.GetAuditAsync(limit, ct))
            .Select(e => new AuditEntryDto(e.Id, e.At, e.Actor.Display, AuditActionName(e.Action), e.Target, e.OldValue, e.NewValue)).ToList());
    }

    private static async Task<Ok<IReadOnlyList<AccountDeletionDto>>> ListAccountDeletions(PersonalDataService data, CancellationToken ct) =>
        TypedResults.Ok<IReadOnlyList<AccountDeletionDto>>([.. (await data.PendingAsync(ct)).Select(d => new AccountDeletionDto(d.Id, d.Issuer, d.Subject, d.DeletedAt))]);

    private static async Task<Results<NoContent, NotFound>> ResolveAccountDeletion(PersonalDataService data, Guid deletionId, CancellationToken ct) =>
        await data.ResolveAsync(deletionId, ct) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static ProblemHttpResult UnknownKind(string kind) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound,
        title: "Unknown credential kind.", detail: $"'{kind}' is not one of: {string.Join(", ", AdminWireNames.AllKinds.Select(k => k.WireName()))}.");

    private static string AuditActionName(AuditAction action) => action switch
    {
        AuditAction.SettingChanged => "setting_changed",
        AuditAction.CredentialSet => "credential_set",
        AuditAction.CredentialCleared => "credential_cleared",
        AuditAction.AccountDeletionHandled => "account_deletion_handled",
        AuditAction.JobCancelRequested => "job_cancel_requested",
        AuditAction.DataUpdateRequested => "data_update_requested",
        AuditAction.UpdateCheckRequested => "update_check_requested",
        AuditAction.MaintenanceRequested => "maintenance_requested",
        AuditAction.FirstAdminRequested => "first_admin_requested",
        AuditAction.SetupFinished => "setup_finished",
        AuditAction.InstallationAdopted => "installation_adopted",
        AuditAction.UserInvited => "user_invited",
        AuditAction.UserRoleChanged => "user_role_changed",
        AuditAction.UserDisabled => "user_disabled",
        AuditAction.UserEnabled => "user_enabled",
        AuditAction.UserRemoved => "user_removed",
        AuditAction.UserFirstSignIn => "user_first_sign_in",
        AuditAction.UserPasswordReissued => "user_password_reissued",
        AuditAction.UserAdopted => "user_adopted",
        AuditAction.UserAddressRecorded => "user_address_recorded",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    private static AdminSettingsResponse ToDto(StoredSettings s) => new(s.Settings.Provider.WireName(), s.Settings.NarrationModel,
        s.Settings.QueryModel, s.Settings.OpenAiCompatibleBaseUrl, s.Settings.NarrationsPerUserPerDay,
        s.Settings.QueriesPerUserPerDay, s.Version, s.UpdatedBy?.Display, s.UpdatedAt,
        [.. s.Settings.PriceTable.Select(p => new ModelPriceDto(p.Model, p.InputEurPerMillion, p.OutputEurPerMillion))],
        s.Settings.WikimediaContact);

    private static CredentialStatusDto ToDto(CredentialStatus c) => new(c.Kind.WireName(), c.IsSet, c.Hint, c.UpdatedBy?.Display, c.UpdatedAt);
}
