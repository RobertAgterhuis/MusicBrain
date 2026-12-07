import { createRequire } from "node:module";
import { EventEmitter } from "node:events";
import { describe, expect, it } from "vitest";
import { clientIp, PEER_HEADER, stampedPeer } from "@/lib/client-ip";
import {
  bindingOf,
  hostName,
  isAllowedSetupHost,
  isLocalAddress,
  isTrustedSetupOrigin,
  localNetworks,
  parseAddress,
  parseNetwork,
} from "@/lib/setup-access";

const require = createRequire(import.meta.url);
const { stampPeer, installPeerStamp } = require("../scripts/peer-server.cjs") as {
  stampPeer: (
    request: { headers: Record<string, string>; rawHeaders: string[]; socket: { remoteAddress?: string } },
    token: string,
  ) => void;
  installPeerStamp: (token: string, httpModule: { createServer: (...args: unknown[]) => EventEmitter }) => void;
};

const TOKEN = "t".repeat(43);
const PUBLIC = new URL("https://music.example.org");
const headers = (entries: Record<string, string>) => new Headers(entries);

describe("peer stamp (scripts/peer-server.cjs, D-52)", () => {
  it("replaces a caller's forged stamp, in parsed and raw headers, with the socket's peer", () => {
    const request = {
      headers: { [PEER_HEADER]: `${TOKEN} 127.0.0.1`, host: "localhost:3000" },
      rawHeaders: ["Host", "localhost:3000", "X-Sonstellation-Peer", `${TOKEN} 127.0.0.1`],
      socket: { remoteAddress: "::ffff:172.30.0.1" },
    };
    stampPeer(request, "real-token");
    expect(request.headers[PEER_HEADER]).toBe("real-token ::ffff:172.30.0.1");
    expect(request.rawHeaders).toEqual(["Host", "localhost:3000", PEER_HEADER, "real-token ::ffff:172.30.0.1"]);
  });

  it("stamps nothing when the socket has no address (it closed), so nothing is vouched for", () => {
    const request = { headers: { [PEER_HEADER]: "forged 127.0.0.1" }, rawHeaders: [PEER_HEADER, "forged 127.0.0.1"], socket: {} };
    stampPeer(request, "real-token");
    expect(request.headers[PEER_HEADER]).toBeUndefined();
    expect(request.rawHeaders).toEqual([]);
  });

  it("stamps before any listener the server was created with", () => {
    type Stamped = { headers: Record<string, string> };
    const fakeHttp = { createServer: (listener: (r: Stamped) => void) => new EventEmitter().on("request", listener) };
    installPeerStamp("real-token", fakeHttp as never);
    const seen: string[] = [];
    const server = fakeHttp.createServer((r) => void seen.push(r.headers[PEER_HEADER] ?? "none"));
    server.emit("request", { headers: {}, rawHeaders: [], socket: { remoteAddress: "127.0.0.1" } });
    expect(seen).toEqual(["real-token 127.0.0.1"]);
  });
});

describe("stampedPeer and clientIp (NFR-05, D-52)", () => {
  it("accepts only this process's token and a plain address", () => {
    expect(stampedPeer(`${TOKEN} ::ffff:172.30.0.1`, TOKEN)).toBe("::ffff:172.30.0.1");
    expect(stampedPeer(`${TOKEN} 127.0.0.1`, undefined)).toBeNull(); // next dev / next start: no wrapper, nothing vouched for
    expect(stampedPeer(`${"x".repeat(43)} 127.0.0.1`, TOKEN)).toBeNull();
    expect(stampedPeer(`${TOKEN}x 127.0.0.1`, TOKEN)).toBeNull();
    expect(stampedPeer(`${TOKEN} not-an-ip`, TOKEN)).toBeNull();
    expect(stampedPeer(`${TOKEN} 127.0.0.1, 10.0.0.1`, TOKEN)).toBeNull();
    expect(stampedPeer("127.0.0.1", TOKEN)).toBeNull();
    expect(stampedPeer(` 127.0.0.1`, TOKEN)).toBeNull();
    expect(stampedPeer(null, TOKEN)).toBeNull();
    expect(stampedPeer(`${TOKEN} 127.0.0.1`, "short")).toBeNull();
  });

  it("uses the proxy chain when there is one and the stamp only without", () => {
    process.env.SONSTELLATION_PEER_TOKEN = TOKEN;
    try {
      const h = headers({ "x-forwarded-for": "6.6.6.6, 203.0.113.7", [PEER_HEADER]: `${TOKEN} 10.0.0.9` });
      expect(clientIp(h, 1)).toBe("203.0.113.7");
      expect(clientIp(h, 0)).toBe("10.0.0.9");
      expect(clientIp(headers({ "x-forwarded-for": "127.0.0.1" }), 0)).toBeNull();
    } finally {
      delete process.env.SONSTELLATION_PEER_TOKEN;
    }
  });
});

