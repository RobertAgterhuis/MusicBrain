namespace Sonstellation.Api.Contracts;

/// <summary>Slice 4.3: one source on the admin screen; advice not_installed | up_to_date | update_available | unknown (rule source-release-v1); versions as the source names them; checkError and lastImportError are stable codes.</summary>
public sealed record SourceStatusDto(
    string Source,
    string? InstalledVersion,
    DateTimeOffset? InstalledReleasedAt,
    DateTimeOffset? ImportedAt,
    string? AvailableVersion,
    DateTimeOffset? AvailableReleasedAt,
    long? AvailableBytes,
    DateTimeOffset? CheckedAt,
    string? CheckError,
    string Advice,
    string? LastImportError);

/// <summary>The worker's last look at its disks (rule disk-check-v2): fresh when measured in the last 5 minutes; shared when data and database are one file system; virtualDisk under Docker Desktop or WSL 2, whose disk image hides the host drive's free space (ADR 0018, review 4.1 M3).</summary>
public sealed record DiskProbeDto(
    DateTimeOffset ProbedAt,
    bool Fresh,
    long DataFreeBytes,
    long? DataTotalBytes,
    long? DatabaseFreeBytes,
    long? DatabaseTotalBytes,
    bool Shared,
    bool VirtualDisk);

/// <summary>What updating the named sources needs (rule disk-check-v2 summed over the sources): the download, the files on the data disk, the database's growth, whether it fits the worker's last fresh probe (null when unknown), and how long the same update took last time.</summary>
public sealed record UpdateEstimateDto(
    IReadOnlyList<string> Sources,
    long? DownloadBytes,
    long? FilesBytes,
    long? DatabaseGrowthBytes,
    bool? Fits,
    long? RequiredBytes,
    long? FreeBytes,
    string? Disk,
    long? LastDurationSeconds);

/// <summary>Slice 4.3 "Source data" card: the sources, the worker's disks, the estimate for the chosen sources, the daily check (next and last), the newest chain and whether it is unfinished, and the sources whose last import rule delete-guard-v1 refused.</summary>
public sealed record DataStatusResponse(
    IReadOnlyList<SourceStatusDto> Sources,
    DiskProbeDto? Disk,
    UpdateEstimateDto Estimate,
    DateTimeOffset? NextCheckAt,
    DateTimeOffset? LastCheckAt,
    JobChainDto? Chain,
    bool ChainRunning,
    IReadOnlyList<string> GuardFailures);

/// <summary>Start a data update of these sources (musicbrainz | wikimedia | discogs); allowLargeDelete lifts rule delete-guard-v1, and only for a chosen source whose last import it refused (rule large-delete-override-v1).</summary>
public sealed record DataUpdateRequest(IReadOnlyList<string> Sources, bool AllowLargeDelete);

/// <summary>The chain a request enqueued (follow it in the job list).</summary>
public sealed record EnqueuedChainResponse(Guid ChainId);

/// <summary>An index maintenance rebuilt: size before and after and the estimated bloat that triggered it.</summary>
public sealed record RebuiltIndexDto(string Index, long BytesBefore, long BytesAfter, long EstimatedBloatBytes);

/// <summary>An index at the threshold that was not rebuilt, and why (disk_space).</summary>
public sealed record SkippedIndexDto(string Index, long Bytes, long EstimatedBloatBytes, string Reason);

/// <summary>A maintenance run (rule maintenance-v1): state, error code, times, and what it did; the report fields are null for a run that stored none.</summary>
public sealed record MaintenanceRunDto(
    Guid JobId,
    string State,
    string? ErrorCode,
    string RequestedBy,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    long? DurationMilliseconds,
    int? TablesVacuumed,
    int? IndexesEstimated,
    IReadOnlyList<RebuiltIndexDto> Rebuilt,
    IReadOnlyList<SkippedIndexDto> Skipped,
    IReadOnlyList<string> DroppedLeftovers,
    int? ThresholdPercent,
    long? ThresholdBytes);

/// <summary>Slice 4.4 "Database" card: the database's size, the worker's disks, the last maintenance run, and whether a chain is unfinished.</summary>
public sealed record DatabaseStatusResponse(long DatabaseBytes, DiskProbeDto? Disk, MaintenanceRunDto? LastMaintenance, bool ChainRunning);
