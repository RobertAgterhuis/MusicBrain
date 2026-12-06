using Microsoft.EntityFrameworkCore;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// NFR-05, second enforcement of <see cref="OwnerAccess"/>: the one way into schema <c>personal</c>. Each unit of work runs in its own
/// transaction that (1) sets <c>app.user_id</c> (or, only to resolve an account, <c>app.issuer</c> + <c>app.subject</c>) with
/// <c>set_config(…, is_local =&gt; true)</c> and (2) switches to the non-login role <see cref="Role"/> with <c>SET LOCAL ROLE</c>. That role is
/// no superuser, does not own the tables and cannot bypass row-level security, so a forgotten owner filter in our own queries still returns
/// only the caller's rows. Both settings end with the transaction, so a pooled connection never carries them to the next request.
/// <para>
/// Limit (security review, slice 3.1): this is no defence against injected SQL — such SQL could <c>RESET ROLE</c> or set another
/// <c>app.user_id</c>. Personal queries are parameterised only; a least-privilege login for the API is on the BACKLOG (D-20). The context's
/// <see cref="PersonalSessionGuard"/> refuses every command outside a unit of work, so nobody can query the schema around this class.
/// </para>
/// </summary>
public sealed class PersonalSession(PersonalDbContext db)
{
    public const string Role = "sonstellation_personal";

    /// <summary>Run <paramref name="work"/> as <paramref name="owner"/>: only that user's rows are visible or writable.</summary>
    public Task<T> AsOwnerAsync<T>(UserId owner, Func<PersonalDbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        RunAsync([("app.user_id", owner.Value.ToString("D"))], work, cancellationToken);

    /// <summary>Run <paramref name="work"/> for the account of <paramref name="identity"/> before its id is known (first sign-in).</summary>
    public Task<T> AsIdentityAsync<T>(OidcIdentity identity, Func<PersonalDbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return RunAsync([("app.issuer", identity.Issuer), ("app.subject", identity.Subject)], work, cancellationToken);
    }

    /// <summary>D-41: run <paramref name="work"/> as an anonymous viewer of the map whose share token is <paramref name="token"/>.</summary>
    public Task<T> AsShareViewerAsync<T>(string token, Func<PersonalDbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        return RunAsync([("app.share_token", token)], work, cancellationToken);
    }

    /// <summary>
    /// NFR-06 / D-38: run the trail retention. The database lets this purpose see and delete only trails not kept as a map whose last step is
    /// before <paramref name="cutoff"/>.
    /// </summary>
    public Task<T> AsTrailRetentionAsync<T>(DateTimeOffset cutoff, Func<PersonalDbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        RunAsync([("app.purpose", "trail-retention"), ("app.retention_cutoff", cutoff.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))],
            work, cancellationToken);

    /// <summary>
    /// Slice 4.0l: every setting and the role switch in one statement (one round trip). <c>set_config('role', …, true)</c> is
    /// <c>SET LOCAL ROLE</c>; the role is listed last. Keys and values are bound parameters; only the constant role name is in the text.
    /// </summary>
    internal static string SettingsSql(int count) =>
        "SELECT " + string.Concat(Enumerable.Range(0, count).Select(i => $"set_config({{{2 * i}}}, {{{(2 * i) + 1}}}, true), "))
        + $"set_config('role', '{Role}', true)";

    private async Task<T> RunAsync<T>(
        IReadOnlyList<(string Key, string Value)> settings, Func<PersonalDbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("A personal unit of work cannot be nested: each runs in its own transaction.");
        }

        db.InSession = true;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync(SettingsSql(settings.Count), [.. settings.SelectMany(s => new object[] { s.Key, s.Value })], cancellationToken)
                .ConfigureAwait(false);
            var result = await work(db, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            db.InSession = false;
            db.ChangeTracker.Clear();
        }
    }
}
