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

/// <summary>FR-002 / FR-010 / FR-013 / FR-030: the neighbourhood of a centre artist, deterministically ordered; with a year, only relations that time-filter-v1 does not exclude, the undated ones listed in dateUnknownEdges.</summary>
public sealed record NeighborhoodResponse(
    Guid Center,
    IReadOnlyList<ArtistSummaryDto> Nodes,
    IReadOnlyList<RelationDto> Edges,
    IReadOnlyList<ClusterDto> Clusters,
    int? At,
    string DataVersion,
    YearRangeDto? Years,
    string TimeRule,
    IReadOnlyList<Guid> DateUnknownEdges,
    string FilterRule,
    IReadOnlyList<FacetDto> Facets,
    IReadOnlyList<string> Types);

/// <summary>FR-021: direct neighbours per genre family or country before the neighbour filters; dimension is genre or country, code the filter value.</summary>
public sealed record FacetDto(string Dimension, string Code, int Count);

/// <summary>FR-030: the years the centre's dated relations span; <c>StillGoing</c> when one of them has not ended.</summary>
public sealed record YearRangeDto(int First, int Last, bool StillGoing);

public sealed record LineupMemberDto(ArtistSummaryDto Member, IReadOnlyList<RelationDto> Memberships);

/// <summary>Landing footer (design 01): exact counts of the catalogue in a data version; connections are every relation the sky can show.</summary>
public sealed record CatalogStatsResponse(long Artists, long Connections, string DataVersion);

/// <summary>D-56 (rule data-additions-v1): the sources still being added after setup was finished, in chain order: musicbrainz | wikimedia | discogs. Names only; empty when nothing is being added, before setup completed, and while an installed source is only updated.</summary>
public sealed record CatalogAdditionsResponse(IReadOnlyList<string> Sources);

/// <summary>FR-031: members of a group over the years, in order <c>OrderRule</c> (earliest known start first, then name, then id).</summary>
public sealed record LineupResponse(Guid Group, IReadOnlyList<LineupMemberDto> Members, string DataVersion, string OrderRule);

public sealed record PathHopDto(int Index, RelationDto Relation);

// Single-line summary on purpose: a multi-line XML summary is emitted with the OS line ending, so the generated contract would differ
// between Windows and Linux (CI drift check, ADR 0010).
/// <summary>FR-050: shortest path, deterministic tie-break (ruleVersion). outcome: found, no_path (exhaustive within the hop limit) or budget_exceeded (a path may exist). nodes: walking order, one more than hops. alternativeCount: other paths of the same length (2147483647 = at least). alternatives: up to 3 of them after the chosen one, in order alternativesRule; fewer when the selection ran out of budget.</summary>
public sealed record PathResponse(
    string PathId,
    string Outcome,
    Guid From,
    Guid To,
    IReadOnlyList<ArtistSummaryDto> Nodes,
    IReadOnlyList<PathHopDto> Hops,
    int AlternativeCount,
    string RuleVersion,
    string DataVersion,
    IReadOnlyList<PathRouteDto> Alternatives,
    string AlternativesRule);

/// <summary>FR-050: one further shortest route, in the shape of the chosen one (nodes in walking order, one more than hops).</summary>
public sealed record PathRouteDto(IReadOnlyList<ArtistSummaryDto> Nodes, IReadOnlyList<PathHopDto> Hops);

// Outcome: found (target and distance set), isolated (nothing at distance 2–4 over the relation types) or budget_exceeded (out of time; try
// again). Candidates: how many artists the seed chose among, before the less-explored half was taken. One-line summary: a multi-line one
// carries the platform's line endings into contracts/openapi.json (CI drift).
/// <summary>FR-060: seeded jump; the seed is echoed so the URL reproduces it. Outcome found, isolated or budget_exceeded.</summary>
public sealed record SurpriseResponse(
    Guid From,
    long Seed,
    string Outcome,
    ArtistSummaryDto? Target,
    int? Distance,
    int Candidates,
    string RuleVersion,
    string DataVersion);
