namespace Sonstellation.Domain.Common;

/// <summary>
/// When a relation (or an artist's life span) holds. <see cref="Ended"/> without <see cref="End"/> means "ended at an unknown date",
/// as MusicBrainz records it.
/// </summary>
public sealed record Period(PartialDate? Begin, PartialDate? End, bool Ended)
{
    public static Period Unknown { get; } = new(null, null, false);

    /// <summary>
    /// FR-030: is this period active in the given year? Named predicate (brief §7: decisions with more than three conditions become named
    /// predicates); each part is tested on its own (MC/DC style) in <c>PeriodTests</c>.
    /// </summary>
    public bool IsActiveIn(int year) => BeganBy(year) && NotEndedBefore(year);

    private bool BeganBy(int year) => Begin is null || Begin.Year <= year;

    // An ended period without an end date is treated as not active: we cannot show it in any specific year without inventing a date.
    private bool NotEndedBefore(int year) => End is not null ? End.Year >= year : !Ended;
}
