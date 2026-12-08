// FR-052 / AI-07: shared narration helpers — the BFF's query check and the browser's reader for the server-sent events. Pure functions,
// no React, so they are unit-tested on their own.
import { normaliseMbid, PATH_TYPES } from "@/state/url-state";

/** The query the API narrates, rebuilt from validated parts only (never the raw search string); a string is the reason it was refused. */
export function narrationQuery(params: URLSearchParams): URLSearchParams | string {
  const from = normaliseMbid(params.get("from") ?? "");
  const to = normaliseMbid(params.get("to") ?? "");
  if (!from || !to) return "from and to must be MusicBrainz ids (UUID).";
  if (from === to) return "Choose two different artists.";
  const raw = params.get("types");
  const types = raw ? raw.split(",") : [];
  if (
    types.length > PATH_TYPES.length ||
    new Set(types).size !== types.length ||
    types.some((t) => !(PATH_TYPES as readonly string[]).includes(t))
  ) {
    return "types must be relation types the route may travel over.";
  }

  const writers = params.get("writerCredits");
  if (writers !== null && writers !== "true" && writers !== "false") return "writerCredits must be true or false.";

  const query = new URLSearchParams({ from, to });
  if (types.length > 0) query.set("types", types.join(","));
  if (writers === "true") query.set("writerCredits", "true");
  return query;
}

/**
 * A narration costs money, so only this site's own pages may start one: browsers mark a request from another site (an image tag, a link, a
 * script elsewhere) with Sec-Fetch-Site. A request without the header (an old browser, curl) is allowed; it is charged to its own bucket.
 */
export function isSameSiteRequest(headers: Headers): boolean {
  const site = headers.get("sec-fetch-site");
  return site === null || site === "same-origin" || site === "none";
}

export type NarrationSegment = {
  hopIndex: number | null;
  text: string;
  evidenceRelationIds: string[];
};

/** contracts/narration-schema.json, streamEvent. */
export type NarrationEvent =
  | {
      type: "start";
      narrationId: string;
      model: string;
      promptVersion: string;
      dataVersion: string;
      cached: boolean;
      /** FR-111: the story used the visitor's own notes or link labels (with their consent); it is kept for them only. */
      personalDataIncluded?: boolean;
    }
  | { type: "segment"; index: number; segment: NarrationSegment }
  | { type: "end"; segmentsEmitted: number; segmentsDropped: number; evidenceCoverage?: number }
  | { type: "error"; code: NarrationErrorCode; detail?: string };

export const NARRATION_ERROR_CODES = [
  "quota_exceeded",
  // D-57: a new story runs on the asker's own key and their own monthly cap; there is no key or budget of the installation.
  "sign_in_required",
  "no_key",
  "key_other_endpoint",
  "key_refused",
  "cap_reached",
  "price_unknown",
  "provider_unavailable",
  "validation_failed",
  "path_not_found",
] as const;
export type NarrationErrorCode = (typeof NARRATION_ERROR_CODES)[number];

const MAX_BUFFER = 64 * 1024;

/**
 * Incremental SSE reader: feed decoded text as it arrives; complete events come back, the unfinished tail stays buffered. Only `data:`
 * lines are read (the API repeats the event name as "type"). Anything that is not a known, well-formed event is skipped — the text is
 * shown as text, never as markup, so a malformed event can at worst be missing.
 */
export class SseReader {
  private buffer = "";

  feed(chunk: string): NarrationEvent[] {
    this.buffer += chunk.replace(/\r\n?/g, "\n");
    if (this.buffer.length > MAX_BUFFER) throw new Error("Narration stream event too large.");
    const events: NarrationEvent[] = [];
    let end: number;
    while ((end = this.buffer.indexOf("\n\n")) >= 0) {
      const block = this.buffer.slice(0, end);
      this.buffer = this.buffer.slice(end + 2);
      const data = block
        .split("\n")
        .filter((l) => l.startsWith("data:"))
        .map((l) => l.slice(5).replace(/^ /, ""))
        .join("\n");
      const event = parseEvent(data);
      if (event) events.push(event);
    }

    return events;
  }
}

export function parseEvent(data: string): NarrationEvent | null {
  let value: unknown;
  try {
    value = JSON.parse(data);
  } catch {
    return null;
  }

  if (typeof value !== "object" || value === null) return null;
  const e = value as Record<string, unknown>;
  switch (e.type) {
    case "start":
      return typeof e.narrationId === "string" &&
        typeof e.model === "string" &&
        typeof e.cached === "boolean" &&
        (e.personalDataIncluded === undefined || typeof e.personalDataIncluded === "boolean")
        ? (e as NarrationEvent)
        : null;
    case "segment": {
      const s = e.segment as Record<string, unknown> | undefined;
      const ok =
        typeof e.index === "number" &&
        s !== undefined &&
        typeof s.text === "string" &&
        (s.hopIndex === null || typeof s.hopIndex === "number") &&
        Array.isArray(s.evidenceRelationIds) &&
        s.evidenceRelationIds.every((id) => typeof id === "string");
      return ok ? (e as NarrationEvent) : null;
    }
    case "end":
      return typeof e.segmentsEmitted === "number" && typeof e.segmentsDropped === "number" ? (e as NarrationEvent) : null;
    case "error":
      return (NARRATION_ERROR_CODES as readonly unknown[]).includes(e.code) ? (e as NarrationEvent) : null;
    default:
      return null;
  }
}
