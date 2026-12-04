using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Catalog;

public enum ReleaseKind { Album, SingleRelease, Ep, Broadcast, Other }

/// <summary>The discography unit of the side panel (FR-040).</summary>
public sealed record ReleaseGroup(Mbid Id, string Title, ReleaseKind Kind, PartialDate? FirstReleased, string ArtistCredit);

/// <summary>Cover Art Archive image and whether display is permitted (§4: per-image rights; ADR 0008).</summary>
public sealed record CoverArt(Guid ImageId, bool DisplayPermitted);

public sealed record Release(Mbid Id, Mbid ReleaseGroup, string Title, PartialDate? Date, string? CountryCode, CoverArt? Cover);

public sealed record Recording(Mbid Id, string Title, TimeSpan? Length, string ArtistCredit);

public sealed record Label(Mbid Id, string Name, string? CountryCode, Period LifeSpan);

public enum LinkKind { Spotify, YouTube, Deezer, AppleMusic, Official, Wikipedia, Wikidata, Discogs, Other }

/// <summary>Embeds (FR-041, D-05) come from these MusicBrainz URL relations.</summary>
public sealed record ExternalLink(EntityRef Subject, LinkKind Kind, Uri Url, SourceId Source);

/// <summary>Sourced text (Wikipedia, CC BY-SA): bio and AI grounding material, always shown with attribution and revision.</summary>
public sealed record TextSnippet(EntityRef Subject, SourceId Source, string Language, string Title, string RevisionId, string Text, Uri Url, DateTimeOffset RetrievedAt)
{
    /// <summary>ADR 0008: the attribution links the exact revision the text was taken from.</summary>
    public Uri RevisionUrl => new($"https://{Language}.wikipedia.org/w/index.php?title={Uri.EscapeDataString(Title.Replace(' ', '_'))}&oldid={Uri.EscapeDataString(RevisionId)}");
}
