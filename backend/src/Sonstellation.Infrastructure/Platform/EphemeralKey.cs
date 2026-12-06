using System.Security.Cryptography;

namespace Sonstellation.Infrastructure.Platform;

/// <summary>Brief §7: randomness lives in adapters. A key that lives only as long as the process (Development fallbacks).</summary>
public static class EphemeralKey
{
    public static byte[] Generate(int bytes = 32) => RandomNumberGenerator.GetBytes(bytes);
}
