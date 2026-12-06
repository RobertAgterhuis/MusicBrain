using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Exploration;

/// <summary>FR-060: an artist the surprise may land on, at its breadth-first distance from the centre.</summary>
public readonly record struct SurpriseCandidate(Guid Id, int Distance, double Prominence);

/// <summary>
/// FR-060, rule <see cref="RuleVersion"/>: "a less-explored region at graph distance 2–4, seeded". Among the candidates at distance
/// <see cref="MinDistance"/>–<see cref="MaxDistance"/>, the less prominent half (ties at the cut kept by MBID order) is the pool; the pool,
/// ordered by MBID, is indexed by a hash of the seed, the centre and the data version. Same seed + centre + data version → same target;
/// a new data version may move it (the pool changes anyway).
/// </summary>
public static class SurpriseRule
{
    public const string RuleVersion = "surprise-v1";
    public const int MinDistance = 2;
    public const int MaxDistance = 4;

    /// <summary>Largest seed: 2^53 − 1, so a seed survives a round trip through a JavaScript number in a URL.</summary>
    public const long MaxSeed = 9_007_199_254_740_991;

    /// <summary>The pool the seed chooses from, in MBID order. Candidates outside 2–4 are ignored.</summary>
    public static IReadOnlyList<SurpriseCandidate> Pool(IEnumerable<SurpriseCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var inRange = candidates
            .Where(c => c.Distance is >= MinDistance and <= MaxDistance)
            .DistinctBy(c => c.Id)
            .OrderBy(c => c.Prominence)
            .ThenBy(c => c.Id)
            .ToList();
        var keep = (inRange.Count + 1) / 2;
        return [.. inRange.Take(keep).OrderBy(c => c.Id)];
    }

    /// <summary>The surprise target, or null when there is no candidate at distance 2–4 (an isolated centre).</summary>
    public static SurpriseCandidate? Pick(IEnumerable<SurpriseCandidate> candidates, Mbid centre, long seed, DataVersion version)
    {
        if (seed is < 0 or > MaxSeed) throw new ArgumentOutOfRangeException(nameof(seed));
        var pool = Pool(candidates);
        if (pool.Count == 0) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{RuleVersion}|{centre.Value:D}|{seed}|{version.Value}"));
        var index = (int)(BinaryPrimitives.ReadUInt64BigEndian(hash) % (ulong)pool.Count);
        return pool[index];
    }
}
