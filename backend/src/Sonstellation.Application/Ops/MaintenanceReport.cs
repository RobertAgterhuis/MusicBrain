using System.Text.Json;

namespace Sonstellation.Application.Ops;

/// <summary>An index rebuilt by maintenance: its size before and after, and the estimated bloat that triggered it.</summary>
public sealed record RebuiltIndex(string Index, long BytesBefore, long BytesAfter, long EstimatedBloatBytes);

/// <summary>An index that reached the threshold but was not rebuilt, and why (e.g. <c>disk_space</c>).</summary>
public sealed record SkippedIndex(string Index, long Bytes, long EstimatedBloatBytes, string Reason);

/// <summary>Something an administrator should look at; <see cref="Subject"/> is an index name, or null when the warning is about the whole run.</summary>
public sealed record MaintenanceWarning(string Code, string? Subject);

public static class MaintenanceWarningCodes
{
    /// <summary>A valid index named like a rebuild copy (<c>…_ccnew</c>): left alone, never rebuilt.</summary>
    public const string SuspectIndexName = "suspect_index_name";

    /// <summary><c>Worker__DatabaseDiskPath</c> is not set: no index was rebuilt, because the database disk's free space is not known.</summary>
    public const string DatabaseDiskUnknown = "database_disk_unknown";

    /// <summary>A rebuild failed; its half-built copy was dropped and the old index is still in use.</summary>
    public const string RebuildFailed = "rebuild_failed";
}

/// <summary>
/// What a maintenance job did (slice 4.4, rule maintenance-v2), stored as the job's result and shown on the admin screen's Database card:
/// leftovers of failed rebuilds dropped, tables vacuumed and analysed, indexes estimated, rebuilt or skipped, and how long it took.
/// </summary>
public sealed record MaintenanceReport(
    string Rule,
    int ThresholdPercent,
    long ThresholdBytes,
    IReadOnlyList<string> DroppedLeftovers,
    int TablesVacuumed,
    int IndexesEstimated,
    IReadOnlyList<RebuiltIndex> Rebuilt,
    IReadOnlyList<SkippedIndex> Skipped,
    long DurationMilliseconds,
    long? DatabaseBytesBefore,
    long? DatabaseBytesAfter)
{
    private readonly IReadOnlyList<MaintenanceWarning>? _warnings;

    /// <summary>Warnings for the administrator (rule maintenance-v2); empty in a report stored before they existed.</summary>
    public IReadOnlyList<MaintenanceWarning> Warnings
    {
        get => _warnings ?? [];
        init => _warnings = value;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The report of a job's stored result; null when there is none or it is not a report (an older job).</summary>
    public static MaintenanceReport? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var report = JsonSerializer.Deserialize<MaintenanceReport>(json, Json);
            return report?.Rule is null ? null : report;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
