// D-47, design 03: the side panel's tab comes from `?tab=`; anything unknown falls back to the page's default.
import { describe, expect, it } from "vitest";
import { PANEL_TABS, parsePanelTab } from "@/lib/panel";

describe("parsePanelTab", () => {
  it("accepts every known tab", () => {
    for (const tab of PANEL_TABS) expect(parsePanelTab(tab)).toBe(tab);
  });

  it("takes the first of repeated values and refuses anything else", () => {
    expect(parsePanelTab(["facts", "about"])).toBe("facts");
    expect(parsePanelTab(undefined)).toBeNull();
    expect(parsePanelTab("")).toBeNull();
    expect(parsePanelTab("Facts")).toBeNull();
    expect(parsePanelTab("constructor")).toBeNull();
  });
});
