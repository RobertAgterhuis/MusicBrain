using System.Security.Cryptography;
using System.Text;
using Sonstellation.Application.Ports;

namespace Sonstellation.Application.Narration;

/// <summary>Who a model call is charged to: always a signed-in user (D-57). <see cref="Bucket"/> names them in the usage ledger.</summary>
public sealed record NarrationCaller(string Bucket);

/// <summary>
/// NFR-08 / D-57: the ledger bucket of the signed-in caller, from the token subject. An anonymous caller has none: no model is ever called
/// for them, so there is no anonymous bucket (and no address or hash of one in the ledger).
/// </summary>
public static class AiCallers
{
    public static NarrationCaller? For(ICurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.IsAuthenticated && !string.IsNullOrEmpty(user.Subject) ? new NarrationCaller("user:" + Shorten(user.Subject)) : null;
    }

    // The ledger column holds 100 characters; an unusually long subject is hashed instead of cut, so two subjects never share a bucket.
    private static string Shorten(string subject) =>
        subject.Length <= 90 ? subject : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));
}
