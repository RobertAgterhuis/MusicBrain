using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Catalog;

public enum ArtistKind
{
    Person,
    Group,
    Orchestra,
    Choir,
    Character,
    Other,
}

public enum GenreFamily
{
    Rock, Metal, Punk, Pop, Electronic, HipHop, Jazz, Blues, SoulRnB, Folk, Country, Classical, Reggae, Latin, World, Other,
}

/// <summary>FR-012: node size. Deterministic, versioned metric (formula: Phase 1 ADR, open question OQ-02).</summary>
public sealed record Prominence(double Score, string MetricVersion)
{
    public double Score { get; } = Score is >= 0 and <= 1 ? Score : throw new ArgumentOutOfRangeException(nameof(Score));
}

public sealed record ExternalIdentifiers(string? WikidataQid, long? DiscogsId);

public sealed record GenreRef(string Name, GenreFamily Family);

/// <summary>An artist of the source graph. Written only by Ingest (AI-03); read through <c>IGraphReadModel</c>.</summary>
public sealed record Artist(
    Mbid Id,
    ArtistKind Kind,
    string Name,
    string SortName,
    string? Disambiguation,
    string? CountryCode,
    Period LifeSpan,
    IReadOnlyList<GenreRef> Genres,
    GenreFamily? PrimaryGenreFamily,
    Prominence Prominence,
    ExternalIdentifiers Identifiers)
{
    /// <summary>Orchestras and choirs behave like groups: they have members.</summary>
    public bool HasMembers => Kind is ArtistKind.Group or ArtistKind.Orchestra or ArtistKind.Choir;
}
