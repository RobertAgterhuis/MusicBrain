// NFR-05: which client address the API's per-IP rate limit should see. The API trusts X-Forwarded-For only from the web container and
// takes exactly one entry (ForwardLimit = 1), so the web tier must send a single address it can vouch for — never the caller's own header,
// which the caller can fill with anything to pick a fresh rate-limit partition per request.
//
// SONSTELLATION_TRUSTED_PROXY_HOPS = the number of reverse proxies in front of Next.js that each append the peer they saw (default 0).
// 0 → no trusted proxy: nothing is forwarded and the API counts the web tier as ONE client — fine for a single local user, but in a
//     shared deployment one visitor could exhaust everyone's budget. Production therefore refuses to start unless the value is set
//     explicitly (assertProxyConfig, called at server start), so "0" is always a conscious choice.
// n → the n-th entry from the right is the address the outermost trusted proxy saw; everything left of it is caller-supplied and ignored.
import { isIP } from "node:net";
import { trustedProxyHops } from "@/lib/proxy-config";

/** The client address determined by the trusted proxy chain, or null when there is none or it is not a plain IP. */
export function trustedClientIp(xff: string | null, hops: number = trustedProxyHops()): string | null {
  if (hops <= 0 || !xff || xff.length > 512) return null;
  const entries = xff.split(",").map((e) => e.trim());
  if (entries.length < hops) return null;
  const candidate = entries[entries.length - hops];
  return candidate !== undefined && isIP(candidate) ? candidate : null;
}

/** Header for an upstream API call carrying the vouched-for client address, or nothing. */
export function clientIpHeader(xff: string | null): Record<string, string> {
  const ip = trustedClientIp(xff);
  return ip ? { "X-Forwarded-For": ip } : {};
}
