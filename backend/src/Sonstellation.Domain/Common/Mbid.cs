namespace Sonstellation.Domain.Common;

/// <summary>MusicBrainz identifier; the public key of artists, releases, recordings and labels (kit rule 02: GUID keys outward).</summary>
public readonly record struct Mbid(Guid Value)
{
    public static Mbid Parse(string text) => new(Guid.Parse(text));

    public static bool TryParse(string? text, out Mbid mbid)
    {
        var ok = Guid.TryParse(text, out var g) && g != Guid.Empty;
        mbid = ok ? new Mbid(g) : default;
        return ok;
    }

    /// <summary>First 8 hex characters, used in deterministic export file names (FR-096: {slug}--{short-mbid}.md).</summary>
    public string ShortId => Value.ToString("N")[..8];

    public override string ToString() => Value.ToString("D");
}
