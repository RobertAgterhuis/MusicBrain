using System.Text.Json;

namespace Sonstellation.Application.Ops;

/// <summary>An index rebuilt by maintenance: its size before and after, and the estimated bloat that triggered it.</summary>
public sealed record RebuiltIndex(string Index, long BytesBefore, long BytesAfter, long EstimatedBloatBytes);

/// <summary>An index that reached the threshold but was not rebuilt, and why (e.g. <c>disk_space</c>).</summary>
public sealed record SkippedIndex(string Index, long Bytes, long EstimatedBloatBytes, string Reason);

/// <summary>
/// What a maintenance job did (slice 4.4, rule maintenance-v1), stored as the job's result and shown on the admin screen's Database card:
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
