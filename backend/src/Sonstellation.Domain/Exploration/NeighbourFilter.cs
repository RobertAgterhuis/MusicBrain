using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Exploration;

/// <summary>FR-021: an inclusive year range for the era filter, e.g. 1960–1979.</summary>
public sealed record Era
{
    public Era(int from, int to)
    {
        if (from is < 1000 or > 2100) throw new ArgumentOutOfRangeException(nameof(from));
        if (to is < 1000 or > 2100) throw new ArgumentOutOfRangeException(nameof(to));
        if (to < from) throw new ArgumentException("The era ends before it starts.", nameof(to));
        (From, To) = (from, to);
    }

    public int From { get; }
    public int To { get; }
}

/// <summary>
/// FR-021: filters on the neighbours of the centre (never on the centre itself), rule <see cref="RuleVersion"/>. Empty sets mean "no filter".
/// Genre and country keep only neighbours with one of the chosen values (an unknown value does not match). The era keeps a neighbour unless
/// a known date of its life span lies outside the era — the same "only a known date excludes" stance as <c>time-filter-v1</c>. Relation
/// types are not here: they are the query's type set (lens default or chosen).
/// </summary>
public sealed record NeighbourFilter
{
    public const string RuleVersion = "neighbour-filter-v1";
    public const int MaxCountries = 10;

    public static NeighbourFilter None { get; } = new(new HashSet<GenreFamily>(), new HashSet<string>(StringComparer.Ordinal), null);

    public NeighbourFilter(IReadOnlySet<GenreFamily> genreFamilies, IReadOnlySet<string> countries, Era? era)
    {
        ArgumentNullException.ThrowIfNull(genreFamilies);
        ArgumentNullException.ThrowIfNull(countries);
        if (countries.Count > MaxCountries) throw new ArgumentException($"At most {MaxCountries} countries.", nameof(countries));
        if (countries.Any(c => c.Length != 2 || !c.All(char.IsAsciiLetterUpper))) throw new ArgumentException("ISO 3166-1 alpha-2, upper case.", nameof(countries));
        (GenreFamilies, Countries, Era) = (genreFamilies, countries, era);
    }

    public IReadOnlySet<GenreFamily> GenreFamilies { get; }
    public IReadOnlySet<string> Countries { get; }
    public Era? Era { get; }

    public bool IsEmpty => GenreFamilies.Count == 0 && Countries.Count == 0 && Era is null;

    /// <summary>The named predicate (brief §7); its SQL twin is <c>PostgresGraphReadModel.KeepsNeighbour</c> (parity-tested).</summary>
    public bool Keeps(Artist neighbour)
    {
        ArgumentNullException.ThrowIfNull(neighbour);
        return MatchesGenre(neighbour) && MatchesCountry(neighbour) && LivedInEra(neighbour.LifeSpan);
    }

    private bool MatchesGenre(Artist a) => GenreFamilies.Count == 0 || (a.PrimaryGenreFamily is { } f && GenreFamilies.Contains(f));

    private bool MatchesCountry(Artist a) => Countries.Count == 0 || (a.CountryCode is { } c && Countries.Contains(c));

    private bool LivedInEra(Period life) =>
        Era is null || ((life.Begin is null || life.Begin.Year <= Era.To) && (life.End is null || life.End.Year >= Era.From));
}
