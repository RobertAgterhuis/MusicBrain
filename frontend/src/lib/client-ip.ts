// NFR-05 and D-52: which client address the API should see (per-IP rate limit; the setup check, rule setup-access-v2). The API trusts
// X-Forwarded-For only from the web container and takes exactly one entry (ForwardLimit = 1), so the web tier must send a single address it
// can vouch for — never the caller's own header, which the caller can fill with anything to pick a fresh rate-limit partition per request or
// to pretend to be local.
//
// SONSTELLATION_TRUSTED_PROXY_HOPS = the number of reverse proxies in front of Next.js that each append the peer they saw (default 0).
// n → the n-th entry from the right is the address the outermost trusted proxy saw; everything left of it is caller-supplied and ignored.
// 0 → no proxy: the caller is the TCP peer. Route handlers cannot see the socket, so the production server (scripts/peer-server.cjs) stamps
//     every request with `x-sonstellation-peer: <per-process token> <peer address>` after removing any copy the caller sent; only a stamp
//     carrying this process's token counts. `npm run dev` and `npm start` get the same stamp from scripts/next-with-peer.cjs. A server
//     started without either (a bare `next dev`) has no token: nothing is vouched for, the API's rate limit sees only the web tier's own
//     address (one shared partition), and the first-run setup answers nobody — the web tier cannot know who connected, and `next dev`
//     listens on every interface.
//     The same stamp marks a request that arrived with a forwarding header (`x-sonstellation-forwarded: <token>`, rule setup-access-v3):
//     Next.js adds x-forwarded-* headers of its own before a route handler runs, so the handler cannot tell them from the caller's.
// Production refuses to start unless the hop count is set explicitly (assertProxyConfig), so "0" is always a conscious choice.
import { timingSafeEqual } from "node:crypto";
import { isIP } from "node:net";
import { trustedProxyHops } from "@/lib/proxy-config";

export const PEER_HEADER = "x-sonstellation-peer";

type HeaderSource = { get(name: string): string | null };

/** The client address determined by the trusted proxy chain, or null when there is none or it is not a plain IP. */
export function trustedClientIp(xff: string | null, hops: number = trustedProxyHops()): string | null {
  if (hops <= 0 || !xff || xff.length > 512) return null;
  const entries = xff.split(",").map((e) => e.trim());
  if (entries.length < hops) return null;
  const candidate = entries[entries.length - hops];
  return candidate !== undefined && isIP(candidate) ? candidate : null;
}

/** The peer address from this process's own stamp, or null when there is no stamp, no token, a foreign token or no plain IP. */
export function stampedPeer(stamp: string | null, token: string | undefined = process.env.SONSTELLATION_PEER_TOKEN): string | null {
  if (!token || token.length < 32 || !stamp || stamp.length > 200) return null;
  const space = stamp.indexOf(" ");
  if (space <= 0) return null;
  const given = Buffer.from(stamp.slice(0, space));
  const expected = Buffer.from(token);
  if (given.length !== expected.length || !timingSafeEqual(given, expected)) return null;
  const address = stamp.slice(space + 1);
  return isIP(address) ? address : null;
}

export const FORWARDED_MARK_HEADER = "x-sonstellation-forwarded";

/** Whether this process's stamp can be read at all (the server was started through peer-server.cjs or next-with-peer.cjs). */
export function hasPeerStamp(token: string | undefined = process.env.SONSTELLATION_PEER_TOKEN): boolean {
  return token !== undefined && token.length >= 32;
}

/**
 * Whether the request arrived with a header a proxy, tunnel or CDN adds (rule setup-access-v3), by this process's own mark. Without a
 * token nothing can be told, which counts as forwarded.
 */
export function isForwardedRequest(headers: HeaderSource, token: string | undefined = process.env.SONSTELLATION_PEER_TOKEN): boolean {
  if (!hasPeerStamp(token)) return true;
  const mark = headers.get(FORWARDED_MARK_HEADER);
  if (!mark) return false;
  const given = Buffer.from(mark);
  const expected = Buffer.from(token as string);
  return given.length === expected.length && timingSafeEqual(given, expected);
}

/** The client address the web tier vouches for: from the trusted proxy chain when there is one, else from its own peer stamp. */
export function clientIp(headers: HeaderSource, hops: number = trustedProxyHops()): string | null {
  return hops > 0 ? trustedClientIp(headers.get("x-forwarded-for"), hops) : stampedPeer(headers.get(PEER_HEADER));
}

/** Header for an upstream API call carrying the vouched-for client address, or nothing. */
export function clientIpHeader(headers: HeaderSource): Record<string, string> {
  const ip = clientIp(headers);
  return ip ? { "X-Forwarded-For": ip } : {};
}
