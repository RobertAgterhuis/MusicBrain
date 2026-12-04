# Sonstellation — design system

Source of truth for the design spec (brief §6.2, D-12). The token values below become `packages/design-tokens` (ADR 0006).
UI copy in British English (D-14); every screen also exists in Dutch (D-06) — leave room for ~30 % longer Dutch labels.

## 1. Product context

**Sonstellation** is a visual, explorable map of the music world. Type a band or artist; it appears as a glowing star on a night sky. Its
connections bloom outward: band members, side projects, collaborators, producers, similar-sounding artists. Click any star and it becomes the
new centre. Listen as you go, scrub through time to watch line-ups change, ask "how do I get from Bo Diddley to Queens of the Stone Age?",
and keep your journeys as your own maps — a personal "second brain" for music that exports to Obsidian.

Core principle: **the source graph is the truth**. AI explains and helps navigate; it never invents facts. **Personal content is always
visibly separate from sourced facts.**

Audience: music lovers and nerds (desktop first, responsive to mobile). Not a streaming service, not a social network.

### Jobs to be done
1. "Show me who this band is connected to, and let me wander."
2. "Explain how artist A connects to artist B."
3. "Show me how this band's line-up changed over the years."
4. "Let me listen while I explore."
5. "Let me keep, annotate and export what I discovered."

### Key screens
1. Landing / search — 2. Explore (graph) — 3. Side panel (artist detail) — 4. Path view (six degrees + narration) — 5. Time slider + line-up
timeline — 6. List view (accessible equivalent of the graph) — 7. Mobile focus mode — 8. Map / notes view (personal layer).

## 2. Visual direction

- **Night sky.** The canvas is a deep blue-black sky with a very subtle star-dust texture and a faint vignette. The graph is the hero; UI
  chrome is quiet, translucent and pushed to the edges.
- **Luminous nodes.** Artists are glowing points of light (a bright core + soft halo). Size = prominence; hue = genre family. The centre
  node is brightest and has a slow "breathing" halo. The previous centre stays visible but dimmed (FR-010).
- **Restrained typography.** One UI family (Inter), one display face used sparingly for artist names in headers (Instrument Serif, regular
  and italic). No other fonts.
- **Glass panels.** Panels and popovers: `rgba(255,255,255,0.04)` fill, `backdrop-filter: blur(14px)`, 1px border `rgba(255,255,255,0.08)`,
  radius 16px (panels) / 12px (cards) / 999px (pills).
- **One UI accent: starlight amber** for focus, primary actions and selection. Genre hues are reserved for nodes and genre chips only.
- **Personal layer accent: aurora pink**, used ONLY for user-made content (personal links, notes markers, own tags) so it can never be
  mistaken for sourced facts.

### 2a. Chosen direction: "v3 extreme" (D-17, 2026-12-04)

Reference prototype: `.superdesign/tmp/explore-v3.html` (Superdesign draft *02 Explore — v3 extreme*). Every screen follows it:

- **Nebula sky** tinted by the centre artist's genre family (re-tints on travel), three parallax star layers with twinkle, drifting dust.
- **3D depth**: every node has a depth (z) by relation type (members closest, sound-alikes furthest); perspective projection, mouse parallax,
  a slow orbit of the whole constellation; far stars are softer (depth of field) and dimmer.
- **Stars**: white-hot core into the genre hue, bloom halo, four-point diffraction spikes for prominent artists; groups carry a thin ring.
- **Light along facts**: photons flow outward along factual edges; *sounds like* is an aurora ribbon; your own links are pink hand-drawn dots.
- **Big cinematic name** of the centre artist top-left in Instrument Serif (64px) with a genre glow; meta line with counts.
- **Travel** (click, Enter, breadcrumb): warp streaks + supernova shock ring, camera glides, neighbours bloom out; the previous centre stays as a
  dimmed star labelled *YOU CAME FROM HERE* on a golden dotted trail.
- **Beat**: pressing Play in Listen makes the centre star pulse on the beat (tempo-driven), with a spectrum ring, shock rings and faster photons.
- **Intro** (first visit only, skippable with Esc / *Skip intro*): hyperspace streaks, title card, the chrome fades in afterwards.
- **Effect tiers**: full → reduced → flat → static (reduced motion = static). Interaction and data never depend on the tier.

## 3. Colour tokens

