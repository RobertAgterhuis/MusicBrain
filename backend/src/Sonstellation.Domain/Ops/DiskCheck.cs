namespace Sonstellation.Domain.Ops;

/// <summary>What a job will still write: <see cref="Files"/> to the data folder and <see cref="DatabaseGrowth"/> to the database's disk, in bytes.</summary>
public sealed record DiskDemand(long Files, long DatabaseGrowth);

/// <summary>
/// The free space a job can use: <see cref="DataFree"/> on the data folder's file system and <see cref="DatabaseFree"/> on the database's, when
/// that is known. <see cref="Shared"/> means both are one file system (e.g. two volumes of one Docker Desktop disk).
/// </summary>
public sealed record DiskSpaces(long DataFree, long? DatabaseFree, bool Shared);

/// <summary>The disk a decision is about: the data folder's, the database's, or the one both share.</summary>
public enum DiskVolume
{
    Data,
    Database,
    Shared,
}

/// <summary>The outcome of <see cref="DiskCheck.Decide"/>: <see cref="Required"/> is what must be free on <see cref="Disk"/>, <see cref="Free"/> what is.</summary>
public sealed record DiskDecision(bool Allowed, long Required, long Free, DiskVolume Disk);

/// <summary>
/// Rule <c>disk-check-v2</c> (ADR 0018 §3, CLAUDE.md note 27; v1 counted one disk only). Before any download, extraction or import, the job's
/// demand is set against the free space:
/// <list type="bullet">
/// <item>the data folder must hold the files (a download, plus its extraction for MusicBrainz);</item>
/// <item>the database disk must hold the growth, estimated at 2.5 × the input;</item>
/// <item>when both are one file system, or the database disk is unknown, both demands count together against that one free space.</item>
/// </list>
/// Below that the job is refused before it writes a byte. Estimates saturate instead of overflowing: a demand no disk can meet is refused.
/// </summary>
public static class DiskCheck
{
    public const string Version = "disk-check-v2";

    /// <summary>The database growth factor as a fraction (5 / 2), so the arithmetic stays in whole bytes.</summary>
    public const int GrowthNumerator = 5;

    public const int GrowthDenominator = 2;

    /// <summary>The database growth an input of <paramref name="inputBytes"/> brings: ⌈input × 2.5⌉.</summary>
    public static long DatabaseGrowth(long inputBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputBytes);
        return inputBytes > long.MaxValue / GrowthNumerator ? long.MaxValue
            : ((inputBytes * GrowthNumerator) + GrowthDenominator - 1) / GrowthDenominator;
    }

    /// <summary>A download of <paramref name="compressedBytes"/>: the archive (and, when it is extracted, as much again), then its import.</summary>
    public static DiskDemand ForDownload(long compressedBytes, bool extracts)
    {
        var growth = DatabaseGrowth(compressedBytes); // refuses a negative size first
        return new DiskDemand(extracts ? Add(compressedBytes, compressedBytes) : compressedBytes, growth);
    }

    /// <summary>An import of <paramref name="inputBytes"/> already on disk: only the database grows.</summary>
    public static DiskDemand ForImport(long inputBytes) => new(0, DatabaseGrowth(inputBytes));

    /// <summary>A Wikimedia snapshot of the top 10,000 artists was about 60 MB (2026-12-06); 1 GiB leaves ample room.</summary>
    public const long WikimediaSnapshotEstimate = 1L << 30;

    /// <summary>
    /// The whole demand of updating one source (its download and its import): MusicBrainz is extracted, Discogs is read compressed, Wikimedia
    /// is a snapshot of <see cref="WikimediaSnapshotEstimate"/> whatever <paramref name="publishedBytes"/> says.
    /// </summary>
    public static DiskDemand ForSource(DataSource source, long publishedBytes) => source switch
    {
        DataSource.MusicBrainz => ForDownload(publishedBytes, extracts: true),
        DataSource.Discogs => ForDownload(publishedBytes, extracts: false),
        _ => ForDownload(WikimediaSnapshotEstimate, extracts: false),
    };

    /// <summary>Demands that land on the disks one after the other and all stay (archives are kept, the database keeps growing): their sum, saturated.</summary>
    public static DiskDemand Sum(IEnumerable<DiskDemand> demands)
    {
        // Stryker disable once Statement : Aggregate refuses a null sequence with the same ArgumentNullException; the check only states it.
        ArgumentNullException.ThrowIfNull(demands);
        return demands.Aggregate(new DiskDemand(0, 0), (total, d) => new DiskDemand(Add(total.Files, d.Files), Add(total.DatabaseGrowth, d.DatabaseGrowth)));
    }

    /// <summary>
    /// Rule maintenance-v1's disk check before an index is rebuilt: <c>REINDEX CONCURRENTLY</c> writes a full new copy next to the old one, so the
    /// database disk must hold <paramref name="indexBytes"/> more.
    /// </summary>
    public static DiskDemand ForReindex(long indexBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(indexBytes);
        return new DiskDemand(0, indexBytes);
    }

    public static DiskDecision Decide(DiskDemand demand, DiskSpaces spaces)
    {
        ArgumentNullException.ThrowIfNull(demand);
        ArgumentNullException.ThrowIfNull(spaces);
        ArgumentOutOfRangeException.ThrowIfNegative(demand.Files);
        ArgumentOutOfRangeException.ThrowIfNegative(demand.DatabaseGrowth);
        ArgumentOutOfRangeException.ThrowIfNegative(spaces.DataFree);
        if (spaces.DatabaseFree is not { } databaseFree || spaces.Shared)
        {
            var required = Add(demand.Files, demand.DatabaseGrowth);
            return new DiskDecision(Fits(required, spaces.DataFree), required, spaces.DataFree, DiskVolume.Shared);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(databaseFree, nameof(spaces));
        if (!Fits(demand.Files, spaces.DataFree)) return new DiskDecision(false, demand.Files, spaces.DataFree, DiskVolume.Data);
        return new DiskDecision(Fits(demand.DatabaseGrowth, databaseFree), demand.DatabaseGrowth, databaseFree, DiskVolume.Database);
    }

    /// <summary>A saturated demand (<see cref="long.MaxValue"/>) stands for one no disk can meet.</summary>
    private static bool Fits(long required, long free) => required < long.MaxValue && free >= required;

    private static long Add(long a, long b) => (long)Int128.Min((Int128)a + b, long.MaxValue);
}

/// <summary>
/// Rule <c>delete-guard-v1</c> (review of slice 4.1, M2): an import may delete at most 5 % of the rows of a guarded catalogue table
/// (<c>catalog.artist</c>, <c>catalog.relation</c>) in one run. More means the input is most likely short or broken, so the apply is rolled back,
/// unless an administrator explicitly allowed a large delete for that run.
/// </summary>
public static class DeleteGuard
{
    public const string Version = "delete-guard-v1";

    public const int MaxPercent = 5;

    public static bool Allows(long rowsBefore, long deleted, bool allowLargeDelete)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowsBefore);
        ArgumentOutOfRangeException.ThrowIfNegative(deleted);
        return allowLargeDelete || (Int128)deleted * 100 <= (Int128)rowsBefore * MaxPercent;
    }
}
