"use client";
// Slices 4.3 and 4.4: while a job chain is unfinished the admin page re-renders on the server every five seconds (no client-side fetching;
// the API stays the one source). One instance per page, placed by the page itself — two cards each with their own loop asked twice — and
// nothing is asked while the tab is hidden (review L5).
import { useEffect } from "react";
import { useRouter } from "next/navigation";
import { refreshWhileVisible } from "@/lib/admin-ops";

export const REFRESH_MS = 5000;

export function AutoRefresh({ active }: { active: boolean }) {
  const router = useRouter();
  useEffect(() => {
    if (!active) return;
    return refreshWhileVisible(document, () => router.refresh(), REFRESH_MS);
  }, [active, router]);
  return null;
}
