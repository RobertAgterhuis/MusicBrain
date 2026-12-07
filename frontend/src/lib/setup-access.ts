// D-52 in the web tier (ADR 0018 "Slice 4.2" and "Review of 4.2"): the first-run setup is served only to this computer. The API enforces the
// same rules on every setup endpoint (setup-access-v3, setup-host-v2, setup-origin-v2); the web tier checks them again so a refused visitor
// never reaches the API and sees the right page. No Node-only imports: the proxy loads this module too.

/** Host names (without port) every setup request may carry: a page whose name was rebound to 127.0.0.1 still sends its own name. */
const LOOPBACK_NAMES = new Set(["localhost", "127.0.0.1", "[::1]", "::1"]);

/** The host header's name without port, lower case; null for an empty or malformed header. */
export function hostName(host: string | null): string | null {
  if (!host || host.length > 255) return null;
  const lower = host.toLowerCase();
  if (lower.startsWith("[")) {
    const end = lower.indexOf("]");
    return end > 0 ? lower.slice(0, end + 1) : null;
  }
  const colon = lower.indexOf(":");
  return colon >= 0 ? lower.slice(0, colon) : lower;
}

function isLoopbackName(name: string): boolean {
  return LOOPBACK_NAMES.has(name) || /^127(?:\.\d{1,3}){3}$/.test(name);
}

/**
 * Rule setup-host-v2: a loopback name only. v1 also took the public URL's host — exactly the name a reverse proxy or tunnel on this
 * computer sends, whose remote visitors all connect from loopback.
 */
export function isAllowedSetupHost(host: string | null): boolean {
  const name = hostName(host);
  return name !== null && isLoopbackName(name);
}

/**
 * Headers a proxy, tunnel or CDN adds (rule setup-access-v3; the same list as SetupAccess.ForwardingHeaders in the API and
 * scripts/peer-server.cjs). A setup request that carries one did not come straight from a browser on this computer.
 */
export const FORWARDING_HEADERS: readonly string[] = [
  "x-forwarded-for",
  "forwarded",
  "x-forwarded-host",
  "x-forwarded-proto",
  "x-real-ip",
  "via",
  "cf-connecting-ip",
  "true-client-ip",
];

function parseOrigin(text: string): URL | null {
  try {
    const url = new URL(text);
    return url.pathname === "/" && url.search === "" && url.hash === "" && url.username === "" && url.password === "" ? url : null;
  } catch {
    return null;
  }
}

/**
 * Rule setup-origin-v2 for a request that changes something: the browser must not call it cross-site (Sec-Fetch-Site same-origin or none
 * when present), and an Origin, when present, must be the very origin the request was sent to: http(s), a loopback name, and host and port
 * equal to the Host header. v1 took any loopback origin whatever its port — another program's page on this computer — and the public host.
 */
export function isTrustedSetupOrigin(origin: string | null, secFetchSite: string | null, requestHost: string | null): boolean {
  if (secFetchSite !== null && secFetchSite !== "same-origin" && secFetchSite !== "none") return false;
  if (origin === null) return true;
  if (origin.endsWith("/") || origin.includes("@")) return false;
  const url = parseOrigin(origin);
  if (!url || (url.protocol !== "http:" && url.protocol !== "https:")) return false;
  if (!isLoopbackName(url.hostname.toLowerCase())) return false;
  if (!requestHost) return false;
  // The same scheme in front of the Host header gives its port the same default, so "localhost" and "localhost:80" are one http origin.
  const target = parseOrigin(`${url.protocol}//${requestHost}`);
  return target !== null && target.host === url.host;
}

/** An IPv4 or IPv6 network in CIDR form, parsed once. */
export type Network = { version: 4 | 6; bits: bigint; prefix: number };

function ipv4Bits(text: string): bigint | null {
  const parts = text.split(".");
  if (parts.length !== 4) return null;
  let value = 0n;
  for (const part of parts) {
    if (!/^\d{1,3}$/.test(part) || Number(part) > 255) return null;
    value = (value << 8n) | BigInt(Number(part));
  }
  return value;
}

