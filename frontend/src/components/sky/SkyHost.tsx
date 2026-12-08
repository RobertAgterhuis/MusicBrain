"use client";

// Hydrates the server-rendered artist page into the sky (ADR 0016). The layout runs in a worker (seeded, NFR-02); three.js is a
// dynamically imported chunk loaded after the page is idle, so the LCP stays the SSR content. Keyboard navigation, the live region
// and the edge hover card (FR-014) are React; drawing, picking and labels are behind the SkyRenderer port.
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Dots } from "@/components/Dots";
import { useRouter } from "@/i18n/navigation";
import { confidenceDisplay, formatPeriodDetail, licence, sourceName } from "@/lib/format";
import { knownType } from "@/lib/relations";
import { primaryTypeOf } from "@/sky/graph-model";
import { runLayout } from "@/sky/layout-client";
import { keyboardOrder, webglAvailable, type SkyEdge, type SkyGraph, type SkyLayout, type SkyRenderer, type SkyTier } from "@/sky/port";
import { artistHref, trailAfterTravel, type Lens } from "@/state/url-state";
import { PANEL_TOGGLED, SKY_FOCUS } from "@/lib/panel";

type Phase = "layout" | "loading" | "ready" | "unavailable";

export interface SkyHostProps {
  graph: SkyGraph;
  seed: number;
  lens: Lens;
  trail: string[];
  centreName: string;
  /** A precomputed layout (the path page's left-to-right route) instead of the seeded force layout. */
  fixedLayout?: SkyLayout;
  /** Keyboard order instead of clockwise (the path page walks the route in order). */
  order?: string[];
  /** Where selecting a star goes; default: that artist's page with the trail extended. */
  travelHref?: (id: string) => string;
  /** Accessible name of the sky; default: the constellation around the centre. */
  label?: string;
  /** Draw the centre's name in the sky (the artist page shows it as the heading instead). */
  labelCentre?: boolean;
  /** FR-093: the visitor's own links, drawn over the graph but never part of the layout (the sky stays the same for everyone, NFR-02). */
  overlayEdges?: readonly SkyEdge[];
  /** CSS px of the sky covered by a side panel at the `lg` breakpoint and up (D-47); the centre is drawn left of it. */
  panelInset?: number;
  /** Pixels covered by a panel on the left from `lg` (design 08). */
  leftInset?: number;
}

const reducedMotionQuery = "(prefers-reduced-motion: reduce)";
/** Tailwind `lg`: from here the artist and path pages lay their panel over the right of the sky. */
const panelQuery = "(min-width: 1024px)";
// FR-101: below the md breakpoint the focus mode replaces the sky, so the WebGL renderer is not even loaded there.
const focusModeQuery = "(max-width: 767px)";

