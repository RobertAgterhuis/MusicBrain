using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Ports;

/// <summary>
/// FR-090: accounts in schema <c>personal</c>. Every implementation runs under row-level security (NFR-05): a call sees the caller's own rows
/// and nothing else, whatever its SQL says.
/// </summary>
public interface IPersonalAccountStore
{
    /// <summary>
    /// The account of <paramref name="identity"/>, created on first use with <paramref name="newId"/> and <paramref name="now"/>. Idempotent and
    /// safe under concurrency: two first requests of the same person end with one account.
    /// </summary>
    Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken);
}
