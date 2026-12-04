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

    Task<IReadOnlyList<Relation>> GetLineupAsync(Mbid group, CancellationToken cancellationToken);
}

public sealed record NeighborhoodResult(
    Artist Center,
    IReadOnlyList<Artist> Nodes,
    IReadOnlyList<Relation> Edges,
    IReadOnlyList<NeighborhoodCluster> Clusters,
    DataVersion DataVersion);

/// <summary>FR-013: neighbours above the cap, folded per relation type ("+23 more collaborators").</summary>
public sealed record NeighborhoodCluster(RelationType Type, int HiddenCount);

/// <summary>Artist search (ADR 0003): PostgreSQL trigram + full text behind this port.</summary>
public interface IArtistSearch
{
    Task<IReadOnlyList<ArtistSearchHit>> SearchAsync(string query, int limit, CancellationToken cancellationToken);
}

public sealed record ArtistSearchHit(Mbid Id, string Name, ArtistKind Kind, string? Disambiguation, string? CountryCode, Period LifeSpan, GenreFamily? GenreFamily, double Score);

/// <summary>FR-003 / FR-040: the extra facts of the artist page and side panel. Bio text arrives with the Wikipedia source (slice 1.3).</summary>
public interface IArtistDetails
{
    Task<ArtistDetail?> GetAsync(Mbid id, CancellationToken cancellationToken);
}

public sealed record ArtistDetail(Artist Artist, IReadOnlyList<GenreVote> Genres, IReadOnlyList<ExternalLink> Links, DataVersion DataVersion);

public sealed record GenreVote(string Name, GenreFamily Family, int Votes, LicenseId License);
