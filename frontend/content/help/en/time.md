---
title: Time and line-up
summary: Scrub through the years and see the sky as it was, play a band's history, and read its line-up through the years.
---

## The time panel {#time-panel}

The time panel sits at the bottom of the sky on an artist page.

- **Year**: drag the slider (or use the arrow keys on it) to see the sky in that year. The year is part of the page address.
- **All years** shows every connection, whatever its dates.
- Under the year, a caption names who **joins** and who **leaves** that year. In the sky, those members are ringed and labelled.
- Dots along the slider mark the years with a line-up change: green when someone joins, rose when someone leaves, gold when both.
- With a year chosen, the line-up of that year is shown as a strip under the panel.

### The time rule {#time-rule}

Which connections stay in a year follows rule `time-filter-v1`:

| A connection's dates | In the chosen year |
|---|---|
| The period includes the year | Shown. |
| The period is known and does not include the year | Hidden. |
| No provable date | Kept, dimmed and marked **date unknown**. |

The caption says how many connections without a provable date are kept. Many memberships in MusicBrainz have no dates yet, so *date unknown*
is common; it never means the connection is wrong.

## Play through time {#play}

**Play through time** moves the year forward one step about every second (1.2 s after the sky has caught up), and stops at the last year.
**Pause** stops it where it is. With reduced motion, each year simply replaces the previous one.

## Line-up {#lineup}

Groups have a **Line-up** tab: **Line-up through the years**, one lane per member from their first to their last year, in a fixed order
(`lineup-order-v1`: by earliest known start, then by name; members without a known start last).

- **Show as a table** gives the same as a table with member, role and period — also the memberships without a known start year, which the
  chart cannot place.
- The source is MusicBrainz (CC0).

## Dated side projects {#side-project-dates}

A [derived side project](/help/lenses#derived) appears in the time panel from the first year a shared member had been in both groups.
Before that year it is hidden; when that start is unknown it is marked *date unknown*.

## Troubleshooting {#troubleshooting}

- **The slider has no dots**: no membership of this artist has a known start or end year.
- **A member is missing from the chart**: their membership has no known start year; see the table.
- **Play stops early**: it stops at the last year with data, or when you change the year by hand.
