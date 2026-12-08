using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;

namespace Sonstellation.Application.Admin;

public abstract record SettingsUpdate
{
    private SettingsUpdate() { }

    public sealed record Invalid(IReadOnlyList<(string Field, string Message)> Errors) : SettingsUpdate;

    /// <summary>Someone saved in between: the caller's version is stale. Nothing written.</summary>
    public sealed record Conflict(StoredSettings Current) : SettingsUpdate;

    /// <summary>Same values as stored: nothing written, no audit row (idempotent save).</summary>
    public sealed record Unchanged(StoredSettings Current) : SettingsUpdate;

    public sealed record Saved(StoredSettings Current, IReadOnlyList<SettingChange> Changes) : SettingsUpdate;
}

/// <summary>
/// FR-110: admin settings and external-service credentials, every change audited (who, when, old → new; secrets never). No AI key is among
/// the credentials (D-57): those belong to each user. Settings and credentials need the right <see cref="AccessRight.ChangeSettings"/>, the
/// change log <see cref="AccessRight.SeeAudit"/> (rule rights-matrix-v1, D-60), checked here behind the endpoint.
/// </summary>
public sealed class AdminService(IAdminStore store, ICredentialStore credentials, ICallerAccess access, TimeProvider time, IIdGenerator ids)
{
    public const int MaxAuditPage = 200;

    public async Task<StoredSettings> GetSettingsAsync(CancellationToken cancellationToken)
    {
        await access.RequireAsync(AccessRight.ChangeSettings, cancellationToken).ConfigureAwait(false);
        return await CurrentAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<SettingsUpdate> UpdateSettingsAsync(AdminSettings proposed, int expectedVersion, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ChangeSettings, cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(proposed);
        var errors = proposed.Validate();
        if (errors.Count > 0) return new SettingsUpdate.Invalid(errors);

        var current = await CurrentAsync(cancellationToken).ConfigureAwait(false);
        if (current.Version != expectedVersion) return new SettingsUpdate.Conflict(current);

        // No price table in the update means "keep the stored one" (forms that do not show prices cannot wipe them).
        proposed = proposed with
        {
            Prices = proposed.Prices ?? current.Settings.PriceTable,
            // Slice 4.2: null keeps the stored Wikimedia contact (older forms do not show it), blank clears it.
            WikimediaContact = proposed.WikimediaContact is null ? current.Settings.WikimediaContact
                : string.IsNullOrWhiteSpace(proposed.WikimediaContact) ? null : proposed.WikimediaContact.Trim(),
        };

        var changes = AdminSettings.Diff(current.Settings, proposed);
        if (changes.Count == 0) return new SettingsUpdate.Unchanged(current);

        var at = time.GetUtcNow();
        var audit = changes.Select(c => AuditEntry.Setting(ids.NewId(), at, actor, c)).ToList();
        var version = await store.SaveSettingsAsync(proposed, expectedVersion, actor, at, audit, cancellationToken).ConfigureAwait(false);
        if (version is not { } v) return new SettingsUpdate.Conflict(await CurrentAsync(cancellationToken).ConfigureAwait(false));

        // D-57 / rule own-ai-key-v1: there is no key here to clear. Every user's own key is bound to the provider and base URL it was entered
        // for, so a change of either makes all of them unusable from this save on — none follows to the new host; each user enters a new one.
        return new SettingsUpdate.Saved(new StoredSettings(proposed, v, actor, at), changes);
    }

    public async Task<IReadOnlyList<CredentialStatus>> GetCredentialsAsync(CancellationToken cancellationToken)
    {
        await access.RequireAsync(AccessRight.ChangeSettings, cancellationToken).ConfigureAwait(false);
        return await credentials.GetStatusAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// ADR 0009 §3: an empty value means "keep" (the form never shows the stored value, so an untouched field arrives empty); the same value
    /// as stored writes nothing. Returns whether anything changed.
    /// </summary>
    public async Task<bool> SetCredentialAsync(CredentialKind kind, string? value, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ChangeSettings, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(value)) return false;
        var secret = Secret.Create(value);
        var stored = await credentials.GetAsync(kind, cancellationToken).ConfigureAwait(false);
        if (secret.Equals(stored)) return false;
        await credentials.SetAsync(kind, secret, AuditEntry.Credential(ids.NewId(), time.GetUtcNow(), actor, kind, cleared: false), cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ClearCredentialAsync(CredentialKind kind, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ChangeSettings, cancellationToken).ConfigureAwait(false);
        if (await credentials.GetAsync(kind, cancellationToken).ConfigureAwait(false) is null) return false;
        await credentials.ClearAsync(kind, AuditEntry.Credential(ids.NewId(), time.GetUtcNow(), actor, kind, cleared: true), cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken)
    {
        await access.RequireAsync(AccessRight.SeeAudit, cancellationToken).ConfigureAwait(false);
        return await store.GetAuditAsync(Math.Clamp(limit, 1, MaxAuditPage), cancellationToken).ConfigureAwait(false);
    }

    private async Task<StoredSettings> CurrentAsync(CancellationToken cancellationToken) =>
        await store.GetSettingsAsync(cancellationToken).ConfigureAwait(false) ?? new StoredSettings(AdminSettings.Defaults, 0, null, null);
}
