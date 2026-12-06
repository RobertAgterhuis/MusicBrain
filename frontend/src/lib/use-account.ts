"use client";
// FR-090: who is signed in, asked once per page load from GET /api/account and shared by every component that needs it (account menu,
// "Add to map", note editors), so a page with many note editors still makes one request. null until the answer is there.
import { useEffect, useState } from "react";
import { isAccountStatus, type AccountStatus } from "@/lib/auth/account";

let pending: Promise<AccountStatus> | null = null;

function fetchAccount(): Promise<AccountStatus> {
  pending ??= fetch("/api/account", { cache: "no-store" })
    .then((r) => (r.ok ? r.json() : null))
    .then((body: unknown) => (isAccountStatus(body) ? body : { signedIn: false as const }))
    .catch(() => ({ signedIn: false as const }));
  return pending;
}

/** Forget the cached answer (tests, or after signing in or out without a full page load). */
export function resetAccountCache(): void {
  pending = null;
}

export function useAccount(): AccountStatus | null {
  const [status, setStatus] = useState<AccountStatus | null>(null);
  useEffect(() => {
    let live = true;
    void fetchAccount().then((s) => {
      if (live) setStatus(s);
    });
    return () => {
      live = false;
    };
  }, []);
  return status;
}