export function SkyHost({
  graph,
  seed,
  lens,
  trail,
  centreName,
  fixedLayout,
  order: fixedOrder,
  travelHref,
  label,
  labelCentre = false,
  overlayEdges,
  panelInset,
  leftInset,
}: SkyHostProps) {
  const t = useTranslations("sky");
  const tr = useTranslations("relations");
  const te = useTranslations("edge");
  const tp = useTranslations("period");
  const locale = useLocale();
  const router = useRouter();
  const hostRef = useRef<HTMLDivElement>(null);
  const rendererRef = useRef<SkyRenderer | null>(null);
  const [phase, setPhase] = useState<Phase>("layout");
  const [workerLayout, setLayout] = useState<SkyLayout | null>(null);
  const layout = fixedLayout ?? workerLayout;
  const [tier, setTier] = useState<SkyTier | null>(null);
  const [focused, setFocused] = useState<string | null>(null);
  const [narrow, setNarrow] = useState(false);
  const [hoverEdge, setHoverEdge] = useState<{ id: string; x: number; y: number } | null>(null);
  const panelOpen = useRef(true);

  const order = useMemo(() => fixedOrder ?? (layout ? keyboardOrder(graph, layout) : []), [graph, layout, fixedOrder]);
  const nodeById = useMemo(() => new Map(graph.nodes.map((n) => [n.id, n])), [graph]);
  const drawn = useMemo<SkyGraph>(
    () => (overlayEdges && overlayEdges.length > 0 ? { ...graph, edges: [...graph.edges, ...overlayEdges] } : graph),
    [graph, overlayEdges],
  );
  const drawnRef = useRef(drawn);
  useEffect(() => {
    drawnRef.current = drawn;
  }, [drawn]);
  const edgeById = useMemo(() => new Map(drawn.edges.map((e) => [e.id, e])), [drawn]);

  const doTravel = (id: string) => {
    const node = nodeById.get(id);
    if (!node || node.role === "cluster" || id === graph.centre) return;
    const go = () => router.push(travelHref ? travelHref(id) : artistHref(id, { lens, trail: trailAfterTravel(trail, graph.centre, id) }));
    const r = rendererRef.current;
    if (r) void r.travelTo(id).then(go);
    else go();
  };

  const clusterLabel = (relationType: string, count: number) => {
    const type = knownType(relationType);
    return tr(`cluster.${type}`, { count });
  };
  // Latest callbacks for listeners registered once inside the renderer effect.
  const travel = useRef(doTravel);
  const labelRef = useRef(clusterLabel);
  useLayoutEffect(() => {
    travel.current = doTravel;
    labelRef.current = clusterLabel;
  });
  const cameFrom = t("cameFrom");
  const joinsWord = t("joins");
  const leavesWord = t("leaves");

  // 1. Layout in the worker (independent of WebGL, so the determinism hook works everywhere).
  useEffect(() => {
    if (fixedLayout) return;
    let cancelled = false;
    runLayout(graph, seed).then((l) => {
      if (!cancelled) setLayout(l);
    });
    return () => {
      cancelled = true;
    };
  }, [graph, seed, fixedLayout]);

  useEffect(() => {
    const mq = window.matchMedia(focusModeQuery);
    const update = () => setNarrow(mq.matches);
    update();
    mq.addEventListener("change", update);
    return () => mq.removeEventListener("change", update);
  }, []);

  // The mobile focus card names the artist it shows (design 07); remembered, so a renderer that starts later still rings it.
  const cardFocus = useRef<string | null>(null);
  useEffect(() => {
    // Only on phones: from `md` the card is hidden and the keyboard owns the focus ring.
    const phone = window.matchMedia(focusModeQuery);
    const onFocusCard = (e: Event) => {
      if (!phone.matches) return;
      cardFocus.current = (e as CustomEvent<{ id: string | null }>).detail?.id ?? null;
      rendererRef.current?.focus(cardFocus.current);
    };
    window.addEventListener(SKY_FOCUS, onFocusCard);
    return () => window.removeEventListener(SKY_FOCUS, onFocusCard);
  }, []);

  // 2. Renderer: lazily imported once the layout is known and the page is idle. Narrow screens (design 07, D-47) get the sky too, in the
  // reduced tier (no spikes, no photons), with the focus card below steering the focus ring.
  useEffect(() => {
    if (!layout || !hostRef.current) return;
    const host = hostRef.current;
    let disposed = false;
    const mq = window.matchMedia(reducedMotionQuery);
    const tierNow = (): SkyTier => (mq.matches ? "static" : narrow ? "reduced" : "full");
    const wide = window.matchMedia(panelQuery);
    const applyInset = () =>
      rendererRef.current?.setViewInset(wide.matches && panelOpen.current ? (panelInset ?? 0) : 0, wide.matches ? (leftInset ?? 0) : 0);
    const onPanel = (e: Event) => {
      panelOpen.current = (e as CustomEvent<{ open: boolean }>).detail?.open !== false;
      applyInset();
    };
    wide.addEventListener("change", applyInset);
    window.addEventListener(PANEL_TOGGLED, onPanel);

    const start = async () => {
      if (!webglAvailable()) {
        setPhase("unavailable");
        return;
      }
      setPhase("loading");
      await new Promise<void>((resolve) => {
        const ric = (window as Window & { requestIdleCallback?: (cb: () => void, o?: { timeout: number }) => number }).requestIdleCallback;
        if (ric) ric(() => resolve(), { timeout: 800 });
        else setTimeout(resolve, 0);
      });
      if (disposed) return;
      try {
        const { createThreeSkyRenderer } = await import("@/sky/three/three-sky-renderer");
        if (disposed) return;
        const renderer = createThreeSkyRenderer(host, {
          tier: tierNow(),
          labels: {
            cameFrom,
            more: (type, count) => labelRef.current(type, count),
            centre: labelCentre,
            joins: joinsWord,
            leaves: leavesWord,
          },
        });
        rendererRef.current = renderer;
        renderer.on("select", ({ nodeId }) => travel.current(nodeId));
        renderer.on("hover", ({ target }) => setHoverEdge(target?.kind === "edge" ? { id: target.id, x: target.x, y: target.y } : null));
        renderer.on("focusChange", ({ nodeId }) => setFocused(nodeId));
        renderer.setGraph(drawnRef.current, layout);
        if (cardFocus.current) renderer.focus(cardFocus.current);
        applyInset();
        setTier(tierNow());
        setPhase("ready");
      } catch {
        setPhase("unavailable");
      }
    };
    void start();
    const onMotion = () => {
      rendererRef.current?.setTier(tierNow());
      setTier(tierNow());
    };
    mq.addEventListener("change", onMotion);
    return () => {
      disposed = true;
      mq.removeEventListener("change", onMotion);
      wide.removeEventListener("change", applyInset);
      window.removeEventListener(PANEL_TOGGLED, onPanel);

      rendererRef.current?.dispose();
      rendererRef.current = null;
    };
  }, [graph, layout, cameFrom, joinsWord, leavesWord, narrow, labelCentre, panelInset, leftInset]);

  // Personal links arrive after the page (they need the visitor's session): redraw without re-creating the renderer or the layout.
  useEffect(() => {
    if (layout && rendererRef.current && drawn !== graph) rendererRef.current.setGraph(drawn, layout);
  }, [drawn, graph, layout]);

  function move(next: string | null) {
    rendererRef.current?.focus(next);
    if (!rendererRef.current) setFocused(next);
  }

  function onKeyDown(e: React.KeyboardEvent<HTMLDivElement>) {
    if (order.length === 0) return;
    const i = focused ? order.indexOf(focused) : -1;
    switch (e.key) {
      case "ArrowRight":
      case "ArrowDown":
        move(order[(i + 1) % order.length] ?? null);
        break;
      case "ArrowLeft":
      case "ArrowUp":
        move(order[(i - 1 + order.length) % order.length] ?? null);
        break;
      case "Home":
        move(order[0] ?? null);
        break;
      case "End":
        move(order[order.length - 1] ?? null);
        break;
      case "Enter":
        if (focused) doTravel(focused);
        break;
      case "Escape":
        move(null);
        hostRef.current?.blur();
        break;
      default:
        return;
    }
    e.preventDefault();
  }

  const focusedNode = focused ? nodeById.get(focused) : undefined;
  const announce = !focusedNode
    ? ""
    : focusedNode.id === graph.centre
      ? t("focusCentre", { name: focusedNode.label })
      : focusedNode.cluster
        ? t("focusCluster", { label: clusterLabel(focusedNode.cluster.relationType, focusedNode.cluster.hiddenCount) })
        : t("focusNode", {
            name: focusedNode.label,
            relation:
              focusedNode.role === "previous"
                ? cameFrom.toLowerCase()
                : tr(`type.${knownType(primaryTypeOf(graph, focusedNode.id) ?? "other")}`),
          });

  const edge = hoverEdge ? edgeById.get(hoverEdge.id) : undefined;
  const words = { present: tp("present"), unknown: tp("unknown") };

  return (
    <div className="absolute inset-0">
      <div
        ref={hostRef}
        className="sky-host"
        tabIndex={0}
        role="application"
        aria-roledescription="constellation"
        aria-label={label ?? t("label", { name: centreName })}
        aria-describedby="sky-live"
        onKeyDown={onKeyDown}
        onFocus={() => {
          if (!focused && order[0]) move(order[0]);
        }}
        data-testid="sky"
        data-layout-hash={layout?.hash ?? ""}
        data-sky-phase={phase}
        data-sky-tier={tier ?? ""}
        data-focused={focused ?? ""}
      />
      <div id="sky-live" role="status" aria-live="polite" className="sr-only">
        {announce}
      </div>
      {phase === "unavailable" ? (
        <p className="absolute bottom-24 left-1/2 max-w-md -translate-x-1/2 rounded-card glass px-4 py-3 text-center text-small text-text-secondary">
          {t("unavailable")}
        </p>
      ) : phase !== "ready" ? (
        <p className="pointer-events-none absolute bottom-24 left-1/2 -translate-x-1/2 text-caption text-text-muted" aria-hidden="true">
          {t("loading")}
        </p>
      ) : null}
      {edge && hoverEdge ? (
        <div
          role="tooltip"
          className="pointer-events-none absolute z-10 w-64 rounded-card glass bg-sky-900/80 p-3 text-small shadow-[0_8px_32px_rgba(0,0,0,0.45)]"
          style={{ left: Math.max(8, hoverEdge.x + 14), top: Math.max(8, hoverEdge.y + 14) }}
          data-testid="edge-card"
        >
          {edge.personal ? (
            <>
              <p className="font-semibold text-personal-aurora">{t("personalLink")}</p>
              <p className="mt-0.5 text-caption text-text-secondary">
                {nodeById.get(edge.from)?.label} — {nodeById.get(edge.to)?.label}
              </p>
              <p className="mt-2 text-small text-text-primary">{edge.role}</p>
            </>
          ) : (
            <>
              <p className="font-semibold text-text-primary">
                {tr(`type.${knownType(edge.type)}`)}
                {edge.derived ? (
                  <span className="ml-2 rounded-chip border border-glass-border px-1.5 text-caption text-text-secondary">
                    {tr("derived")}
                  </span>
                ) : null}
              </p>
              <p className="mt-0.5 text-caption text-text-secondary">
                {nodeById.get(edge.from)?.label} → {nodeById.get(edge.to)?.label}
              </p>
              <dl className="mt-2 grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-caption">
                {edge.role ? (
                  <>
                    <dt className="text-text-muted">{te("role")}</dt>
                    <dd className="text-text-secondary">{edge.role}</dd>
                  </>
                ) : null}
                <dt className="text-text-muted">{te("period")}</dt>
                <dd className="tabular text-text-secondary">{formatPeriodDetail(locale, edge.period, words) || te("allYears")}</dd>
                <dt className="text-text-muted">{te("source")}</dt>
                <dd className="text-text-secondary">
                  {sourceName(edge.source) ?? tr("derivedFrom")} · {licence(edge.license)?.label ?? tr("termsOfUse")}
                </dd>
                <dt className="text-text-muted">{te("confidence")}</dt>
                <dd className="text-text-secondary">
                  <Dots value={edge.confidence} /> {tr(`confidence.${confidenceDisplay(edge.confidence).level}`)}
                </dd>
              </dl>
            </>
          )}
        </div>
      ) : null}
    </div>
  );
}