| Token | Value | Use |
|---|---|---|
| `sky.950` | `#05070D` | Canvas background (base) |
| `sky.900` | `#0A0F1C` | Canvas gradient centre, app background |
| `sky.800` | `#121A2E` | Raised surfaces without blur (mobile), inputs |
| `sky.700` | `#1C2742` | Hover surfaces, separators |
| `glass.fill` | `rgba(255,255,255,0.04)` | Panels, popovers |
| `glass.border` | `rgba(255,255,255,0.08)` | Panel borders |
| `text.primary` | `#EEF1F8` | Headings, body (contrast ≥ 15:1 on sky.950) |
| `text.secondary` | `#A9B3C9` | Secondary text (≥ 7:1) |
| `text.muted` | `#7682A0` | Captions, attribution (≥ 4.5:1 on sky.900) |
| `accent.starlight` | `#F5C66B` | Primary action, focus ring, selected state |
| `accent.starlight.soft` | `rgba(245,198,107,0.16)` | Selected backgrounds, focus halo |
| `personal.aurora` | `#FF7AC6` | Personal links, own notes, own tags (only) |
| `state.danger` | `#FF6B6B` | Errors |
| `state.success` | `#5BE3A8` | Success |

### Genre family palette (node hue; chips)
Designed to be distinguishable on the dark sky and paired with a **shape/label redundancy** (never colour alone, WCAG 1.4.1):

| Family | Hex | | Family | Hex |
|---|---|---|---|---|
| Rock | `#FF8A5B` | | Folk | `#C8B88A` |
| Metal | `#B0BEC5` | | Country | `#E0A458` |
| Punk | `#FF5C8A` | | Classical | `#E8E3FF` |
| Pop | `#FFD166` | | Reggae | `#7BD389` |
| Electronic | `#4DD8FF` | | Latin | `#FF9F43` |
| Hip hop | `#B388FF` | | World | `#3DDC97` |
| Jazz | `#5B8CFF` | | Soul / R&B | `#F78FB3`* |
| Blues | `#4A90E2` | | Other / unknown | `#9AA5BF` |

\* Soul/R&B is close to `personal.aurora`; personal content is therefore never shown as a node fill, only as dotted links, outlined badges and
the "pen" icon.

## 4. Typography

| Role | Font | Size / line height | Weight |
|---|---|---|---|
| Display (artist name in side panel header, landing title) | Instrument Serif | 40/44 (desktop), 32/36 (mobile) | 400; italic for emphasis |
| H2 (panel section titles) | Inter | 13/16, uppercase, letter-spacing 0.08em | 600 |
| Body | Inter | 15/22 | 400 |
| Small / meta | Inter | 13/18 | 400–500 |
| Caption / attribution | Inter | 12/16 | 400, `text.muted` |
| Node labels (canvas) | Inter | 12–14 by prominence | 500, with a 2px `sky.950` text halo for legibility |

Numbers in tabular figures (`font-variant-numeric: tabular-nums`) in timelines and years.

## 5. Spacing, radius, elevation

- Spacing scale (px): 2, 4, 8, 12, 16, 24, 32, 48, 64.
- Radius: 6 (chips), 12 (cards), 16 (panels), 999 (pills, search).
- Elevation is glow, not shadow: `0 0 0 1px glass.border, 0 8px 32px rgba(0,0,0,0.45)`; focus = `0 0 0 2px accent.starlight` +
  `0 0 16px accent.starlight.soft`.
- Layout: full-bleed canvas; top bar 56px (search centred, max-width 560px); right side panel 400px (desktop) as a glass sheet; bottom
  dock for time slider (72px). Breakpoints: 640, 1024, 1440.

## 6. Graph styling (FR-011, FR-012, FR-014)

| Relation type | Edge style | Notes |
|---|---|---|
| `member_of` | **Solid** line, 1.5px, white at 55 % | The backbone; brightens to 90 % on hover |
| `side_project` / `solo_project` | **Branching** line: solid stem that forks into two thin tines near the target | Reads as "grew out of" |
| `collaboration` / `featured_on` | **Dashed** 6–4, 1.25px | |
| `credit` (producer, engineer, songwriter, session) | **Thin** 0.75px, white at 35 % | Only visible with the Credits lens |
| `similar_to` | **Soft glow**: no stroke, a blurred gradient ribbon (8–14px) in the target's genre hue at 25 % | Never a hard line — it is an opinion |
| `influenced_by` | Thin line with a small arrowhead | Wikidata |
| **Personal link** | **Hand-drawn, dotted** 2px in `personal.aurora`, slight wobble, a small pen icon at mid-point | Never merged with sourced edges; only visible to owner |

- Node: core circle (radius 4–18px by prominence) + halo (2.5× radius, 20 % opacity) in genre hue. Group nodes have a thin ring; persons are
  solid (shape redundancy for colour-blind users).
