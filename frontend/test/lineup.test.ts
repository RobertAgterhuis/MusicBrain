// FR-031: the line-up chart model (lib/lineup.ts) and FR-030 URL year (?at=).
import { describe, expect, it } from "vitest";
import type { components } from "@sonstellation/api-client";
import { changesIn, decadeTicks, lineupChart, lineupEvents, nextPlayYear } from "@/lib/lineup";
import { artistHref, loadArtistView } from "@/state/url-state";

type Lineup = components["schemas"]["LineupResponse"];

const GROUP = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";
let seq = 0;
const membership = (member: string, begin: string | null, end: string | null, ended: boolean, role: string | null = null) => ({
  id: `00000000-0000-4000-8000-${String(++seq).padStart(12, "0")}`,
  type: "member_of",
  role,
  from: member,
  to: GROUP,
  period: { begin, end, ended },
  source: "musicbrainz",
  license: "CC0-1.0",
  confidence: 1,
  derived: false,
  evidenceRelationIds: [],
});
const person = (mbid: string, name: string) => ({
  mbid,
  name,
  kind: "person",
  disambiguation: null,
  country: null,
  lifeSpan: { begin: null, end: null, ended: false },
  genreFamily: null,
  prominence: 0.5,
});
const PORTNOY = "00000000-0000-4000-8000-0000000000a1";
const MANGINI = "00000000-0000-4000-8000-0000000000a2";
const MOORE = "00000000-0000-4000-8000-0000000000a3";
const GHOST = "00000000-0000-4000-8000-0000000000a4";

const lineup: Lineup = {
  group: GROUP,
  dataVersion: "mb-test",
  orderRule: "lineup-order-v1",
  members: [
    {
      member: person(PORTNOY, "Mike Portnoy"),
      memberships: [membership(PORTNOY, "1985", "2010", true, "drums"), membership(PORTNOY, "2023", null, false, "drums")],
    },
    { member: person(MOORE, "Kevin Moore"), memberships: [membership(MOORE, "1985", null, true, "keyboard")] },
    { member: person(MANGINI, "Mike Mangini"), memberships: [membership(MANGINI, "2010-09", "2023", true)] },
    { member: person(GHOST, "Unknown Hand"), memberships: [membership(GHOST, null, null, false)] },
  ],
};

describe("lineupChart", () => {
  const chart = lineupChart(lineup, 2026);

  it("keeps the API order and turns dated memberships into bars", () => {
    expect(chart.rows.map((r) => r.name)).toEqual(["Mike Portnoy", "Kevin Moore", "Mike Mangini", "Unknown Hand"]);
    expect(chart.rows[0]!.bars.map((b) => [b.from, b.to, b.stillGoing])).toEqual([
      [1985, 2010, false],
      [2023, 2026, true],
    ]);
    expect(chart.rows[0]!.roles).toEqual(["drums"]);
  });

  it("draws an ended membership without end date as a stub of its start year, never a guessed end", () => {
    expect(chart.rows[1]!.bars).toEqual([expect.objectContaining({ from: 1985, to: 1985, endUnknown: true, stillGoing: false })]);
  });

  it("lists a membership without a known start as undated instead of placing it", () => {
    expect(chart.rows[3]!.bars).toEqual([]);
    expect(chart.rows[3]!.undated).toHaveLength(1);
  });

  it("spans the bars, up to now while a membership still goes on", () => {
    expect(chart.span).toEqual({ first: 1985, last: 2026 });
  });

  it("has no span when nothing is dated", () => {
    expect(lineupChart({ ...lineup, members: [lineup.members[3]!] }, 2026).span).toBeNull();
  });

  it("names who joins and who leaves in a year", () => {
    expect(changesIn(chart, 2010)).toMatchObject({ joins: ["Mike Mangini"], leaves: ["Mike Portnoy"] });
    expect(changesIn(chart, 2023)).toMatchObject({ joins: ["Mike Portnoy"], leaves: ["Mike Mangini"] });
    const ids = changesIn(chart, 2010);
    expect(ids.joinIds).toEqual([chart.rows.find((r) => r.name === "Mike Mangini")!.mbid]);
    expect(ids.leaveIds).toEqual([chart.rows.find((r) => r.name === "Mike Portnoy")!.mbid]);
    // An end on an unknown date is not a "leaves" in any year.
    expect(changesIn(chart, 1985).leaves).toEqual([]);
  });

  it("lists every year with a change once, in year order, with its counts (design 05 event dots)", () => {
    const events = lineupEvents(chart);
    expect(events.map((e) => e.year)).toEqual([...events.map((e) => e.year)].sort((p, q) => p - q));
    expect(new Set(events.map((e) => e.year)).size).toBe(events.length);
    expect(events.find((e) => e.year === 2010)).toEqual({ year: 2010, joins: 1, leaves: 1 });
    expect(events.every((e) => e.joins + e.leaves > 0)).toBe(true);
  });

  it("plays from the first year, one year at a time, and stops at the last", () => {
    expect(nextPlayYear(null, 1985, 2026)).toBe(1985);
    expect(nextPlayYear(1985, 1985, 2026)).toBe(1986);
    expect(nextPlayYear(1970, 1985, 2026)).toBe(1985);
    expect(nextPlayYear(2026, 1985, 2026)).toBeNull();
  });

  it("places decade ticks inside the span", () => {
    expect(decadeTicks({ first: 1968, last: 2023 })).toEqual([1970, 1980, 1990, 2000, 2010, 2020]);
    expect(decadeTicks({ first: 1971, last: 1979 })).toEqual([]);
  });
});

describe("time-slider year in the URL", () => {
  it.each([
    ["1984", 1984],
    ["1000", 1000],
    ["2100", 2100],
    ["999", null],
    ["2101", null],
    ["19x4", null],
    ["+1984", null],
    ["1984.5", null],
  ])("?at=%s → %s", async (raw, expected) => {
    expect((await loadArtistView(new URLSearchParams({ at: raw }))).at).toBe(expected);
  });

  it("is kept in the href only when given", () => {
    expect(artistHref(GROUP, { lens: "people", at: 1984 })).toBe(`/artist/${GROUP}?at=1984`);
    expect(artistHref(GROUP, { lens: "sound", at: null })).toBe(`/artist/${GROUP}?lens=sound`);
  });
});
