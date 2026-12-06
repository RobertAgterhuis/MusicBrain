using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Platform;

/// <summary>Time-ordered ids (UUIDv7). The only place outside tests that creates new GUIDs (architecture rule 7).</summary>
public sealed class GuidV7IdGenerator(TimeProvider time) : IIdGenerator
{
    public Guid NewId() => Guid.CreateVersion7(time.GetUtcNow());
}

/// <summary>Secrets (share-link tokens, D-41) from the operating system's CSPRNG.</summary>
public sealed class CryptoSecretGenerator : ISecretGenerator
{
    public byte[] NewBytes(int count) => System.Security.Cryptography.RandomNumberGenerator.GetBytes(count);
}

/// <summary>
/// SplitMix64: a fixed, documented algorithm, so the same seed gives the same sequence on every platform and .NET version
/// (System.Random's seeded output is not guaranteed across versions). FR-060, NFR-02.
/// </summary>
public sealed class SplitMixRandomSource : IRandomSource
{
    public IRandom Create(long seed) => new SplitMix64(unchecked((ulong)seed));

    private sealed class SplitMix64(ulong state) : IRandom
    {
        private ulong _state = state;

        public int NextIndex(int maxExclusive)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
            _state = unchecked(_state + 0x9E3779B97F4A7C15UL);
            var z = _state;
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            z ^= z >> 31;
            return (int)(z % (ulong)maxExclusive);
        }
    }
}
