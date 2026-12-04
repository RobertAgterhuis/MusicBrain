// SONSTELLATION_TRUSTED_PROXY_HOPS parsing and the production start check (NFR-05; see client-ip.ts). No Node-only imports: this module
// is also loaded by the edge instrumentation hook.

const MAX_HOPS = 5;

export function trustedProxyHops(raw: string | undefined = process.env.SONSTELLATION_TRUSTED_PROXY_HOPS): number {
  if (!raw || !/^\d$/.test(raw)) return 0;
  return Math.min(Number(raw), MAX_HOPS);
}

/** Fails server start in production when SONSTELLATION_TRUSTED_PROXY_HOPS is missing or malformed (NFR-05: no silent shared partition). */
export function assertProxyConfig(env: Record<string, string | undefined> = process.env): void {
  if (env.NODE_ENV !== "production") return;
  const raw = env.SONSTELLATION_TRUSTED_PROXY_HOPS;
  if (raw === undefined || !/^\d$/.test(raw)) {
    throw new Error(
      "SONSTELLATION_TRUSTED_PROXY_HOPS must be set to the number of trusted reverse proxies (0-5) in production; see .env.example.",
    );
  }
}
