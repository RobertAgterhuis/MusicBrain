// Slice 4.0h (design 06, FR-100, FR-070): the list view's pure rules — URL toggle, the L shortcut, the SHOW chips and the mini map.
import { describe, expect, it } from "vitest";
import { MINI_MAP_RING, miniMapPoints, shownGroups, togglesListView, toggleGroup, withListView } from "@/lib/list-view";
import { DOUG, JELLY_JAM, KXM, TY } from "./fixtures/neighborhood";

describe("list view URL (FR-070)", () => {
  it("adds view=list last and keeps every other parameter in place", () => {
    expect(withListView("?lens=sound&tab=facts", true)).toBe("?lens=sound&tab=facts&view=list");
    expect(withListView("", true)).toBe("?view=list");
    expect(withListView("?view=list&lens=sound", true)).toBe("?lens=sound&view=list");
  });

  it("removes view and leaves a bare path when nothing else is left", () => {
    expect(withListView("?lens=sound&view=list", false)).toBe("?lens=sound");
    expect(withListView("?view=list", false)).toBe("");
  });
});

describe("the L shortcut", () => {
  const key = (k: string, target: Partial<{ tagName: string; isContentEditable: boolean }> = { tagName: "BODY" }, mods = {}) => ({
    key: k,
    ctrlKey: false,
    metaKey: false,
    altKey: false,
    target: { tagName: "BODY", isContentEditable: false, ...target },
    ...mods,
  });

  it("toggles on l or L anywhere but a text field", () => {
    expect(togglesListView(key("l"))).toBe(true);
    expect(togglesListView(key("L"))).toBe(true);
    expect(togglesListView(key("l", { tagName: "A" }))).toBe(true);
  });

  it("never fires while typing or with a modifier", () => {
    expect(togglesListView(key("l", { tagName: "INPUT" }))).toBe(false);
    expect(togglesListView(key("l", { tagName: "TEXTAREA" }))).toBe(false);
    expect(togglesListView(key("l", { tagName: "SELECT" }))).toBe(false);
    expect(togglesListView(key("l", { tagName: "DIV", isContentEditable: true }))).toBe(false);
    expect(togglesListView(key("l", undefined, { ctrlKey: true }))).toBe(false);
    expect(togglesListView(key("l", undefined, { metaKey: true }))).toBe(false);
    expect(togglesListView(key("l", undefined, { altKey: true }))).toBe(false);
    expect(togglesListView(key("k"))).toBe(false);
  });

  it("ignores a held key and custom text fields (review of 4.0h)", () => {
    expect(togglesListView(key("l", undefined, { repeat: true }))).toBe(false);
    const role = (r: string) => ({ tagName: "DIV", isContentEditable: false, getAttribute: (n: string) => (n === "role" ? r : null) });
    expect(togglesListView({ ...key("l"), target: role("combobox") })).toBe(false);
    expect(togglesListView({ ...key("l"), target: role("textbox") })).toBe(false);
    expect(togglesListView({ ...key("l"), target: role("button") })).toBe(true);
  });
});

describe("SHOW chips", () => {
  const all = ["member_of_in", "side_project_out", "personal"];

  it("switches a group off and on again, in the groups' order", () => {
    const off = toggleGroup(all, "side_project_out", all);
    expect(off).toEqual(["member_of_in", "personal"]);
    expect(toggleGroup(off, "side_project_out", all)).toEqual(all);
  });

  it("never hides the last group shown, so every group stays one chip away", () => {
    expect(toggleGroup(["personal"], "personal", all)).toEqual(["personal"]);
  });

  it("shows only the chosen groups, and every group when the choice names none that exist", () => {
    const groups = [{ key: "member_of_in" }, { key: "side_project_out" }];
    expect(shownGroups(groups, ["side_project_out"]).map((g) => g.key)).toEqual(["side_project_out"]);
    expect(shownGroups(groups, ["gone"]).map((g) => g.key)).toEqual(["member_of_in", "side_project_out"]);
  });
});

describe("mini map", () => {
  const nodes = [
    { mbid: DOUG, type: "member_of", colour: "#f00" },
    { mbid: TY, type: "member_of", colour: "#f00" },
    { mbid: JELLY_JAM, type: "side_project", colour: "#0f0" },
    { mbid: DOUG, type: "collaboration", colour: "#f00" },
    { mbid: KXM, type: "personal", colour: "#00f" },
  ];

  it("places every artist once, on its first group's ring, at a stable angle", () => {
    const pts = miniMapPoints(nodes, 100);
    expect(pts.map((p) => p.mbid)).toEqual([DOUG, TY, JELLY_JAM, KXM]);
    const r = (p: { x: number; y: number }) => Math.hypot(p.x - 50, p.y - 50);
    expect(r(pts[0]!)).toBeCloseTo(MINI_MAP_RING.member_of! * 50 * 0.9, 5);
    expect(r(pts[2]!)).toBeCloseTo(MINI_MAP_RING.side_project! * 50 * 0.9, 5);
    expect(r(pts[3]!)).toBeCloseTo(MINI_MAP_RING.personal! * 50 * 0.9, 5);
    expect(miniMapPoints(nodes, 100)).toEqual(pts);
  });

  it("keeps an artist's angle when other artists come or go (angle from the id only)", () => {
    const alone = miniMapPoints([nodes[2]!], 100)[0]!;
    const among = miniMapPoints(nodes, 100).find((p) => p.mbid === JELLY_JAM)!;
    expect(among.x).toBeCloseTo(alone.x, 9);
    expect(among.y).toBeCloseTo(alone.y, 9);
  });

  it("stays inside the square", () => {
    for (const p of miniMapPoints(nodes, 80)) {
      expect(p.x).toBeGreaterThan(0);
      expect(p.x).toBeLessThan(80);
      expect(p.y).toBeGreaterThan(0);
      expect(p.y).toBeLessThan(80);
    }
  });
});
