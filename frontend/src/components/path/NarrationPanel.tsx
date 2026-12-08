"use client";

// FR-052 / AI-07: the story of the route, told by a language model and grounded in the steps below. Nothing is called until the visitor
// asks (every new narration costs the asker money: it runs on their own key, D-57; a story told before is shown to anyone). fetch() streaming rather than EventSource: EventSource reconnects by itself after the
// stream ends, which would narrate — and pay — again. Text is rendered as text only; each part links to the steps it rests on.
import { useEffect, useRef, useState } from "react";
import { useTranslations } from "next-intl";
import { SseReader, type NarrationErrorCode, type NarrationSegment } from "@/lib/narration";
import { isOwnKeyCode, ownKeyHref } from "@/lib/own-ai";

type Step = { relationId: string; index: number };

type State =
  | { phase: "idle" }
  | { phase: "streaming"; segments: NarrationSegment[]; cached: boolean | null; firstMs: number | null }
  | {
      phase: "done";
      segments: NarrationSegment[];
      cached: boolean;
      dropped: number;
      firstMs: number | null;
      model: string | null;
    }
  | { phase: "failed"; segments: NarrationSegment[]; code: NarrationErrorCode | "network"; firstMs: number | null };

export function NarrationPanel({ query, steps, locale }: { query: string; steps: readonly Step[]; locale: string }) {
  const t = useTranslations("path.narration");
  const tc = useTranslations("consent");
  const [state, setState] = useState<State>({ phase: "idle" });
  const [personal, setPersonal] = useState(false);
  const abort = useRef<AbortController | null>(null);
  const stepOf = new Map(steps.map((s) => [s.relationId.toLowerCase(), s.index]));

  // Leaving the page (or a new route) stops the stream; the server then stops the model and settles its cost.
  useEffect(() => () => abort.current?.abort(), [query]);

  async function narrate() {
    abort.current?.abort();
    const controller = new AbortController();
    abort.current = controller;
    const started = performance.now();
    let segments: NarrationSegment[] = [];
    let cached: boolean | null = null;
    let model: string | null = null;
    let firstMs: number | null = null;
    setPersonal(false);
    setState({ phase: "streaming", segments, cached, firstMs });
    try {
      const response = await fetch(`/api/narration/path?${query}`, { signal: controller.signal, headers: { Accept: "text/event-stream" } });
      if (!response.ok || !response.body) {
        setState({ phase: "failed", segments, code: response.status === 404 ? "path_not_found" : "network", firstMs });
        return;
      }

      const reader = new SseReader();
      const decoder = new TextDecoder();
      const body = response.body.getReader();
      for (;;) {
        const { done, value } = await body.read();
        if (done) break;
        for (const event of reader.feed(decoder.decode(value, { stream: true }))) {
          if (event.type === "start") {
            cached = event.cached;
            model = event.model;
            setPersonal(event.personalDataIncluded === true);
          } else if (event.type === "segment") {
            firstMs ??= Math.round(performance.now() - started);
            segments = [...segments, event.segment];
          } else if (event.type === "end") {
            setState({ phase: "done", segments, cached: cached ?? false, dropped: event.segmentsDropped, firstMs, model });
            return;
          } else {
            setState({ phase: "failed", segments, code: event.code, firstMs });
            return;
          }

          setState({ phase: "streaming", segments, cached, firstMs });
        }
      }

      setState({ phase: "failed", segments, code: "network", firstMs });
    } catch (error) {
      if ((error as Error).name === "AbortError") return;
      setState({ phase: "failed", segments, code: "network", firstMs });
    }
  }

  function stop() {
    abort.current?.abort();
    setState((s) => (s.phase === "streaming" ? { phase: "failed", segments: s.segments, code: "network", firstMs: s.firstMs } : s));
  }

  const segments = state.phase === "idle" ? [] : state.segments;
  const streaming = state.phase === "streaming";

  return (
    <section
      aria-labelledby="narration-title"
      className="mt-8 max-w-3xl rounded-panel glass p-5"
      data-testid="narration"
      data-phase={state.phase}
      data-first-segment-ms={state.phase === "idle" ? undefined : (state.firstMs ?? undefined)}
    >
      <div className="flex flex-wrap items-baseline justify-between gap-3">
        <h2 id="narration-title" className="eyebrow text-text-muted">
          {t("title")}
        </h2>
        {state.phase !== "idle" && personal ? (
          <span
            className="rounded-chip border border-glass-border px-1.5 text-caption text-text-secondary"
            data-testid="narration-personal"
          >
            {t("personal")}
          </span>
        ) : null}
        {state.phase === "done" && state.cached ? (
          <span className="rounded-chip border border-glass-border px-1.5 text-caption text-text-muted" data-testid="narration-cached">
            {t("cached")}
          </span>
        ) : null}
      </div>
      <p className="mt-1 text-caption text-text-muted">
        {t("disclaimer")}{" "}
        <a className="underline hover:text-text-primary" href={`/${locale}/me/ai`} data-testid="narration-consent-link">
          {tc("title")}
        </a>
      </p>

      {state.phase === "idle" ? (
        <button
          type="button"
          onClick={narrate}
          className="mt-4 rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950"
          data-testid="narrate"
        >
          {t("start")}
        </button>
      ) : null}

      <div aria-live="polite" aria-busy={streaming} className="mt-4">
        {segments.length > 0 ? (
          <ol className="flex flex-col gap-3" data-testid="narration-segments">
            {segments.map((s, i) => {
              const cited = [...new Set(s.evidenceRelationIds.map((id) => stepOf.get(id.toLowerCase())).filter((n) => n !== undefined))];
              return (
                <li key={i} className="text-body text-text-primary">
                  <p>{s.text}</p>
                  {cited.length > 0 ? (
                    <p className="mt-1 text-caption text-text-muted">
                      {t("basedOn")}{" "}
                      {cited.map((n, j) => (
                        <span key={n}>
                          {j > 0 ? ", " : null}
                          <a href={`#step-${n + 1}`} className="underline underline-offset-2 hover:text-text-primary">
                            {t("step", { index: n + 1 })}
                          </a>
                        </span>
                      ))}
                    </p>
                  ) : null}
                </li>
              );
            })}
          </ol>
        ) : null}
        {streaming ? (
          <p className="mt-3 flex items-center gap-3 text-small text-text-secondary" data-testid="narration-busy">
            {t(segments.length === 0 ? "thinking" : "writing")}
            <button type="button" onClick={stop} className="rounded-pill glass px-3 py-1 text-caption">
              {t("stop")}
            </button>
          </p>
        ) : null}
        {state.phase === "done" ? (
          <p className="mt-3 text-caption text-text-muted" data-testid="narration-end">
            {state.dropped > 0 ? t("dropped", { count: state.dropped }) : t("allGrounded")}
            {state.model ? ` · ${t("model", { model: state.model })}` : null}
          </p>
        ) : null}
        {state.phase === "failed" ? (
          <div className="mt-3 flex flex-wrap items-center gap-3" role="status">
            <p className="text-small text-text-secondary" data-testid="narration-error" data-code={state.code}>
              {t(`errors.${state.code}`)}
            </p>
            {state.code === "network" || state.code === "provider_unavailable" ? (
              <button type="button" onClick={narrate} className="rounded-pill glass px-3 py-1 text-caption">
                {t("retry")}
              </button>
            ) : null}
            {/* D-57: nobody else's key is ever used, so the way on is the asker's own key (or signing in), not another try. */}
            {isOwnKeyCode(state.code) ? (
              <a
                className="rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-medium text-sky-950"
                href={ownKeyHref(state.code, locale, `${window.location.pathname}${window.location.search}`)}
                data-testid="narration-own-key"
              >
                {t(`ownKey.${state.code}`)}
              </a>
            ) : null}
          </div>
        ) : null}
      </div>
    </section>
  );
}
