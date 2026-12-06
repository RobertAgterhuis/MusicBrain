namespace Sonstellation.Domain.Paths;

/// <summary>
/// FR-050 rule <see cref="Version"/>: besides the chosen route, up to <see cref="MaxAlternatives"/> further shortest routes, in the order of
/// <see cref="PathRules.Compare"/> right after the chosen one. The order is total and monotone under concatenation (a better prefix stays
/// better whatever follows it), so the k best routes are found by keeping only the k best chains per node (k-best over the parent graph)
/// instead of enumerating every shortest route. Pure and deterministic (NFR-02).
/// </summary>
public static class PathAlternatives
{
    public const string Version = "path-alternatives-v1";

    /// <summary>How many routes besides the chosen one are returned at most.</summary>
    public const int MaxAlternatives = 3;

    /// <summary>The chosen route plus the alternatives: the k of the k-best selection.</summary>
    public const int Routes = MaxAlternatives + 1;

    /// <summary>
    /// Offers <paramref name="candidate"/> to <paramref name="best"/>, a list kept sorted by <see cref="PathRules.Compare"/> and at most
    /// <paramref name="k"/> long. True when the candidate is now among the k best; a chain already in the list is not added twice.
    /// </summary>
    public static bool Keep(List<PathChain> best, PathChain candidate, int k)
    {
        ArgumentNullException.ThrowIfNull(best);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        var at = best.Count;
        while (at > 0 && PathRules.Compare(candidate, best[at - 1]) < 0) at--;
        if (at > 0 && PathRules.Compare(candidate, best[at - 1]) == 0) return false;
        if (at >= k) return false;
        best.Insert(at, candidate);
        if (best.Count > k) best.RemoveAt(k);
        return true;
    }
}
