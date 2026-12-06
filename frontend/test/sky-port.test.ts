// ADR 0016: the SkyRenderer port contract every implementation inherits from SkyRendererBase.
import { describe, expect, it, vi } from "vitest";
import { toSkyGraph } from "@/sky/graph-model";
import { computeSkyLayout } from "@/sky/layout";
import { keyboardOrder, SkyRendererBase, type SkyTier } from "@/sky/port";
import { centre, DOUG, KINGS_X, neighborhood } from "./fixtures/neighborhood";

class FakeRenderer extends SkyRendererBase {
  graphs = 0;
  travels: string[] = [];
  disposed = false;
  constructor(tier: SkyTier) {
    super(tier);
  }
  protected onGraph() {
    this.graphs++;
  }
  protected onFocus() {}
  protected onTier() {}
  protected animateTravel(nodeId: string) {
    this.travels.push(nodeId);
    return Promise.resolve();
  }
  protected onDispose() {
    this.disposed = true;
  }
  insets: (number | number[])[] = [];
  protected override onViewInset() {
    this.insets.push(this.viewInsetLeft ? [this.viewInsetRight, this.viewInsetLeft] : this.viewInsetRight);
  }
  select(id: string) {
    this.emit("select", { nodeId: id });
  }
}

const graph = toSkyGraph({ centre, neighborhood, lens: "people", previous: null });
const layout = computeSkyLayout(graph, 1);

describe("SkyRenderer port contract", () => {
  it("refuses a layout that misses a node", () => {
    const r = new FakeRenderer("full");
    const partial = { ...layout, ids: layout.ids.slice(1), xyz: layout.xyz.slice(3) };
    expect(() => r.setGraph(graph, partial)).toThrow(/no position/);
    r.setGraph(graph, layout);
    expect(r.graphs).toBe(1);
  });

  it("emits focusChange once per change and ignores unknown ids", () => {
    const r = new FakeRenderer("full");
    r.setGraph(graph, layout);
    const seen = vi.fn();
    r.on("focusChange", seen);
    r.focus(DOUG);
    r.focus(DOUG);
    r.focus("not-a-node");
    r.focus(null);
    expect(seen.mock.calls.map((c) => c[0].nodeId)).toEqual([DOUG, null]);
  });

  it("clears focus when the new graph no longer has the focused node", () => {
    const r = new FakeRenderer("full");
    r.setGraph(graph, layout);
    r.focus(DOUG);
    const small = { ...graph, nodes: graph.nodes.filter((n) => n.id !== DOUG), edges: [] };
    r.setGraph(small, computeSkyLayout(small, 1));
    const seen = vi.fn();
    r.on("focusChange", seen);
    r.focus(DOUG);
    expect(seen).not.toHaveBeenCalled();
  });

  it("travels with animation except in the static tier (reduced motion, FR-102)", async () => {
    const full = new FakeRenderer("full");
    full.setGraph(graph, layout);
    await full.travelTo(DOUG);
    expect(full.travels).toEqual([DOUG]);
    const still = new FakeRenderer("static");
    still.setGraph(graph, layout);
    await still.travelTo(DOUG);
    expect(still.travels).toEqual([]);
  });

  it("unsubscribes listeners and drops them all on dispose", () => {
    const r = new FakeRenderer("full");
    const a = vi.fn();
    const b = vi.fn();
    const off = r.on("select", a);
    r.on("select", b);
    off();
    r.select(DOUG);
    expect(a).not.toHaveBeenCalled();
    expect(b).toHaveBeenCalledTimes(1);
    r.dispose();
    r.select(DOUG);
    expect(b).toHaveBeenCalledTimes(1);
    expect(r.disposed).toBe(true);
  });

  it("orders keyboard focus centre first, then clockwise, deterministically", () => {
    const order = keyboardOrder(graph, layout);
    expect(order[0]).toBe(KINGS_X);
    expect([...order].sort()).toEqual(graph.nodes.map((n) => n.id).sort());
    expect(keyboardOrder(graph, layout)).toEqual(order);
  });

  it("keeps a panel inset as whole, non-negative pixels and re-projects only on a change (D-47)", () => {
    const r = new FakeRenderer("full");
    r.setViewInset(528);
    r.setViewInset(528.2);
    r.setViewInset(-5);
    r.setViewInset(Number.NaN);
    expect(r.insets).toEqual([528, 0]);
  });

  it("takes a left inset too, so a map between two panels is centred between them (design 08)", () => {
    const r = new FakeRenderer("full");
    r.setViewInset(492, 272);
    r.setViewInset(492, 272.4);
    r.setViewInset(492);
    expect(r.insets).toEqual([[492, 272], 492]);
  });
});
