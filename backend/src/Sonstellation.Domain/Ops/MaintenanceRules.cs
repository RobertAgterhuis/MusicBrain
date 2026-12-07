using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>When an index counts as bloated: at least <see cref="Percent"/> of it and at least <see cref="MinBytes"/> bytes are estimated waste.</summary>
public sealed record ReindexThreshold(int Percent, long MinBytes)
{
    /// <summary>30 % and 64 MiB: below that a rebuild costs more I/O than it gives back, and the estimate's error (±10–20 %) matters.</summary>
    public static ReindexThreshold Default { get; } = new(30, 64L << 20);
}

/// <summary>
/// Rule <c>maintenance-v1</c> (slice 4.4, D-54): what database maintenance may touch after an import.
/// <list type="bullet">
/// <item>Only schema <see cref="Schema"/>: the imports write nothing else. Personal, admin and ops tables are small, changed row by row and
/// left to autovacuum; rebuilding their indexes would gain nothing and risk locks on what users write.</item>
/// <item>An index is rebuilt when its estimated bloat reaches the threshold (both share and bytes), and only when the database disk can hold a
/// second copy (rule disk-check-v2, <see cref="DiskCheck.ForReindex"/>).</item>
/// <item>A failed <c>REINDEX CONCURRENTLY</c> leaves an invalid index named <c>…_ccnew</c> (or <c>…_ccold</c>, numbered when there are several);
/// such leftovers are dropped at the start of every run. A valid index with such a name is never touched.</item>
/// </list>
/// </summary>
public static partial class MaintenanceRules
{
    public const string Version = "maintenance-v1";

    public const string Schema = "catalog";

    public static bool MayMaintain(string schema) => string.Equals(schema, Schema, StringComparison.Ordinal);

    public static bool NeedsReindex(long indexBytes, long estimatedBloatBytes, ReindexThreshold threshold)
    {
        ArgumentNullException.ThrowIfNull(threshold);
        ArgumentOutOfRangeException.ThrowIfNegative(indexBytes);
        if (estimatedBloatBytes < threshold.MinBytes || indexBytes == 0) return false;
        return (Int128)estimatedBloatBytes * 100 >= (Int128)indexBytes * threshold.Percent;
    }

    public static bool IsLeftover(string indexName, bool valid)
    {
        ArgumentNullException.ThrowIfNull(indexName);
        return !valid && LeftoverName().IsMatch(indexName);
    }

    [GeneratedRegex(@"_cc(new|old)[0-9]*\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeftoverName();
}
