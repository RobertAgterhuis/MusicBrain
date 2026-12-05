namespace Sonstellation.Infrastructure.Persistence;

// Persistence rows of the `catalog` read model (ADR 0002). Written only by Ingest; mapped to domain records by the read adapters.
// Partial dates are three nullable columns, as in MusicBrainz, so no precision is invented.

public sealed class ArtistRow
{
    public Guid Mbid { get; set; }
    public required string Kind { get; set; }
    public required string Name { get; set; }
    public required string SortName { get; set; }
    public string? Disambiguation { get; set; }
    public string? CountryCode { get; set; }
    public short? BeginYear { get; set; }
    public short? BeginMonth { get; set; }
    public short? BeginDay { get; set; }
    public short? EndYear { get; set; }
    public short? EndMonth { get; set; }
    public short? EndDay { get; set; }
    public bool Ended { get; set; }
    public string? PrimaryGenreFamily { get; set; }
    public double Prominence { get; set; }
    public required string ProminenceVersion { get; set; }
    public string? WikidataQid { get; set; }
    public Guid ImportRunId { get; set; }
}

public sealed class ArtistGenreRow
{
    public Guid ArtistMbid { get; set; }
    public required string Genre { get; set; }
    public required string Family { get; set; }
    public int Votes { get; set; }
    public required string License { get; set; }
}

public sealed class RelationRow
{
    public Guid Id { get; set; }
    public required string Type { get; set; }
    public string? Role { get; set; }
    public required string FromKind { get; set; }
    public Guid FromId { get; set; }
    public required string ToKind { get; set; }
    public Guid ToId { get; set; }
    public short? BeginYear { get; set; }
    public short? BeginMonth { get; set; }
    public short? BeginDay { get; set; }
    public short? EndYear { get; set; }
    public short? EndMonth { get; set; }
    public short? EndDay { get; set; }
    public bool Ended { get; set; }
    public required string Source { get; set; }
    public required string SourceRecordId { get; set; }
    public required string License { get; set; }
    public double Confidence { get; set; }
    public Guid ImportRunId { get; set; }
    public string? EvidenceRuleId { get; set; }
    public string? EvidenceRuleVersion { get; set; }
    public Guid[]? EvidenceRelationIds { get; set; }
}

public sealed class ReleaseGroupRow
{
    public Guid Mbid { get; set; }
    public required string Title { get; set; }
    public required string Kind { get; set; }
    public short? FirstYear { get; set; }
    public short? FirstMonth { get; set; }
    public short? FirstDay { get; set; }
    public required string ArtistCredit { get; set; }
}

public sealed class ArtistReleaseGroupRow
{
    public Guid ArtistMbid { get; set; }
    public Guid ReleaseGroupMbid { get; set; }

    /// <summary>FR-040: 1-based rank in this artist's discography order (discography-order-v1, computed at ingest; NFR-02).</summary>
    public int Position { get; set; }
}

public sealed class ExternalLinkRow
{
    public Guid SubjectId { get; set; }
    public required string Kind { get; set; }
    public required string Url { get; set; }
    public required string Source { get; set; }
}

public sealed class DataVersionRow
{
    public int Id { get; set; }
    public required string Value { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ImportRunRow
{
    public Guid Id { get; set; }
    public required string Source { get; set; }
    public required string SourceVersion { get; set; }
    public required string PipelineVersion { get; set; }
    public required string State { get; set; }
    public string? Stage { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Counts { get; set; }
    public string? Error { get; set; }
}

public sealed class ImportRunTransitionRow
{
    public long Id { get; set; }
    public Guid ImportRunId { get; set; }
    public DateTimeOffset At { get; set; }
    public required string FromState { get; set; }
    public required string ToState { get; set; }
    public required string Actor { get; set; }
    public string? Stage { get; set; }
    public string? Detail { get; set; }
}

/// <summary>FR-001: one searchable name of an artist (its name, sort name or an alias), normalised at ingest (lower + unaccent).</summary>
public sealed class ArtistSearchTermRow
{
    public Guid ArtistMbid { get; set; }
    public required string Term { get; set; }
    public required string Normalised { get; set; }
    public required string Origin { get; set; }

    /// <summary>Artist in the top 5 % by prominence (search-ranking-v2).</summary>
    public bool Notable { get; set; }
}

/// <summary>
/// NFR-02: the version of each source currently applied (e.g. MusicBrainz "mb-…", Wikimedia "wm-…"). The catalog's data version is the
/// sources' versions joined in source order, so it changes when any source changes and is identical for identical inputs.
/// </summary>
public sealed class SourceVersionRow
{
    public required string Source { get; set; }
    public required string Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Sourced text about an artist (FR-040 bio, AI-02 grounding). Wikipedia: CC BY-SA 4.0, always with revision and URL (ADR 0008).</summary>
public sealed class ArtistTextRow
{
    public Guid ArtistMbid { get; set; }
    public required string Language { get; set; }
    public required string Source { get; set; }
    public required string Title { get; set; }
    public required string RevisionId { get; set; }
    public required string Text { get; set; }
    public required string Url { get; set; }
    public DateTimeOffset RetrievedAt { get; set; }
    public required string License { get; set; }
    public Guid ImportRunId { get; set; }
}
