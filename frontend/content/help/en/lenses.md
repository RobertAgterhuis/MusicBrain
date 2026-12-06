---
title: Lenses and filters
summary: Look at an artist's neighbourhood through the People, Sound or Credits lens, and narrow the neighbours by relation type, genre, country and era.
---

## Lenses {#lenses}

A lens decides which kinds of connection the sky shows. Choose it in the header (on a phone: the lens button).

| Lens | Shows | Good for |
|---|---|---|
| **People** | Member of, side project, solo project, collaboration | Bands, their members and where those members went. |
| **Sound** | Sounds like, influenced by | Kindred music and influences (from Wikidata). |
| **Credits** | Credit, featured on, collaboration | Producers, engineers, session players and guests (Discogs and MusicBrainz). |

*Sounds like* is a similarity signal — an opinion, not a fact — so it is drawn as a soft ribbon of light, never as a hard line.

Switching lens keeps the year and the genre, country and era filters, but not the chosen relation types (each lens has its own). Travelling
to another artist starts with no filters.

## Relation types {#relation-types}

| Connection | Meaning |
|---|---|
| **Member of** | A person belongs or belonged to a group, with a period when known. |
| **Side project** | A group that a member of another group also plays in. |
| **Solo project** | A member's own work under their own name or an alias. |
| **Collaboration** | Artists who made work together without forming a group. |
| **Featured on** | An artist appears as a guest on another's work. |
| **Credit** | A producer, engineer, performer or writer credit on a release; from Discogs, added up per artist. |
| **Sounds like** | A similarity signal. |
| **Influenced by** | One artist names another as an influence (Wikidata). |

An artist is a **person** (one human being) or a **group** (a band, orchestra, choir or duo). The Discogs credit roles are sorted into
producer, engineer, writer and performer by rule `discogs-credit-role-v1`; non-musical roles are left out. Credits after the credited
artist's last active year, and credits between two artists already linked by a membership, are left out too (`discogs-credit-filter-v1`).

## Clusters {#clusters}

The sky shows at most 40 neighbours at a time. When an artist has more of one kind, the rest are folded into one star labelled, for example,
**+12 more members**. The list view and the table under the sky name how many are not shown. Filters make room: a narrower selection shows
more of what is left.

## Filters {#filters}

Open **Filters** under the artist's name. The heading shows how many filters are active.

- **Relation type**: tick the kinds of connection to show (within the lens).
- **Genre**: only neighbours in this genre family.
- **Country**: only neighbours from this country.
- **Era from** and **Era to**: only neighbours whose known dates touch these decades. Neighbours with unknown dates are kept.
- The numbers next to each value count the neighbours before filtering, so you see what a choice would leave.
- **Clear filters** removes them all.

Filters follow rule `neighbour-filter-v1`: a neighbour whose genre or country is unknown does not match a genre or country filter, but an
unknown date never removes a neighbour from an era. Every combination has its own page address, so a filtered view can be shared.

When nothing is left, the page says *No relations in this lens with these filters.*

## Derived connections {#derived}

Some connections are not in any source as such: Sonstellation works them out from MusicBrainz memberships. A **side project** is derived when
members of one group also play in another (rule `side-project-v2`). It is dated from the first year a shared member had been in both groups;
when that start is unknown, it is marked *date unknown*.

Derived connections are marked **Derived** (*derived from MusicBrainz memberships*) and are never shown as a source's fact.

## Troubleshooting {#troubleshooting}

- **The Sound lens is almost empty**: influences come from Wikidata and are known mostly for well-known artists.
- **A filter list is empty**: *No values among these neighbours* — none of the neighbours has a known value for it.
- **A neighbour disappears with an era filter although it was active then**: check its dates on the **Facts** tab; only known dates count.
