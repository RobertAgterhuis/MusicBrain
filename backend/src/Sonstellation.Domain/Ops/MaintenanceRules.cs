using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>When an index counts as bloated: at least <see cref="Percent"/> of it and at least <see cref="MinBytes"/> bytes are estimated waste.</summary>
public sealed record ReindexThreshold(int Percent, long MinBytes)
{
    /// <summary>30 % and 64 MiB: below that a rebuild costs more I/O than it gives back, and the estimate's error (±10–20 %) matters.</summary>
    public static ReindexThreshold Default { get; } = new(30, 64L << 20);
}

/// <summary>
/// Rule <c>maintenance-v2</c> (slice 4.4, D-54; v2 after the 4.4 review): what database maintenance may touch after an import.
/// <list type="bullet">
/// <item>Only schema <see cref="Schema"/>: the imports write nothing else. Personal, admin and ops tables are small, changed row by row and
/// left to autovacuum; rebuilding their indexes would gain nothing and risk locks on what users write.</item>
/// <item>An index is rebuilt when its estimated bloat reaches the threshold (both share and bytes), and only when the database disk has the
/// room rule <see cref="ReindexSpace"/> asks for.</item>
/// <item>A failed <c>REINDEX CONCURRENTLY</c> leaves an invalid index named <c>…_ccnew</c> (or <c>…_ccold</c>, numbered when there are several);
/// such leftovers are dropped at the start of every attempt, again before the rebuilds, and right after a rebuild that failed.</item>
/// <item>A <b>valid</b> index with such a name is not ours to judge (<see cref="IsSuspectName"/>): it is reported as a warning, never dropped
/// and never rebuilt.</item>
/// </list>
/// </summary>
public static partial class MaintenanceRules
{
    public const string Version = "maintenance-v2";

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

    /// <summary>A valid index that carries the name of a rebuild copy: reported, never dropped and never rebuilt.</summary>
    public static bool IsSuspectName(string indexName, bool valid)
    {
        ArgumentNullException.ThrowIfNull(indexName);
        return valid && LeftoverName().IsMatch(indexName);
    }

    [GeneratedRegex(@"_cc(new|old)[0-9]*\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeftoverName();
}

/// <summary>
/// Rule <c>reindex-space-v1</c> (4.4 review, M2): the free space the <b>database</b> disk must have before <c>REINDEX INDEX CONCURRENTLY</c> of
/// one index. The rebuild writes a full new copy next to the old one and may spill its sort to temporary files of about the same size (twice
/// the index), the write-ahead log may grow to <c>max_wal_size</c> meanwhile, and a reserve of 5 % of the disk, at least 2 GiB, stays free: a
/// database disk that fills up stops PostgreSQL (and, under Docker Desktop, Docker itself: the incident of working note 27). The disk must be
/// the database's own: when the worker does not know it, no index is rebuilt.
/// </summary>
public static class ReindexSpace
{
    public const string Version = "reindex-space-v1";

    public const long MinReserveBytes = 2L << 30;

    public const int ReservePercent = 5;

    /// <summary>Bytes that must be free; saturates. <paramref name="diskTotalBytes"/>: the size of the database disk, null when unknown (then the reserve is the minimum).</summary>
    public static long Required(long indexBytes, long maxWalBytes, long? diskTotalBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(indexBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxWalBytes);
        if (diskTotalBytes is { } total) ArgumentOutOfRangeException.ThrowIfNegative(total);
        var reserve = Math.Max(MinReserveBytes, (diskTotalBytes ?? 0) / (100 / ReservePercent));
        return (long)Int128.Min(((Int128)indexBytes * 2) + maxWalBytes + reserve, long.MaxValue);
    }

    public static bool Allows(long freeBytes, long requiredBytes) => freeBytes >= requiredBytes;
}