describe("setup-host-v1 in the web tier", () => {
  it("reads the name without port, IPv6 brackets kept", () => {
    expect(hostName("LocalHost:3000")).toBe("localhost");
    expect(hostName("[::1]:3000")).toBe("[::1]");
    expect(hostName("[::1")).toBeNull();
    expect(hostName("")).toBeNull();
    expect(hostName(null)).toBeNull();
  });

  it.each([
    ["localhost:3000", true],
    ["127.0.0.1:3000", true],
    ["127.0.0.2", true],
    ["[::1]:3000", true],
    ["music.example.org", true],
    ["evil.example:3000", false], // DNS rebinding: the page's own name now resolves to 127.0.0.1
    ["localhost.evil.example", false],
    ["127.0.0.1.nip.io", false],
    ["0.0.0.0:3000", false],
    ["", false],
  ])("host %s → %s", (host, allowed) => {
    expect(isAllowedSetupHost(host, PUBLIC)).toBe(allowed);
  });

  it("knows only loopback names without a public URL", () => {
    expect(isAllowedSetupHost("music.example.org", null)).toBe(false);
    expect(isAllowedSetupHost(null, PUBLIC)).toBe(false);
  });
});

describe("setup-origin-v1 in the web tier", () => {
  it.each([
    [null, null, true],
    [null, "same-origin", true],
    [null, "none", true],
    [null, "same-site", false],
    [null, "cross-site", false],
    ["http://localhost:3000", "same-origin", true],
    ["http://127.0.0.1:3000", null, true],
    ["http://[::1]:3000", null, true],
    ["https://music.example.org", null, true],
    ["http://evil.example:3000", "same-origin", false],
    ["null", null, false],
    ["ftp://localhost", null, false],
    ["not a url", null, false],
  ])("origin %s, fetch site %s → %s", (origin, site, allowed) => {
    expect(isTrustedSetupOrigin(origin, site, PUBLIC)).toBe(allowed);
  });

  it("knows only loopback origins without a public URL", () => {
    expect(isTrustedSetupOrigin("https://music.example.org", null, null)).toBe(false);
  });
});

describe("setup-access-v1 in the web tier", () => {
  const gateway = localNetworks("172.30.0.1/32, 2001:db8::/64");

  it.each([
    ["127.0.0.1", true],
    ["127.9.9.9", true],
    ["::1", true],
    ["::ffff:127.0.0.1", true],
    ["172.30.0.1", true],
    ["::ffff:172.30.0.1", true], // the host gateway as Node reports it on a dual-stack socket (measured, ADR 0018)
    ["2001:db8::7", true],
    ["172.30.0.10", false], // the web container itself
    ["::ffff:172.30.0.2", false],
    ["192.168.1.20", false],
    ["2001:db8:1::7", false],
    ["::2", false],
    ["not-an-ip", false],
    [null, false], // nothing vouched for (no peer stamp): never local
  ])("address %s → %s", (address, local) => {
    expect(isLocalAddress(address, gateway, "loopback", 0)).toBe(local);
  });

  // setup-access-v2: the gateway proves "this computer" only behind a port published on loopback, with no proxy in front; published
  // anywhere else, setup answers nobody. Each condition flips the outcome on its own.
  it.each([
    ["172.30.0.1", "loopback", 0, true],
    ["172.30.0.1", "direct", 0, false],
    ["172.30.0.1", "exposed", 0, false],
    ["172.30.0.1", "loopback", 1, false],
    ["127.0.0.1", "direct", 0, true],
    ["127.0.0.1", "loopback", 1, true],
    ["127.0.0.1", "exposed", 0, false],
    ["::1", "exposed", 2, false],
  ] as const)("address %s, binding %s, %i proxy hops → %s", (address, binding, hops, local) => {
    expect(isLocalAddress(address, gateway, binding, hops)).toBe(local);
  });

  it.each([
    [undefined, "direct"],
    ["", "direct"],
    ["  ", "direct"],
    ["127.0.0.1", "loopback"],
    [" 127.0.0.1 ", "loopback"],
    ["127.44.0.9", "loopback"],
    ["::1", "loopback"],
    ["[::1]", "loopback"],
    ["0.0.0.0", "exposed"],
    ["::", "exposed"],
    ["192.168.1.10", "exposed"],
    ["localhost", "exposed"],
    ["127.0.0.1,0.0.0.0", "exposed"],
    ["127.0.0.1:3000", "exposed"],
    ["::ffff:127.0.0.1", "loopback"],
  ] as const)("published address %s → %s", (value, binding) => {
    expect(bindingOf(value)).toBe(binding);
  });

  it("parses addresses and networks strictly", () => {
    expect(parseAddress("::ffff:172.30.0.1")).toEqual({ version: 4, bits: 0xac1e0001n });
    expect(parseAddress("::")).toEqual({ version: 6, bits: 0n });
    expect(parseAddress("1:2:3:4:5:6:7:8")).toEqual({ version: 6, bits: 0x00010002000300040005000600070008n });
    expect(parseAddress("1:2:3:4:5:6:7:8:9")).toBeNull();
    expect(parseAddress("1::2::3")).toBeNull();
    expect(parseAddress("256.0.0.1")).toBeNull();
    expect(parseAddress("1.2.3")).toBeNull();
    expect(parseNetwork("172.30.0.0/24")).toEqual({ version: 4, bits: 0xac1e0000n, prefix: 24 });
    expect(parseNetwork("172.30.0.0/33")).toBeNull();
    expect(parseNetwork("172.30.0.0")).toBeNull();
    expect(parseNetwork("172.30.0.0/24/1")).toBeNull();
  });

  it("fails loudly on a malformed network and allows none configured", () => {
    expect(() => localNetworks("172.30.0.1")).toThrow(/SONSTELLATION_SETUP_LOCAL_NETWORKS/);
    expect(localNetworks(undefined)).toEqual([]);
    expect(localNetworks("")).toEqual([]);
  });
});
