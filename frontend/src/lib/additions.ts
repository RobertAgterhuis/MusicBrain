// D-56: setup may be finished while Wikimedia and Discogs are still imported for the first time. The API names those sources
// (GET /api/v1/catalog/additions, rule data-additions-v1: names only); the browser asks through the BFF route /api/additions. This module
// is what the notice and the "still being added" texts share: the guard for the answer, and one store per page, so a page with a notice and
// an About tab still asks once.
import { refreshWhileVisible } from "@/lib/admin-ops";

/** The sources a visitor can be told about, in the order the chain imports them. MusicBrainz is never pending in a finished setup. */
export const ADDITION_SOURCES = ["wikimedia", "discogs"] as const;
export type AdditionSource = (typeof ADDITION_SOURCES)[number];

/** The sources of an answer this version can put into words, once each, in chain order; anything else (an error body included) is none. */
export function parseAdditions(body: unknown): AdditionSource[] {
  if (typeof body !== "object" || body === null) return [];
  const sources = (body as { sources?: unknown }).sources;
  if (!Array.isArray(sources)) return [];
  return ADDITION_SOURCES.filter((s) => sources.includes(s));
}

/** How often a page asks again while something is pending. Nothing pending: it never asks again (a reload does). */
export const ADDITIONS_POLL_MS = 60_000;

export interface AdditionsStore {
  get(): AdditionSource[];
  subscribe(listener: () => void): () => void;
}

const NONE: AdditionSource[] = [];

/**
 * The pending sources of this page: asked once when the first listener arrives, then every minute while the tab is visible and something
 * is pending. A first answer that fails shows nothing (never an error to a visitor); a later one that fails keeps what was known, so one
 * missed poll does not end the notice. When nothing is pending any more the asking stops.
 */
export function additionsStore(doc: EventTarget & { readonly hidden: boolean }): AdditionsStore {
  let sources = NONE;
  let started = false;
  let stopPolling: (() => void) | null = null;
  const listeners = new Set<() => void>();

  const set = (next: AdditionSource[]) => {
    if (next.length === sources.length && next.every((s, i) => s === sources[i])) return;
    sources = next.length === 0 ? NONE : next;
    for (const listener of listeners) listener();
  };

  const load = async () => {
    let next: AdditionSource[] | null = null;
    try {
      const response = await fetch("/api/additions", { cache: "no-store" });
      next = response.ok ? parseAdditions(await response.json()) : null;
    } catch {
      next = null;
    }
    if (next !== null) set(next);
    const pending = (next ?? sources).length > 0;
    if (pending && !stopPolling) stopPolling = refreshWhileVisible(doc, () => void load(), ADDITIONS_POLL_MS);
    if (!pending && stopPolling) {
      stopPolling();
      stopPolling = null;
    }
  };

  return {
    get: () => sources,
    subscribe(listener) {
      listeners.add(listener);
      if (!started) {
        started = true;
        void load();
      }
      return () => {
        listeners.delete(listener);
      };
    },
  };
}
