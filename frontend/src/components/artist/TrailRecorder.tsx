"use client";
// FR-091: tells the BFF about this visit once per artist, lens and year; the API turns it into a trail step for a signed-in visitor
// (trail-session-v1) and the BFF drops it for everyone else. Renders nothing; a failure is silent (the trail is a convenience).
import { useEffect } from "react";
import type { Lens } from "@/state/url-state";

export function TrailRecorder({ artist, lens, year }: { artist: string; lens: Lens; year: number | null }) {
  useEffect(() => {
    const controller = new AbortController();
    fetch("/api/me/trail", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ artist, lens, year }),
      cache: "no-store",
      signal: controller.signal,
    }).catch(() => undefined);
    return () => controller.abort();
  }, [artist, lens, year]);
  return null;
}
