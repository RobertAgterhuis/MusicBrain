"use client";

// Design 01 (D-47): the landing's living sky — twinkling dust, faint constellation lines and the named stars of well-known artists,
// drifting gently with the pointer. A plain 2D canvas started after the page is idle, so the LCP stays the title (no WebGL here).
// Reduced motion: one still frame. The names are links (mouse users can travel from a star); they are left out of the tab order and
// hidden from assistive tech because the search right below is the way in, and twelve extra stops would only be noise.
import { useEffect, useRef, useState } from "react";
import { Link } from "@/i18n/navigation";
import { genreColour } from "@/lib/genre";
import { LANDING_LINES, LANDING_STARS } from "@/lib/landing-stars";
import { prng } from "@/sky/prng";
import { artistHref } from "@/state/url-state";

const DUST = 260;
const DRIFT_PX = 14;

/** `names={false}`: the same sky without the artists' names and links — for the first-run setup, where there is no catalogue to travel yet. */
export function LandingSky({ names = true }: { names?: boolean } = {}) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const [offset, setOffset] = useState({ x: 0, y: 0 });
  const [ready, setReady] = useState(false);

  useEffect(() => {
    const canvas = canvasRef.current;
    const ctx = canvas?.getContext("2d");
    if (!canvas || !ctx) return;
    const still = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const rnd = prng(19_791_985);
    const dust = Array.from({ length: DUST }, () => ({
      x: rnd(),
      y: rnd(),
      r: 0.3 + rnd() * 1.1,
      phase: rnd() * Math.PI * 2,
      speed: 0.4 + rnd() * 1.2,
      depth: 0.3 + rnd() * 0.7,
    }));
    let w = 0;
    let h = 0;
    let frame = 0;
    let target = { x: 0, y: 0 };
    let drift = { x: 0, y: 0 };

    const resize = () => {
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      w = canvas.clientWidth;
      h = canvas.clientHeight;
      canvas.width = Math.round(w * dpr);
      canvas.height = Math.round(h * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    };

    const draw = (t: number) => {
      ctx.clearRect(0, 0, w, h);
      for (const d of dust) {
        const a = still ? 0.55 : 0.35 + 0.35 * Math.sin(d.phase + (t / 1000) * d.speed);
        ctx.fillStyle = `rgba(255,255,255,${(a * d.depth).toFixed(3)})`;
        ctx.beginPath();
        ctx.arc(d.x * w + drift.x * d.depth, d.y * h + drift.y * d.depth, d.r, 0, Math.PI * 2);
        ctx.fill();
      }
      ctx.lineWidth = 1;
      for (const [i, j] of LANDING_LINES) {
        const a = LANDING_STARS[i]!;
        const b = LANDING_STARS[j]!;
        ctx.strokeStyle = "rgba(170,180,255,0.10)";
        ctx.beginPath();
        ctx.moveTo((a.x / 100) * w + drift.x, (a.y / 100) * h + drift.y);
        ctx.lineTo((b.x / 100) * w + drift.x, (b.y / 100) * h + drift.y);
        ctx.stroke();
      }
      // Two long lines across the sky, as in the design.
      ctx.strokeStyle = "rgba(170,180,255,0.07)";
      ctx.beginPath();
      ctx.moveTo(w * 0.02, h * 0.62 + drift.y);
      ctx.lineTo(w * 0.4, h * 0.22 + drift.y);
      ctx.moveTo(w * 0.88 + drift.x, 0);
      ctx.lineTo(w * 0.8 + drift.x, h * 0.8);
      ctx.stroke();
      for (const [k, s] of LANDING_STARS.entries()) {
        const x = (s.x / 100) * w + drift.x;
        const y = (s.y / 100) * h + drift.y;
        const tw = still ? 1 : 0.8 + 0.2 * Math.sin(t / 700 + k * 1.7);
        const r = (2 + s.mag * 3.5) * tw;
        const colour = genreColour(s.genreFamily);
        const glow = ctx.createRadialGradient(x, y, 0, x, y, r * 6);
        glow.addColorStop(0, `${colour}cc`);
        glow.addColorStop(1, `${colour}00`);
        ctx.fillStyle = glow;
        ctx.beginPath();
        ctx.arc(x, y, r * 6, 0, Math.PI * 2);
        ctx.fill();
        // Diffraction spikes on the brighter stars.
        if (s.mag > 0.6) {
          ctx.strokeStyle = `${colour}88`;
          ctx.beginPath();
          ctx.moveTo(x - r * 7, y);
          ctx.lineTo(x + r * 7, y);
          ctx.moveTo(x, y - r * 7);
          ctx.lineTo(x, y + r * 7);
          ctx.stroke();
        }
        ctx.fillStyle = "#fff";
        ctx.beginPath();
        ctx.arc(x, y, r * 0.45, 0, Math.PI * 2);
        ctx.fill();
      }
    };

    const loop = (t: number) => {
      drift = { x: drift.x + (target.x - drift.x) * 0.04, y: drift.y + (target.y - drift.y) * 0.04 };
      setOffset((o) => (Math.abs(o.x - drift.x) > 0.3 || Math.abs(o.y - drift.y) > 0.3 ? { ...drift } : o));
      draw(t);
      frame = requestAnimationFrame(loop);
    };

    const onPointer = (e: PointerEvent) => {
      target = { x: (e.clientX / window.innerWidth - 0.5) * -2 * DRIFT_PX, y: (e.clientY / window.innerHeight - 0.5) * -2 * DRIFT_PX };
    };

    const start = () => {
      resize();
      setReady(true);
      if (still) draw(0);
      else frame = requestAnimationFrame(loop);
    };
    const ric = (window as Window & { requestIdleCallback?: (cb: () => void, o?: { timeout: number }) => number }).requestIdleCallback;
    const idle = ric ? ric(start, { timeout: 600 }) : window.setTimeout(start, 0);
    const ro = new ResizeObserver(() => {
      resize();
      if (still) draw(0);
    });
    ro.observe(canvas);
    if (!still) window.addEventListener("pointermove", onPointer, { passive: true });
    return () => {
      cancelAnimationFrame(frame);
      if (!ric) window.clearTimeout(idle);
      ro.disconnect();
      window.removeEventListener("pointermove", onPointer);
    };
  }, []);

  return (
    <div className="pointer-events-none absolute inset-0 overflow-hidden" data-testid="landing-sky" data-ready={ready}>
      <canvas
        ref={canvasRef}
        aria-hidden="true"
        className={`h-full w-full transition-opacity duration-1000 ${ready ? "opacity-100" : "opacity-0"}`}
      />
      <div aria-hidden="true" className="max-md:hidden">
        {(names ? LANDING_STARS : []).map((s) => (
          <Link
            key={s.mbid}
            href={artistHref(s.mbid)}
            tabIndex={-1}
            className={`pointer-events-auto absolute -translate-y-1/2 pl-3 text-small text-text-secondary transition-opacity duration-1000 hover:text-text-primary ${
              ready ? (s.mag > 0.6 ? "opacity-90" : "opacity-50") : "opacity-0"
            }`}
            style={{ left: `calc(${s.x}% + ${offset.x + 4}px)`, top: `calc(${s.y}% + ${offset.y}px)` }}
          >
            {s.name}
          </Link>
        ))}
      </div>
    </div>
  );
}
