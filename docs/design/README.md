# Sonstellation — design spec (Phase 0, step 5)

Visual direction **"v3 extreme"** (decision D-17, 2026-12-04). Design system and tokens: [`.superdesign/design-system.md`](../../.superdesign/design-system.md)
and `packages/design-tokens`. Superdesign canvas (project `989a75aa-ef8b-4ec6-be20-20531dfa7536`):
https://superdesign.dev/teams/0c9a10fd-fea6-4842-9721-92e7542247e9/projects/989a75aa-ef8b-4ec6-be20-20531dfa7536

The prototypes in `prototypes/` are self-contained interactive HTML (open in a browser). They are **design references, not production code**:
data is illustrative, audio is simulated, scripts load from CDNs without SRI.

| # | Screen | Requirements | Prototype | Superdesign draft | Screenshots |
|---|---|---|---|---|---|
| 01 | Landing / search | FR-001, FR-002, FR-060 | [01-landing.html](prototypes/01-landing.html) | [606ce038](https://p.superdesign.dev/draft/606ce038-2e81-40c6-bfb6-798ec50d1b35) | `01-*` |
| 02 | Explore (the sky) | FR-002, FR-010–015, FR-020, FR-041, FR-102 | [02-explore.html](prototypes/02-explore.html) | [f9f04081](https://p.superdesign.dev/draft/f9f04081-b618-44cc-b4b9-d8b7edbc97f0) | `02-*` |
| 03 | Side panel — artist detail | FR-040, FR-041, FR-042, FR-092 | [03-side-panel.html](prototypes/03-side-panel.html) | [101d2da7](https://p.superdesign.dev/draft/101d2da7-9b5e-4943-bde1-7f373980fbb8) | `03-*` |
| 04 | Path — six degrees | FR-050, FR-051, FR-052, AI-02, AI-07 | [04-path.html](prototypes/04-path.html) | [ac9b6c58](https://p.superdesign.dev/draft/ac9b6c58-e1e3-43be-b80d-9d6e9fdd6069) | `04-*` |
| 05 | Time — line-ups through the years | FR-030, FR-031 | [05-time.html](prototypes/05-time.html) | [50453e01](https://p.superdesign.dev/draft/50453e01-444b-4011-9bf1-527e7b35e4f2) | `05-*` |
| 06 | List view — accessible | FR-100, WCAG 2.1 AA | [06-list-view.html](prototypes/06-list-view.html) | [8dc03593](https://p.superdesign.dev/draft/8dc03593-e4b8-49bf-bf33-5a385a472961) | `06-*` |
| 07 | Mobile — focus mode (390×844) | FR-101, FR-102 | [07-mobile-focus.html](prototypes/07-mobile-focus.html) | [3b1584a4](https://p.superdesign.dev/draft/3b1584a4-dd46-40bd-bbec-d3d50a26fd45) | `07-*` |
| 08 | Map — notes and personal links | FR-091–096, FR-111 | [08-map-notes.html](prototypes/08-map-notes.html) | [0df6cc54](https://p.superdesign.dev/draft/0df6cc54-dcae-4008-8c54-9b71d2b7cdd6) | `08-*` |

Rejected/superseded: v1 (Superdesign-generated, "not spectacular enough"), v2 *rich 2D* (draft `f1000da6`, kept on the canvas for comparison).

## UX invariants every screen keeps

- **Facts vs personal**: sourced facts carry a source chip (type · source · licence · period · confidence); personal notes and links are aurora
  pink, hand-drawn/dotted, with a pen icon — never styled like facts (FR-093, §1 core principle).
- **AI text is grounded**: every narration segment shows its evidence chips; hovering one lights its edge (AI-02).
- **Opinion is soft**: *sounds like* is an aurora ribbon, never a hard line (FR-011).
- **Where you came from**: the previous centre stays as a dimmed star on a golden trail; breadcrumbs always visible (FR-010, FR-015).
- **Every view has a list equivalent** (L), full keyboard support, visible focus ring; reduced motion = static tier (FR-100, FR-102).
- **Spectacle never blocks a task**: the intro is first-visit only and skippable; effects degrade by tier (full → reduced → flat → static).

## Known limitations of the prototypes

- Illustrative data. Path 04 uses relations believed real (John Paul Jones' string arrangement on *She's a Rainbow*; Them Crooked Vultures
  line-up; Grohl drumming on QOTSA's *Songs for the Deaf*; Brant Bjork in Fu Manchu) plus **one assumed hop** (Bo Diddley → The Rolling
  Stones as `influenced_by` in Wikidata, unchecked); Kyuss/QOTSA member years are approximate. All narration text and notes are placeholders.
- Beat reactivity is simulated from tempo (112 BPM); real embeds do not expose audio (OQ-15).
- Desktop screens were checked at 1440×900, mobile at 390×844; no tablet breakpoint yet.
- Screen 08: the trail bar scrolls (third session behind a fade); with parallax a label near the edge may briefly pass under a panel.
