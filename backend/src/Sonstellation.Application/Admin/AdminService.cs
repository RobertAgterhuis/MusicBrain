using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;

namespace Sonstellation.Application.Admin;

/// <summary>Raised when a non-admin reaches an admin use case: the domain check behind the UI and the endpoint policy (ADR 0004 §5).</summary>
public sealed class AdminAccessDeniedException() : Exception("Administrator role required.");

public abstract record SettingsUpdate
{
    private SettingsUpdate() { }

    public sealed record Invalid(IReadOnlyList<(string Field, string Message)> Errors) : SettingsUpdate;

    /// <summary>Someone saved in between: the caller's version is stale. Nothing written.</summary>
    public sealed record Conflict(StoredSettings Current) : SettingsUpdate;

    /// <summary>Same values as stored: nothing written, no audit row (idempotent save).</summary>
    public sealed record Unchanged(StoredSettings Current) : SettingsUpdate;

    /// <summary><paramref name="CredentialCleared"/>: the endpoint moved, so its stored key was removed (it must not follow to a new host).</summary>
    public sealed record Saved(StoredSettings Current, IReadOnlyList<SettingChange> Changes, bool CredentialCleared = false) : SettingsUpdate;
}

/// <summary>FR-110: admin settings and external-service credentials, every change audited (who, when, old → new; secrets never).</summary>
public sealed class AdminService(IAdminStore store, ICredentialStore credentials, ICurrentUser user, TimeProvider time, IIdGenerator ids)
{
    public const int MaxAuditPage = 200;

    public async Task<StoredSettings> GetSettingsAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        return await CurrentAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<SettingsUpdate> UpdateSettingsAsync(AdminSettings proposed, int expectedVersion, CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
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

        // ADR 0011 §6 (FR-111): a data processing agreement is confirmed for one provider endpoint. Changing the provider or its base URL clears
        // the confirmation in the same save, so personal content stops at once; the admin confirms the new provider in a separate save.
        if (proposed.Provider != current.Settings.Provider
            || !string.Equals(proposed.OpenAiCompatibleBaseUrl, current.Settings.OpenAiCompatibleBaseUrl, StringComparison.Ordinal))
        {
            proposed = proposed with { ProviderDpaConfirmed = false };
        }

        var changes = AdminSettings.Diff(current.Settings, proposed);
        if (changes.Count == 0) return new SettingsUpdate.Unchanged(current);

        var at = time.GetUtcNow();
        var audit = changes.Select(c => AuditEntry.Setting(ids.NewId(), at, actor, c)).ToList();
        var version = await store.SaveSettingsAsync(proposed, expectedVersion, actor, at, audit, cancellationToken).ConfigureAwait(false);
        if (version is not { } v) return new SettingsUpdate.Conflict(await CurrentAsync(cancellationToken).ConfigureAwait(false));

        // ADR 0009 §3: the openai-compatible key is bound to its endpoint. A new base URL would otherwise receive the stored key without the
        // admin ever seeing it, so the key is cleared (audited) and must be entered again for the new endpoint.
        var cleared = changes.Any(c => c.Field == AdminSettings.Fields.OpenAiCompatibleBaseUrl)
            && await credentials.GetAsync(CredentialKind.OpenAiCompatible, cancellationToken).ConfigureAwait(false) is not null;
        if (cleared)
        {
            await credentials.ClearAsync(CredentialKind.OpenAiCompatible,
                AuditEntry.Credential(ids.NewId(), at, actor, CredentialKind.OpenAiCompatible, cleared: true), cancellationToken).ConfigureAwait(false);
        }

        return new SettingsUpdate.Saved(new StoredSettings(proposed, v, actor, at), changes, cleared);
    }

    public Task<IReadOnlyList<CredentialStatus>> GetCredentialsAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        return credentials.GetStatusAsync(cancellationToken);
    }

    /// <summary>
    /// ADR 0009 §3: an empty value means "keep" (the form never shows the stored value, so an untouched field arrives empty); the same value
    /// as stored writes nothing. Returns whether anything changed.
    /// </summary>
    public async Task<bool> SetCredentialAsync(CredentialKind kind, string? value, CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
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
        var actor = RequireAdmin();
        if (await credentials.GetAsync(kind, cancellationToken).ConfigureAwait(false) is null) return false;
        await credentials.ClearAsync(kind, AuditEntry.Credential(ids.NewId(), time.GetUtcNow(), actor, kind, cleared: true), cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    public Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken)
    {
        RequireAdmin();
        return store.GetAuditAsync(Math.Clamp(limit, 1, MaxAuditPage), cancellationToken);
    }

    private async Task<StoredSettings> CurrentAsync(CancellationToken cancellationToken) =>
        await store.GetSettingsAsync(cancellationToken).ConfigureAwait(false) ?? new StoredSettings(AdminSettings.Defaults, 0, null, null);

    private Actor RequireAdmin()
    {
        if (!user.IsAuthenticated || !user.IsAdministrator || string.IsNullOrEmpty(user.Subject)) throw new AdminAccessDeniedException();
        return new Actor(user.Subject, user.Name);
    }
}
