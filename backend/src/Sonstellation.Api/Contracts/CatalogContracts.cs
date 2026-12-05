namespace Sonstellation.Api.Contracts;

// Public response shapes of /api/v1 (D-16 code-first: these records ARE the contract; contracts/openapi.json is generated from them).
// JSON names are camelCase, values American English (D-14).

/// <summary>A partial date as text: "1979", "1979-06" or "1979-06-21".</summary>
public sealed record PeriodDto(string? Begin, string? End, bool Ended);

/// <summary>Attribution for one fact category (FR-042, NFR-07).</summary>
public sealed record AttributionDto(string Source, string License, string Text, Uri? Url);

/// <summary>One typeahead hit with disambiguation (FR-001).</summary>
public sealed record SearchHitDto(Guid Mbid, string Name, string Kind, string? Disambiguation, string? Country, PeriodDto LifeSpan, string? GenreFamily, double Score);

public sealed record SearchResponse(string Query, IReadOnlyList<SearchHitDto> Hits, string DataVersion);

public sealed record ArtistSummaryDto(Guid Mbid, string Name, string Kind, string? Disambiguation, string? Country, PeriodDto LifeSpan, string? GenreFamily, double Prominence);

public sealed record ExternalLinkDto(string Kind, Uri Url);

public sealed record TextDto(string Text, string Language, string RevisionId, AttributionDto Attribution);

/// <summary>FR-003 / FR-040: everything the artist page and the side panel need.</summary>
public sealed record ArtistDetailDto(
    ArtistSummaryDto Artist,
    IReadOnlyList<string> Genres,
    string? Origin,
    TextDto? Bio,
    IReadOnlyList<ExternalLinkDto> Links,
    IReadOnlyList<AttributionDto> Attributions,
    string DataVersion,
    DiscographyDto Discography);

/// <summary>FR-040: release groups (MusicBrainz, CC0) in discography order: albums, EPs, singles, broadcasts, other; each by first release date.</summary>
public sealed record DiscographyDto(IReadOnlyList<ReleaseGroupDto> Items, int Total);

/// <summary>One release group. <c>Kind</c>: album, ep, single, broadcast or other. <c>FirstReleased</c>: YYYY, YYYY-MM or YYYY-MM-DD.</summary>
public sealed record ReleaseGroupDto(Guid Mbid, string Title, string Kind, string? FirstReleased, string ArtistCredit);

/// <summary>FR-011 / FR-014 / R-02: a typed, sourced, dated relation.</summary>
public sealed record RelationDto(
    Guid Id,
    string Type,
    string? Role,
    Guid From,
    Guid To,
    PeriodDto Period,
    string Source,
    string License,
    double Confidence,
    bool Derived,
    IReadOnlyList<Guid> EvidenceRelationIds);

public sealed record ClusterDto(string RelationType, int HiddenCount);

/// <summary>FR-002 / FR-010 / FR-013: the neighbourhood of a centre artist, deterministically ordered.</summary>
public sealed record NeighborhoodResponse(
    Guid Center,
    IReadOnlyList<ArtistSummaryDto> Nodes,
    IReadOnlyList<RelationDto> Edges,
    IReadOnlyList<ClusterDto> Clusters,
    int? At,
    string DataVersion);

public sealed record LineupMemberDto(ArtistSummaryDto Member, IReadOnlyList<RelationDto> Memberships);

/// <summary>FR-031: members of a group over the years.</summary>
public sealed record LineupResponse(Guid Group, IReadOnlyList<LineupMemberDto> Members, string DataVersion);

public sealed record PathHopDto(int Index, RelationDto Relation);

/// <summary>
/// FR-050: the shortest path with deterministic tie-breaking (<c>RuleVersion</c>). <c>Outcome</c>: found, no_path (exhaustive within the hop
/// limit) or budget_exceeded (the search gave up: a path may exist). <c>Nodes</c> run from <c>From</c> to <c>To</c> in walking order, one more
/// than <c>Hops</c>; each hop's relation keeps its stored direction. <c>AlternativeCount</c>: other paths with the same number of hops
/// (2147483647 means at least that many).
/// </summary>
public sealed record PathResponse(
    string PathId,
    string Outcome,
    Guid From,
    Guid To,
    IReadOnlyList<ArtistSummaryDto> Nodes,
    IReadOnlyList<PathHopDto> Hops,
    int AlternativeCount,
    string RuleVersion,
    string DataVersion);

/// <summary>FR-060: seeded jump; the seed is echoed so the URL reproduces it.</summary>
public sealed record SurpriseResponse(Guid From, long Seed, Guid Target, int Distance, string DataVersion);
