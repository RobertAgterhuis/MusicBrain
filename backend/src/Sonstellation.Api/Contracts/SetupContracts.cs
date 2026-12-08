namespace Sonstellation.Api.Contracts;

/// <summary>D-49: the installation's phase (rule installation-v2): not_started | in_progress | completed. Answered to anyone, also after setup completed.</summary>
public sealed record SetupStatusDto(string Phase);

/// <summary>One source as the probe found it: the newest release and its exact compressed size in bytes, or a stable errorCode (source_unavailable, host_not_allowed, …). Wikimedia has no file: its size is the fixed estimate.</summary>
public sealed record SetupProbeSourceDto(string Source, string? Version, long? Bytes, string? ErrorCode);

/// <summary>The worker's measurement for the disk check: sources, free bytes on the data disk and (when known) the database disk, whether both are one disk, when it was measured.</summary>
public sealed record SetupProbeDto(IReadOnlyList<SetupProbeSourceDto> Sources, long DataFreeBytes, long? DatabaseFreeBytes, bool SharedDisk, DateTimeOffset CheckedAt);

/// <summary>Rule setup-disk-estimate-v1 for one selection of sources: bytes written to the data disk and the database's growth; allowed when the free space holds it (rule disk-check-v2), with the bytes required and free on the deciding disk (data | database | shared).</summary>
public sealed record SetupEstimateDto(IReadOnlyList<string> Sources, long DataBytes, long DatabaseBytes, bool Allowed, long RequiredBytes, long FreeBytes, string Disk);

/// <summary>Everything the setup screen shows: phase, the latest probe job and its result, estimates per selection, the data chain with the current job's last log lines, the latest first-admin job (never its e-mail address) and whether the administrator's account is on record (adminCreated decides, not the job's state), what is set, and what still keeps setup from finishing (catalogue | admin; rule setup-finish-v2: the jobs of Wikimedia, Discogs and maintenance do not).</summary>
public sealed record SetupProgressDto(
    string Phase,
    JobDto? ProbeJob,
    SetupProbeDto? Probe,
    IReadOnlyList<SetupEstimateDto> Estimates,
    IReadOnlyList<JobDto> Chain,
    IReadOnlyList<JobLogLineDto> Log,
    JobDto? AdminJob,
    bool AdminCreated,
    bool WikimediaContactSet,
    bool AnthropicKeySet,
    IReadOnlyList<string> Missing);

/// <summary>A job setup queued.</summary>
public sealed record SetupJobAcceptedDto(Guid JobId);

/// <summary>The data chain setup queued (rule job-chain-v1).</summary>
public sealed record SetupChainAcceptedDto(Guid ChainId);

/// <summary>Sources to download and import: musicbrainz (required), wikimedia and discogs (optional).</summary>
public sealed record SetupStartRequest(IReadOnlyList<string>? Sources);

/// <summary>Wikimedia's contact for the User-Agent (rule wikimedia-contact-v1): an e-mail address or an https URL.</summary>
public sealed record SetupWikimediaContactRequest(string? Contact);

/// <summary>A key, write-only: stored encrypted, never returned.</summary>
public sealed record SetupKeyRequest(string? Value);

/// <summary>The first administrator (rule first-admin-v1): e-mail address (the sign-in name), password and its confirmation. Never stored in the clear and never returned.</summary>
public sealed record SetupAdminAccountRequest(string? Email, string? Password, string? PasswordConfirmation);

/// <summary>What still keeps setup from finishing (rule setup-finish-v2): catalogue | admin.</summary>
public sealed record SetupMissingDto(IReadOnlyList<string> Missing);
