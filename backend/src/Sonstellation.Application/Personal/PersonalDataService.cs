using System.Globalization;
using System.Text;
using System.Text.Json;
using Sonstellation.Application.Admin;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>NFR-06: the data export as a ZIP and its file name.</summary>
public sealed record PersonalDataExport(string FileName, byte[] Content);

/// <summary>
/// NFR-06 (GDPR access and erasure): "download my data" — every row the caller owns in every personal table, their AI usage and their notes
/// as Markdown — and "delete my account" — every owned row in one transaction, then the queue entry for the identity provider (D-42).
/// Deleting never creates an account and may be repeated. When the administrator confirms the sign-in account is removed, an account the
/// person started again in the meantime is deleted too and only then is their AI usage made anonymous (security review of slice 3.6: the
/// daily quota keeps counting while the sign-in still works).
/// </summary>
public sealed class PersonalDataService(
    PersonalAccountService accounts, IPersonalAccountStore accountStore, IPersonalDataStore data, IAccountDeletionStore deletions,
    ICurrentUser user, TimeProvider time, IIdGenerator ids)
{
    public const string Folder = "sonstellation-my-data";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public async Task<PersonalDataExport> ExportAsync(string usageBucket, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(usageBucket);
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var tables = await data.ExportAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var usage = await deletions.ExportUsageAsync(usageBucket, cancellationToken).ConfigureAwait(false);
        var at = time.GetUtcNow();

        var files = new List<VaultFile> { new("README.md", Readme(account, at, tables)) };
        files.AddRange(tables.Select(t => new VaultFile($"tables/{t.Name}.json", Pretty(t.RowsJson))));
        files.Add(new VaultFile("ai-usage.json", Pretty(usage)));
        files.AddRange(Notes(tables));
        return new PersonalDataExport($"{Folder}.zip", VaultArchive.Zip(Folder, files));
    }

    /// <summary>Deletes the caller's personal data; <see cref="SignInRequiredException"/> without a valid identity.</summary>
    public async Task DeleteAsync(string usageBucket, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(usageBucket);
        var identity = (user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null) ?? throw new SignInRequiredException();
        await DeleteDataAsync(identity, cancellationToken).ConfigureAwait(false);

        // The data is gone: the queue entry must follow even if the caller disconnects now (both steps may be repeated).
        await deletions.RecordAsync(identity, usageBucket, ids.NewId(), time.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>D-42: deleted users whose sign-in account is still to be removed (administrators only).</summary>
    public Task<IReadOnlyList<PendingAccountDeletion>> PendingAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        return deletions.ListPendingAsync(cancellationToken);
    }

    /// <summary>D-42: an administrator confirms the sign-in account is gone; audited without naming the user.</summary>
    public async Task<bool> ResolveAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
        if (await deletions.GetAsync(id, cancellationToken).ConfigureAwait(false) is not { } entry) return false;
        if (OidcIdentity.From(entry.Issuer, entry.Subject) is { } identity) await DeleteDataAsync(identity, cancellationToken).ConfigureAwait(false);
        return await deletions.ResolveAsync(id, AuditEntry.AccountDeletionHandled(ids.NewId(), time.GetUtcNow(), actor), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task DeleteDataAsync(OidcIdentity identity, CancellationToken cancellationToken)
    {
        if (await accountStore.FindAsync(identity, cancellationToken).ConfigureAwait(false) is { } account)
        {
            await data.DeleteAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private Actor RequireAdmin()
    {
        if (!user.IsAuthenticated || !user.IsAdministrator || string.IsNullOrEmpty(user.Subject)) throw new AdminAccessDeniedException();
        return new Actor(user.Subject, user.Name);
    }

    private static string Pretty(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc.RootElement, Indented) + "\n";
    }

    /// <summary>Every note (artist, release group or relation) as its own Markdown file, the text exactly as written.</summary>
    private static IEnumerable<VaultFile> Notes(IReadOnlyList<OwnedTable> tables)
    {
        var notes = tables.FirstOrDefault(t => t.Name == "note");
        if (notes is null) yield break;
        using var doc = JsonDocument.Parse(notes.RowsJson);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            var kind = row.GetProperty("target_kind").GetString() switch
            {
                "Artist" => "artist",
                "ReleaseGroup" => "release-group",
                "Relation" => "relation",
                _ => "other",
            };
            var target = row.GetProperty("target_id").GetGuid();
            yield return new VaultFile($"notes/{kind}--{target}.md", $"{row.GetProperty("body").GetString()}\n");
        }
    }

    private static string Readme(User account, DateTimeOffset at, IReadOnlyList<OwnedTable> tables)
    {
        var md = new StringBuilder();
        md.Append("# Your data in Sonstellation\n\n");
        md.Append(CultureInfo.InvariantCulture, $"Exported {at.UtcDateTime:yyyy-MM-dd HH:mm} UTC for account `{account.Id.Value}` (created {account.CreatedAt.UtcDateTime:yyyy-MM-dd}).\n\n");
        md.Append("Sonstellation keeps no name or e-mail address: your account is the sign-in service's issuer and subject only.\n\n");
        md.Append("- `tables/` — every row you own in every personal table, as stored (one JSON file per table).\n");
        md.Append("- `notes/` — each note as Markdown, exactly as you wrote it (`{kind}--{id}.md`).\n");
        md.Append("- `ai-usage.json` — your AI narrations and questions: when, which model, tokens and cost.\n\n");
        md.Append("Your own AI key is not in this download, in no form: `tables/ai_key.json` says only that one is stored, for which provider and ");
        md.Append("address, and since when. You have the key itself at your provider.\n\n");
        md.Append("`tables/map.json` holds the secret of every map you share (`share_token`): anyone with it can open that map until you stop ");
        md.Append("sharing it, so keep this download as private as the link.\n\n");
        md.Append("Tables: ");
        md.Append(string.Join(", ", tables.Select(t => $"`{t.Name}`")));
        md.Append(".\n");
        return md.ToString();
    }
}
