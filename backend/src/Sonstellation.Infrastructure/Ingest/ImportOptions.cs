using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest;

/// <summary>
/// How one import run may change the catalogue. <see cref="AllowLargeDelete"/> lifts rule delete-guard-v1 for that run only: set by an
/// administrator who knows the source really shrank (worker payload <c>allowLargeDelete</c>, CLI <c>--allow-large-delete</c>).
/// <see cref="Meter"/> is where the run says how far it is in the files it reads; it changes nothing about the import.
/// </summary>
public sealed record ImportOptions(bool AllowLargeDelete = false)
{
    public static ImportOptions Default { get; } = new();

    /// <summary>Counts the bytes read from the source files, for whoever shows progress; null when nobody watches (CLI, tests).</summary>
    public ImportMeter? Meter { get; init; }
}

/// <summary>Rule delete-guard-v1 refused an apply: it was rolled back, nothing changed. The message names the table and the counts, never a path.</summary>
public sealed class LargeDeleteRefusedException(string table, long rowsBefore, long deleted)
    : Exception($"The import would delete {deleted} of {rowsBefore} rows of {table} (more than {DeleteGuard.MaxPercent} %, {DeleteGuard.Version}); "
        + "it was rolled back. If the source really shrank, run it again with a large delete allowed.")
{
    public string Table { get; } = table;

    public long RowsBefore { get; } = rowsBefore;

    public long Deleted { get; } = deleted;
}