- Cluster node: "+23 more collaborators" pill on the canvas, glass style, count in tabular figures.
- Edge tooltip (hover/focus): relation type, period ("1989–1998"), source(s) with licence ("MusicBrainz · CC0"), confidence as a 5-dot
  meter and the word (e.g. "high"), "derived from …" for derived relations.

## 7. Motion

- **Bloom** (FR-002): neighbours emerge from the centre along their edges with staggered timing (20ms per node, 420ms each,
  `cubic-bezier(0.22, 1, 0.36, 1)`), halos fade in after the core.
- **Re-centre** (FR-010): camera glides 600ms; old centre dims to 45 % and shrinks 15 %.
- **Path highlight**: route edges light up hop by hop (150ms per hop); off-path elements dim to 20 %.
- **Breathing** centre halo: 4s ease-in-out loop, ±6 % scale.
- `prefers-reduced-motion` (FR-102): no bloom/glide/breathing; instant state changes with a 120ms cross-fade only.

## 8. Accessibility (FR-100, WCAG 2.1 AA)

- Every graph view has a **List view** equivalent (toggle in the top bar, keyboard shortcut `L`), fully keyboard-navigable as a tree.
- Visible focus ring everywhere (starlight); canvas nodes reachable by keyboard (Tab into canvas, arrow keys move between neighbours, Enter
  re-centres).
- Text contrast ≥ 4.5:1; colour never the only carrier of meaning (shape + label + pattern for edges).
- Touch targets ≥ 44px on mobile.

## 9. Components (shadcn/ui based, themed with these tokens)

Search field with typeahead (results show name, disambiguation line: country flag + code, years active, genre chip) · Pill buttons · Icon
buttons (40px) · Glass panel / sheet · Tabs (side panel sections) · Genre chip · Relation-type legend · Lens toggle (segmented: People /
Sound / Credits) · Time slider with year ticks and decade labels · Line-up swimlane chart · Breadcrumb trail (chips with tiny star icons) ·
Attribution footer ("Facts: MusicBrainz (CC0) · Bio: Wikipedia (CC BY-SA 4.0), rev 123456") · Embed card (YouTube/Spotify/Deezer) ·
Narration card (streamed text segments, each with an evidence chip linking to its relation) · Personal-note card (aurora left border, pen
icon, "Your note") · Toasts.

## 10. Screen-specific requirements (what each screen must show)

1. **Landing / search**: night sky with a faint pre-rendered constellation; title "Sonstellation" in Instrument Serif; one large search
   field ("Search an artist or band…"); typeahead with disambiguation for duplicate names (e.g. two "Nirvana"s: US 1987–1994 grunge vs UK
   1965– psychedelic); "Surprise me" secondary action; small footer with sources and licences.
2. **Explore**: King's X at the centre, members (Doug Pinnick, Ty Tabor, Jerry Gaskill) and side projects (e.g. KXM, Pinnick Gales
   Pridgen) blooming out; top bar (search, lens toggle, list-view toggle, account); breadcrumbs at bottom-left; legend of edge types;
   one cluster pill "+23 more collaborators"; edge tooltip visible on one edge.
3. **Side panel**: right glass sheet for King's X: name, disambiguation, years active (1979–present), origin (Springfield, Missouri, US),
   genre chips, bio summary with Wikipedia attribution, line-up, discography grid with cover art (placeholders where not licensed), embed
   card (YouTube), external links, attribution footer per fact category.
4. **Path view**: "From Bo Diddley → to Queens of the Stone Age"; relation-type filter; highlighted route of 4 hops across the dimmed
   graph; narration panel streaming hop-by-hop segments, each with an evidence chip ("member_of · MusicBrainz · 1996–2001").
5. **Time slider**: bottom dock with year slider (1979–2026) set to 1994; graph shows only relations active in 1994; side panel shows the
   line-up swimlane (members as lanes, bars per period, a vertical marker at 1994).
6. **List view**: the same neighbourhood as an accessible tree/table grouped by relation type, with period, source, confidence columns;
   keyboard focus visible on one row.
7. **Mobile focus mode** (390×844): one artist card at a time with its neighbours as a horizontal swipe carousel below; mini-graph of one
   hop; bottom sheet for details; large touch targets.
8. **Map / notes view**: a saved map "Desert rock roots" with nodes, sourced edges and two personal links (aurora, dotted, hand-drawn,
   labelled "reminds me of", "listen together"); right panel with the user's Markdown note (clearly labelled "Your note") separated from
   the "Sourced facts" section; actions: Export to Obsidian, Share link, Rename.
