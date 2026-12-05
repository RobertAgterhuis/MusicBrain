namespace Sonstellation.Domain.Common;

/// <summary>FR-030: where a relation stands in a given year under rule <see cref="Period.TimeFilterRule"/>.</summary>
public enum TimeStatus
{
    /// <summary>Its known dates include the year.</summary>
    Active,

    /// <summary>No known date excludes the year, but the dates do not prove it either: kept and marked "date unknown" (RK-17).</summary>
    DateUnknown,

    /// <summary>A known date excludes the year: hidden under the time slider.</summary>
    Inactive,
}

/// <summary>
/// When a relation (or an artist's life span) holds. <see cref="Ended"/> without <see cref="End"/> means "ended at an unknown date",
/// as MusicBrainz records it.
/// </summary>
public sealed record Period(PartialDate? Begin, PartialDate? End, bool Ended)
{
    /// <summary>The version of <see cref="StatusIn"/>; shown with the time slider so a change of the rule is visible.</summary>
    public const string TimeFilterRule = "time-filter-v1";

    public static Period Unknown { get; } = new(null, null, false);

    /// <summary>
    /// FR-030, rule <c>time-filter-v1</c> (Phase 2 plan): only a known date can hide a relation. Inactive when it began after the year or
    /// ended before it; active when a known begin and a known end (or "still going", or the begin year itself) include the year; otherwise
    /// the date is unknown and the relation stays, marked — hiding undated relations would empty bands like King's X. Named predicate,
    /// each condition tested on its own (MC/DC) in <c>PeriodTests</c>; its SQL twin is <c>PostgresGraphReadModel.NotInactive</c>.
    /// </summary>
    public TimeStatus StatusIn(int year)
    {
        if (BeganAfter(year) || EndedBefore(year)) return TimeStatus.Inactive;
        return Begin is not null && (End is not null || !Ended || Begin.Year == year) ? TimeStatus.Active : TimeStatus.DateUnknown;
    }

    private bool BeganAfter(int year) => Begin is not null && Begin.Year > year;

    private bool EndedBefore(int year) => End is not null && End.Year < year;
}
