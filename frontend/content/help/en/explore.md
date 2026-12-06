---
title: Exploring the sky
summary: Search an artist, read the sky around it, travel from star to star and find everything about the artist in its panel.
---

## What it is {#what-it-is}

Sonstellation shows the music world as a night sky. Every artist is a star; every known connection between two artists — a membership, a side
project, a collaboration, a credit, an influence — is a line between their stars. You start with one artist in the middle and travel outward,
one click at a time. Exploring never needs an account.

Every fact comes from an open source (MusicBrainz, Wikidata, Wikipedia, Discogs) and carries that source and its licence. AI never adds
facts to the sky.

## Search {#search}

The search box sits in the middle of the start page and in the header of every artist page.

- Type at least a part of a name. Suggestions appear while you type, with the kind of artist (person, group, orchestra …) and the origin.
- **↑** and **↓** choose, **Enter** travels, **Esc** closes the list.
- The search covers the whole MusicBrainz catalogue, including aliases and other spellings. Well-known artists come first when names are
  alike (rule `search-ranking-v2`).
- Under the search box on the start page, **Try** offers a few starting points.

## The sky {#sky}

The artist you chose is the bright star in the centre. Around it are its neighbours: the artists directly connected to it in the current
[lens](/help/lenses#lenses). Together they form its **neighbourhood**.

| What you see | What it means |
|---|---|
| The colour of a star | Its **genre family** (rock, jazz, electronic …). The sky's haze takes the colour of the centre's genre. |
| The size of a star | Its **prominence**: how widely the artist is connected and listed, from 0 to 1 (metric v1). |
| The distance from the centre | The kind of connection: members sit on the inner ring, other connections further out (`sky-layout-v2`). |
| A solid line with moving light | A sourced fact, such as a membership or a credit. |
| A soft ribbon of light | *Sounds like*: a similarity signal, an opinion rather than a fact. |
| A dotted pink line | One of [your own links](/help/notes#personal-links), visible only to you. |
| A golden line | The way you came: *you came from here*. |
| A star labelled "+N more …" | More neighbours of one kind than fit; see [clusters](/help/lenses#clusters). |

The layout is seeded: the same artist with the same data and filters always gives the same sky, so a link you share shows exactly what you
saw.

## The centre {#centre}

The centre is the artist the sky turns around. Its name is the page title, and the [panel](#panel) on the right is about it. The centre
star pulses gently; when you choose **Play through time** or travel, the sky moves around it.

## Travel {#travel}

- **Click a star** to travel there: the sky flies to the new artist, which becomes the centre.
- **Hover or focus a line** to see what it is: its type, period, source and confidence.
- **Find a route from here** under the artist's name starts a [route](/help/paths#find-route) with this artist as the start.
- Your browser's back button returns to the previous artist; every view has its own address (lens, year, filters, tab), so you can
  bookmark or share it.

## The artist panel {#panel}

On a wide screen the panel sits on the right of the sky. The **×** closes it; **Show details** opens it again. It has these tabs:

| Tab | What it holds |
|---|---|
| **Listen** | Official players (YouTube, Spotify, Deezer), loaded only when you ask. See [Listening](/help/listen#listen-tab). |
| **About** | A short introduction from Wikipedia with its revision and licence. Signed in: **Yours** (favourite and tags) and your note. |
| **Facts** | Years active or lived, origin, type, genres and prominence, each with its source; then the list of **Sources**. |
| **Line-up** | Groups only: the members through the years. See [Time and line-up](/help/time#lineup). |
| **Discography** | Releases from MusicBrainz grouped as albums, EPs, singles and more; titles link to MusicBrainz. |
| **Links** | Signed in: **Your links**. Then the artist's pages elsewhere (official site, Wikipedia, streaming services). |

The chosen tab is part of the page address, so a link opens the same tab. The discography shows the first 100 releases in a fixed order
(`discography-order-v1`): albums and EPs open, the long tail folded.

## Facts and sources {#facts-sources}

Every fact names its **source** with a small chip, and the **Sources** list on the **Facts** tab gives each source with its **licence** and a
link. Sonstellation uses MusicBrainz (CC0) for artists, groups, memberships and releases, Wikidata (CC0) for influences and links, Wikipedia
(CC BY-SA) for introductions and Discogs (CC0) for credits on releases.

The **confidence** of a connection (high, medium, low) follows fixed rules per source. A connection marked **Derived** is worked out by
Sonstellation from MusicBrainz memberships; see [Derived connections](/help/lenses#derived).

## List view {#list-view}

The list view shows the same connections as the sky, as a table you can use with the keyboard or a screen reader.

- Open it with **L** or the **List view** button in the header; **Esc** or **Back to the sky** closes it.
- **↑** **↓** move, **Home** and **End** jump, **Enter** travels to the artist in that row.
- The **Show** chips limit the list to some kinds of connection; the mini map highlights the focused row in the sky.
- Without JavaScript, the table is on the page under the sky.

## Keyboard {#keyboard}

| Key | Where | What it does |
|---|---|---|
| **Tab** | anywhere | Moves to the next control; the first stop is **Skip to content**. |
| **Arrow keys** | the sky | Move the focus ring from star to star. |
| **Enter** | the sky, the list | Travels to the focused artist. |
| **Escape** | the sky, lists, menus | Leaves the sky, closes the list view, a menu or the search suggestions. |
| **L** | an artist page | Opens or closes the list view (not while typing). |

## On a phone {#phones}

- The header is one row: the logo, the search, a lens button and a menu button with the list view, **Help**, the language and your account.
- The sky fills the top of the screen; the focus card under the title shows one connection at a time — swipe or use the arrows, and
  **Travel to …** goes there.
- The panel is a sheet at the bottom: tap a tab or the handle to open it, **Esc** or the handle to close it.
- When your device asks for reduced motion, the sky stands still and travel is a quick fade.

## Surprise me {#surprise}

**Surprise me** in the header jumps to a lesser-known artist two to four steps away from the centre in the current lens.

- The jump is chosen from the less prominent half of the artists at that distance, by a seed (rule `surprise-v1`). The same seed from the
  same artist with the same data always lands on the same artist.
- **Same jump (shareable link)** keeps that seed in the address; **Another surprise** draws a new one.
- When an artist has nobody two to four steps away in this lens, the page says so: try another lens or travel on first.

## Your trail {#trail}

**Your trail** at the bottom of an artist page lists the artists you visited in this session, newest last; click one to go back. In the sky,
the golden line marks where you came from. Signed in, your trail is also kept as a [trail](/help/maps#trails) you can turn into a map.

## Troubleshooting {#troubleshooting}

- **The sky stays dark or says it needs WebGL**: your browser does not offer WebGL. The list of connections under the sky shows the same
  information; the [list view](#list-view) works too.
- **An artist is missing**: Sonstellation shows what MusicBrainz holds. A merged artist redirects; a removed one shows *This star is not in
  our sky*.
- **Few or no connections**: try another [lens](/help/lenses#lenses), clear the [filters](/help/lenses#filters) or set the year to
  **All years**.
- **A fact looks wrong**: open its source from the **Facts** tab; corrections belong in the source (for example MusicBrainz) and appear here
  after the next data update.
