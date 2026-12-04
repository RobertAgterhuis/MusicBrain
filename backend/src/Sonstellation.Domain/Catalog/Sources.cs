namespace Sonstellation.Domain.Catalog;

public enum SourceId
{
    MusicBrainz,
    Wikidata,
    Wikipedia,
    ListenBrainz,
    Discogs,
    CoverArtArchive,
    LastFm,
    Derived,
}

public enum LicenseId
{
    Cc0,
    CcBySa40,
    CcByNcSa30,
    ProprietaryTerms,
}

/// <summary>A licence and the obligations deterministic licence enforcement checks (R-05, ADR 0008).</summary>
public sealed record License(LicenseId Id, bool RequiresAttribution, bool ShareAlike, bool NonCommercialOnly);

/// <summary>Where a fact comes from, with the attribution to render (FR-042, NFR-07).</summary>
public sealed record Source(SourceId Id, string Name, LicenseId License, string AttributionText, Uri Homepage, Uri? TermsUrl);

/// <summary>R-02: 0–1, by documented rules per source (ADR 0008).</summary>
public readonly record struct Confidence
{
    public Confidence(double value)
    {
        if (double.IsNaN(value) || value is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(value));
        Value = value;
    }

    public double Value { get; }

    /// <summary>A derived relation is as strong as its weakest evidence.</summary>
    public static Confidence MinOf(IEnumerable<Confidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var list = evidence.ToList();
        if (list.Count == 0) throw new ArgumentException("Derived relations need evidence.", nameof(evidence));
        return new Confidence(list.Min(c => c.Value));
    }
}
