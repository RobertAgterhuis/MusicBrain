using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;
using Secret = Sonstellation.Domain.Common.Secret;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// D-57 / ADR 0009 amendment 4.7: how a user's own AI key is encrypted. The Data Protection purpose chain names the owner and the provider
/// endpoint the key was entered for, so a ciphertext is bound to both: a row copied to another owner, or re-labelled for another provider
/// or address, does not decrypt. Only <see cref="PostgresOwnAiStore"/> (encrypt) and <see cref="PostgresCallerAiKey"/> (decrypt) use it.
/// </summary>
internal static class OwnAiKeyCipher
{
    public const string Purpose = "Sonstellation.OwnAiKey.v1";

    public static IDataProtector For(IDataProtectionProvider protection, UserId owner, AiKeyBinding binding) =>
        protection.CreateProtector(Purpose, "owner:" + owner.Value.ToString("D"), "provider:" + binding.Provider, "endpoint:" + binding.Endpoint);
}

/// <summary>
/// D-57 on PostgreSQL: <c>personal.ai_key</c> and <c>personal.ai_budget</c> (forced row-level security, one row per owner). Manages the
/// key and the cap; it never reads a ciphertext back.
/// </summary>
public sealed class PostgresOwnAiStore(PersonalSession session, IDataProtectionProvider protection) : IOwnAiStore
{
    public Task<OwnAiKeyRecord?> GetKeyAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var row = await db.AiKeys.AsNoTracking().Where(k => k.OwnerId == owner.Value)
                .Select(k => new { k.Provider, k.Endpoint, k.Hint, k.SetAt }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            return row is null ? null : new OwnAiKeyRecord(new AiKeyBinding(row.Provider, row.Endpoint), row.Hint, row.SetAt);
        }, cancellationToken);

    public Task SetKeyAsync(UserId owner, AiKeyBinding binding, Secret key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(key);
        var ciphertext = OwnAiKeyCipher.For(protection, owner, binding).Protect(key.Reveal());
        var hint = key.Hint;
        // One statement, so two tabs saving at once end with one whole row (the last write), never a mix of two keys' columns.
        return session.AsOwnerAsync(owner, async (db, ct) => await db.Database.ExecuteSqlAsync($"""
            INSERT INTO personal.ai_key (owner_id, provider, endpoint, ciphertext, hint, set_at)
            VALUES ({owner.Value}, {binding.Provider}, {binding.Endpoint}, {ciphertext}, {hint}, {now})
            ON CONFLICT (owner_id) DO UPDATE
            SET provider = EXCLUDED.provider, endpoint = EXCLUDED.endpoint, ciphertext = EXCLUDED.ciphertext, hint = EXCLUDED.hint,
                set_at = EXCLUDED.set_at
            """, ct).ConfigureAwait(false), cancellationToken);
    }

    public Task<bool> RemoveKeyAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
            await db.AiKeys.Where(k => k.OwnerId == owner.Value).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0, cancellationToken);

    public Task<decimal?> GetMonthlyCapAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
            await db.AiBudgets.AsNoTracking().Where(b => b.OwnerId == owner.Value).Select(b => (decimal?)b.MonthlyCapEur)
                .SingleOrDefaultAsync(ct).ConfigureAwait(false), cancellationToken);

    public Task SetMonthlyCapAsync(UserId owner, decimal capEur, DateTimeOffset now, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => await db.Database.ExecuteSqlAsync($"""
            INSERT INTO personal.ai_budget (owner_id, monthly_cap_eur, updated_at) VALUES ({owner.Value}, {capEur}, {now})
            ON CONFLICT (owner_id) DO UPDATE SET monthly_cap_eur = EXCLUDED.monthly_cap_eur, updated_at = EXCLUDED.updated_at
            """, ct).ConfigureAwait(false), cancellationToken);
}

/// <summary>
/// D-57, the core rule on PostgreSQL: the one place a stored AI key is decrypted. It has no parameter for a user — the caller is the
/// validated token's identity (<see cref="ICurrentUser"/>), their account is looked up under that identity's row-level security, and the
/// key row is read as that owner: the query names the owner, the database's forced policy admits only the owner's row, and the ciphertext
/// decrypts only under the owner's purpose. Any one of the three alone already keeps another user's key out.
/// </summary>
public sealed partial class PostgresCallerAiKey(
    ICurrentUser user, IPersonalAccountStore accounts, PersonalSession session, IDataProtectionProvider protection, ILogger<PostgresCallerAiKey> log)
    : ICallerAiKey
{
    public async Task<CallerAi?> GetAsync(AiKeyBinding binding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (Identity() is not { } identity) return null;
        // Signed in but never stored anything personal: no account row yet, so no key and the default cap.
        if (await accounts.FindAsync(identity, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return new CallerAi(OwnAiKeyState.NotSet, OwnAiKey.DefaultMonthlyCapEur);
        }

        var owner = account.Id;
        return await session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var stored = await db.AiKeys.AsNoTracking().Where(k => k.OwnerId == owner.Value)
                .Select(k => new { k.Provider, k.Endpoint }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            var cap = await db.AiBudgets.AsNoTracking().Where(b => b.OwnerId == owner.Value).Select(b => (decimal?)b.MonthlyCapEur)
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            return new CallerAi(
                OwnAiKey.StateOf(stored is null ? null : new AiKeyBinding(stored.Provider, stored.Endpoint), binding),
                cap ?? OwnAiKey.DefaultMonthlyCapEur);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Secret?> RevealAsync(AiKeyBinding binding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (Identity() is not { } identity) return null;
        if (await accounts.FindAsync(identity, cancellationToken).ConfigureAwait(false) is not { } account) return null;

        var owner = account.Id;
        // Rule own-ai-key-v1 in the query itself: only a key entered for exactly this provider and address is read at all.
        var ciphertext = await session.AsOwnerAsync(owner, async (db, ct) =>
            await db.AiKeys.AsNoTracking()
                .Where(k => k.OwnerId == owner.Value && k.Provider == binding.Provider && k.Endpoint == binding.Endpoint)
                .Select(k => k.Ciphertext).SingleOrDefaultAsync(ct).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        if (ciphertext is null) return null;
        try
        {
            return Secret.Create(OwnAiKeyCipher.For(protection, owner, binding).Unprotect(ciphertext));
        }
        catch (CryptographicException)
        {
            // A lost key ring, or a row that was not written for this owner and endpoint: unreadable means no key. Never log the ciphertext
            // or whose it is.
            LogUnreadable(log);
            return null;
        }
    }

    private OidcIdentity? Identity() => user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "A stored own AI key cannot be decrypted (key ring changed?); its owner must enter it again.")]
    private static partial void LogUnreadable(ILogger logger);
}
