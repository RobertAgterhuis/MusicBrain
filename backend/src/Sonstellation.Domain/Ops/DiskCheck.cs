namespace Sonstellation.Domain.Ops;

/// <summary>The outcome of <see cref="DiskCheck.Decide"/>: <see cref="Required"/> is what must be free, <see cref="Free"/> what is.</summary>
public sealed record DiskDecision(bool Allowed, long Required, long Free);

/// <summary>
/// Rule <c>disk-check-v1</c> (ADR 0018 §3, CLAUDE.md note 27): before any download or import, the free space must be at least the estimate
/// × 2.5 (the compressed file, its extraction and the database growth). Below that the job is refused before it writes a byte.
/// </summary>
public static class DiskCheck
{
    public const string Version = "disk-check-v1";

    /// <summary>The factor as a fraction (5 / 2), so the arithmetic stays in whole bytes.</summary>
    public const int FactorNumerator = 5;

    public const int FactorDenominator = 2;

    public static DiskDecision Decide(long estimateBytes, long freeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(estimateBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(freeBytes);
        // An estimate this large cannot be met by any disk; refuse rather than overflow.
        if (estimateBytes > long.MaxValue / FactorNumerator) return new DiskDecision(false, long.MaxValue, freeBytes);
        var required = ((estimateBytes * FactorNumerator) + FactorDenominator - 1) / FactorDenominator;
        return new DiskDecision(freeBytes >= required, required, freeBytes);
    }
}
