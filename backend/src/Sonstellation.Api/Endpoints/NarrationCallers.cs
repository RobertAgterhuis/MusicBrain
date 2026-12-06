using System.Security.Cryptography;
using System.Text;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// NFR-08 / NFR-06: who a narration is charged to. A signed-in user by token subject; an anonymous caller by a keyed hash (HMAC-SHA-256) of the
/// client address, so the ledger never holds an IP address and the bucket cannot be computed without the key. The key comes from the
/// environment (<c>Narration__ClientBucketKey</c>, at least 32 characters); only Development may run with a key generated at start-up.
/// </summary>
internal sealed class NarrationCallers
{
    private readonly byte[] key;

    private NarrationCallers(byte[] key) => this.key = key;

    public bool KeyIsEphemeral { get; private init; }

    public static NarrationCallers FromConfiguration(string? configuredKey, bool allowEphemeral, Func<byte[]> ephemeralKey)
    {
        if (!string.IsNullOrEmpty(configuredKey))
        {
            if (configuredKey.Length < 32) throw new InvalidOperationException("Narration__ClientBucketKey needs at least 32 characters.");
            return new NarrationCallers(Encoding.UTF8.GetBytes(configuredKey));
        }

        if (!allowEphemeral)
        {
            throw new InvalidOperationException("Set Narration__ClientBucketKey in the environment: anonymous AI quotas need a stable key (NFR-08).");
        }

        ArgumentNullException.ThrowIfNull(ephemeralKey);
        return new NarrationCallers(ephemeralKey()) { KeyIsEphemeral = true };
    }

    public NarrationCaller For(ICurrentUser user, HttpContext context)
    {
        if (user.IsAuthenticated && !string.IsNullOrEmpty(user.Subject)) return new NarrationCaller("user:" + Shorten(user.Subject));
        var address = Network(context.Connection.RemoteIpAddress);
        return new NarrationCaller("anon:" + Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(address)))[..32]);
    }

    // One IPv6 subscriber gets a whole /64, so the bucket is the /64 (security review M1); IPv4 and IPv4-mapped addresses stay per address.
    internal static string Network(System.Net.IPAddress? ip)
    {
        if (ip is null) return "unknown";
        if (ip.IsIPv4MappedToIPv6) return ip.MapToIPv4().ToString();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new System.Net.IPAddress(bytes) + "/64";
    }

    // The ledger column holds 100 characters; an unusually long subject is hashed instead of cut, so two subjects never share a bucket.
    private static string Shorten(string subject) =>
        subject.Length <= 90 ? subject : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));
}