function ipv6Bits(text: string): bigint | null {
  if (!/^[0-9a-f:.]+$/i.test(text) || text.length > 45) return null;
  let head = text;
  let tail: bigint | null = null;
  const lastColon = text.lastIndexOf(":");
  if (text.includes(".")) {
    tail = ipv4Bits(text.slice(lastColon + 1));
    if (tail === null) return null;
    head = `${text.slice(0, lastColon + 1)}0:0`;
  }
  const halves = head.split("::");
  if (halves.length > 2) return null;
  const left = halves[0] ? halves[0].split(":") : [];
  const right = halves.length === 2 && halves[1] ? halves[1].split(":") : [];
  const missing = 8 - left.length - right.length;
  if ((halves.length === 1 && missing !== 0) || (halves.length === 2 && missing < 1)) return null;
  const groups = [...left, ...Array<string>(halves.length === 2 ? missing : 0).fill("0"), ...right];
  let value = 0n;
  for (const group of groups) {
    if (!/^[0-9a-f]{1,4}$/i.test(group)) return null;
    value = (value << 16n) | BigInt(parseInt(group, 16));
  }
  if (tail !== null) value = (value & ~0xffffffffn) | tail;
  return value;
}

/** The address as bits, IPv4-mapped IPv6 (::ffff:a.b.c.d, how Node reports IPv4 peers on a dual-stack socket) folded to IPv4. */
export function parseAddress(text: string): { version: 4 | 6; bits: bigint } | null {
  const v4 = ipv4Bits(text);
  if (v4 !== null) return { version: 4, bits: v4 };
  const v6 = ipv6Bits(text);
  if (v6 === null) return null;
  if (v6 >> 32n === 0xffffn) return { version: 4, bits: v6 & 0xffffffffn };
  return { version: 6, bits: v6 };
}

export function parseNetwork(cidr: string): Network | null {
  const [address, prefixText, extra] = cidr.trim().split("/");
  if (extra !== undefined || address === undefined || prefixText === undefined || !/^\d{1,3}$/.test(prefixText)) return null;
  const parsed = parseAddress(address);
  const prefix = Number(prefixText);
  if (!parsed || prefix > (parsed.version === 4 ? 32 : 128)) return null;
  return { version: parsed.version, bits: parsed.bits, prefix };
}

/** SONSTELLATION_SETUP_LOCAL_NETWORKS: comma-separated CIDR networks counted as local besides loopback. A malformed entry fails loudly. */
export function localNetworks(raw: string | undefined = process.env.SONSTELLATION_SETUP_LOCAL_NETWORKS): Network[] {
  if (!raw) return [];
  return raw
    .split(",")
    .filter((entry) => entry.trim() !== "")
    .map((entry) => {
      const network = parseNetwork(entry);
      if (!network)
        throw new Error(`SONSTELLATION_SETUP_LOCAL_NETWORKS holds '${entry}', which is not a CIDR network such as 172.30.0.1/32.`);
      return network;
    });
}

function contains(network: Network, address: { version: 4 | 6; bits: bigint }): boolean {
  if (network.version !== address.version) return false;
  const width = network.version === 4 ? 32n : 128n;
  const shift = width - BigInt(network.prefix);
  return network.bits >> shift === address.bits >> shift;
}

function isLoopback(parsed: { version: 4 | 6; bits: bigint }): boolean {
  return parsed.version === 4 ? parsed.bits >> 24n === 127n : parsed.bits === 1n;
}

/**
 * How the web port is published (SONSTELLATION_BIND_ADDRESS): "direct" — not declared (next dev, next start: the client address is the real
 * one); "loopback" — on a loopback address of the host, so only this computer reaches it; "exposed" — on anything else.
 */
export type SetupBinding = "direct" | "loopback" | "exposed";

export function bindingOf(raw: string | undefined = process.env.SONSTELLATION_BIND_ADDRESS): SetupBinding {
  const text = raw?.trim();
  if (!text) return "direct";
  const parsed = parseAddress(text.startsWith("[") && text.endsWith("]") ? text.slice(1, -1) : text);
  return parsed && isLoopback(parsed) ? "loopback" : "exposed";
}

/**
 * Rule setup-access-v3: the vouched address is loopback; or — only when the port is published on a loopback address — it lies in one of the
 * local networks (the Docker gateway, where every client of a published port appears to come from). Published anywhere else, behind a
 * declared reverse proxy (its clients all look alike, and v2 could be opened with a forged X-Forwarded-For), or passed on by anything
 * (a forwarding header on the request), nobody is local. Null (no vouched address) is never local.
 */
export function isLocalAddress(
  address: string | null,
  networks: readonly Network[],
  binding: SetupBinding,
  proxyHops: number,
  forwarded: boolean,
): boolean {
  if (!address || binding === "exposed" || proxyHops > 0 || forwarded) return false;
  const parsed = parseAddress(address);
  if (!parsed) return false;
  return isLoopback(parsed) || (binding === "loopback" && networks.some((n) => contains(n, parsed)));
}
