using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Application.Ports;

/// <summary>Read side of the source graph (ADR 0002). Implemented on PostgreSQL in Infrastructure; may move to a graph DB only via ADR.</summary>
public interface IGraphReadModel
{
    Task<DataVersion> GetDataVersionAsync(CancellationToken cancellationToken);

    Task<Artist?> FindArtistAsync(Mbid id, CancellationToken cancellationToken);

    /// <summary>Deterministic: same query + data version → same nodes, edges and order (NFR-02).</summary>
    Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken);

    /// <summary>FR-031: the members of a group with their membership periods, in <see cref="LineupOrder"/> (deterministic).</summary>
    Task<IReadOnlyList<LineupMember>> GetLineupAsync(Mbid group, CancellationToken cancellationToken);
}

public sealed record NeighborhoodResult(
    Artist Center,
    IReadOnlyList<Artist> Nodes,
    IReadOnlyList<Relation> Edges,
    IReadOnlyList<NeighborhoodCluster> Clusters,
    DataVersion DataVersion,
    YearRange? Years = null,
    IReadOnlyList<NeighborhoodFacet>? Facets = null);

/// <summary>
/// FR-021: how many direct neighbours (of the asked types, at the asked year, before the neighbour filters) have a genre family or country:
/// the filter panel offers only values that give a result. <see cref="Dimension"/> is "genre" or "country".
/// </summary>
public sealed record NeighborhoodFacet(string Dimension, string Value, int Count);

/// <summary>
/// FR-030: the years the centre's dated relations of the asked types span, independent of the selected year (the time slider's range).
/// <see cref="StillGoing"/>: at least one dated relation has not ended, so the range reaches the present.
/// </summary>
public sealed record YearRange(int First, int Last, bool StillGoing);

/// <summary>FR-013: neighbours above the cap, folded per relation type ("+23 more collaborators").</summary>
public sealed record NeighborhoodCluster(RelationType Type, int HiddenCount);

/// <summary>Artist search (ADR 0003): PostgreSQL trigram + full text behind this port.</summary>
public interface IArtistSearch
{
    Task<IReadOnlyList<ArtistSearchHit>> SearchAsync(string query, int limit, CancellationToken cancellationToken);
}

public sealed record ArtistSearchHit(Mbid Id, string Name, ArtistKind Kind, string? Disambiguation, string? CountryCode, Period LifeSpan, GenreFamily? GenreFamily, double Score);

/// <summary>FR-003 / FR-040: the extra facts of the artist page and side panel, with the Wikipedia bio (ADR 0008: CC BY-SA 4.0).</summary>
public interface IArtistDetails
{
    /// <summary>The artist with genres, links and the bio in <c>language</c> ("en" or "nl", D-06), falling back to English.</summary>
    Task<ArtistDetail?> GetAsync(Mbid id, string language, CancellationToken cancellationToken);
}

public sealed record ArtistDetail(Artist Artist, IReadOnlyList<GenreVote> Genres, IReadOnlyList<ExternalLink> Links, TextSnippet? Bio, DataVersion DataVersion)
{
    /// <summary>FR-040: the first release groups (at most a page) in discography order; <see cref="DiscographyTotal"/> counts all.</summary>
    public IReadOnlyList<ReleaseGroup> Discography { get; init; } = [];

    public int DiscographyTotal { get; init; }
}

public sealed record GenreVote(string Name, GenreFamily Family, int Votes, LicenseId License);

/// <summary>FR-095: the sourced streaming links (YouTube, Spotify, Deezer) of several artists in one read, each list ordered by kind then URL (ordinal).</summary>
public interface IArtistLinks
{
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ExternalLink>>> GetLinksAsync(IReadOnlyList<Guid> artists, CancellationToken cancellationToken);
}

/// <summary>FR-092: whether a catalogue entity exists (artist, release group or relation), so personal data only attaches to real targets.</summary>
public interface ICatalogLookup
{
    Task<bool> ExistsAsync(EntityRef entity, CancellationToken cancellationToken);
}

/// <summary>Landing footer (design 01, D-48): exact catalogue counts, read in one snapshot together with the data version they belong to.</summary>
public interface ICatalogStatistics
{
    /// <summary>Counts every row, so it costs a full scan: callers cache the answer per data version (<c>CatalogStatsReader</c>).</summary>
    Task<CatalogCounts> CountAsync(CancellationToken cancellationToken);
}

/// <summary><see cref="Connections"/>: every relation the sky can show (all rows of the relation table the neighbourhood reads).</summary>
public sealed record CatalogCounts(long Artists, long Connections, DataVersion DataVersion);

/// <summary>The catalogue's data version straight from the store; read through <c>CatalogDataVersion</c>, which keeps it a few seconds.</summary>
public interface IDataVersionSource
{
    Task<DataVersion> ReadDataVersionAsync(CancellationToken cancellationToken);
}
