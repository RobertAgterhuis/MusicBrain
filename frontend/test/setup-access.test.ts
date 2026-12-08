import { createRequire } from "node:module";
import { EventEmitter } from "node:events";
import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { clientIp, FORWARDED_MARK_HEADER, isForwardedRequest, PEER_HEADER, stampedPeer } from "@/lib/client-ip";
import {
  bindingOf,
  FORWARDING_HEADERS,
  hostName,
  isAllowedSetupHost,
  isLocalAddress,
  isTrustedSetupOrigin,
  localNetworks,
  parseAddress,
  parseNetwork,
} from "@/lib/setup-access";

const require = createRequire(import.meta.url);
const {
  stampPeer,
  installPeerStamp,
  FORWARDING_HEADERS: PEER_FORWARDING_HEADERS,
} = require("../scripts/peer-server.cjs") as {
  stampPeer: (
    request: { headers: Record<string, string>; rawHeaders: string[]; socket: { remoteAddress?: string } },
    token: string,
  ) => void;
  installPeerStamp: (token: string, httpModule: { createServer: (...args: unknown[]) => EventEmitter }) => void;
  FORWARDING_HEADERS: string[];
};
const { prepareNext } = require("../scripts/next-with-peer.cjs") as {
  prepareNext: (env: Record<string, string | undefined>, argv: string[], scriptsDir: string, nextBin: string) => { token: string };
};

const TOKEN = "t".repeat(43);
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

describe("forwarding mark (S-M1, setup-access-v3)", () => {
  const raw = (entries: Record<string, string>) => ({
    headers: Object.fromEntries(Object.entries(entries).map(([k, v]) => [k.toLowerCase(), v])),
    rawHeaders: Object.entries(entries).flat(),
    socket: { remoteAddress: "127.0.0.1" },
  });

  it.each(FORWARDING_HEADERS.map((name) => [name]))(
    "marks a request that carries %s, before Next adds its own x-forwarded headers",
    (name) => {
      const request = raw({ Host: "localhost:3000", [name]: "203.0.113.7" });
      stampPeer(request, TOKEN);
      expect(request.headers[FORWARDED_MARK_HEADER]).toBe(TOKEN);
      expect(isForwardedRequest(headers(request.headers), TOKEN)).toBe(true);
    },
  );

  it("leaves a plain request unmarked and removes a mark the caller sent", () => {
    const request = raw({ Host: "localhost:3000", "X-Sonstellation-Forwarded": "anything" });
    stampPeer(request, TOKEN);
    expect(request.headers[FORWARDED_MARK_HEADER]).toBeUndefined();
    expect(request.rawHeaders).not.toContain("X-Sonstellation-Forwarded");
    expect(isForwardedRequest(headers(request.headers), TOKEN)).toBe(false);
  });

  it("names the same headers as the API's rule", () => {
    expect([...FORWARDING_HEADERS].sort()).toEqual(
      [
        "cf-connecting-ip",
        "forwarded",
        "true-client-ip",
        "via",
        "x-forwarded-for",
        "x-forwarded-host",
        "x-forwarded-proto",
        "x-real-ip",
      ].sort(),
    );
    expect(PEER_FORWARDING_HEADERS).toEqual([...FORWARDING_HEADERS]);
  });

  it("without this process's token nothing can be told, so the request counts as forwarded", () => {
    expect(isForwardedRequest(headers({}), undefined)).toBe(true);
    expect(isForwardedRequest(headers({ [FORWARDED_MARK_HEADER]: "other-token" }), TOKEN)).toBe(false);
  });

  it("installs once per http module, also when the preload and the launcher both ask", () => {
    const fakeHttp = { createServer: () => new EventEmitter() };
    installPeerStamp("real-token", fakeHttp as never);
    const patched = fakeHttp.createServer;
    installPeerStamp("real-token", fakeHttp as never);
    expect(fakeHttp.createServer).toBe(patched);
    expect(fakeHttp.createServer().listenerCount("request")).toBe(1);
  });
});

describe("the next dev / next start launcher (C-M2)", () => {
  it("gives the server a token, preloads the stamp into every child process and hands over to next", () => {
    const env: Record<string, string | undefined> = { NODE_OPTIONS: "--max-old-space-size=4096" };
    const argv = ["node", "/repo/frontend/scripts/next-with-peer.cjs", "dev", "-p", "3100"];
    const next = prepareNext(env, argv, "C:\\repo\\frontend\\scripts", "/repo/node_modules/next/dist/bin/next");
    expect(env.SONSTELLATION_PEER_TOKEN).toMatch(/^[\w-]{43}$/);
    expect(next.token).toBe(env.SONSTELLATION_PEER_TOKEN);
    expect(env.NODE_OPTIONS).toBe('--max-old-space-size=4096 --require "C:/repo/frontend/scripts/peer-preload.cjs"');
    expect(argv).toEqual(["node", "/repo/node_modules/next/dist/bin/next", "dev", "-p", "3100"]);
  });

  it("keeps a token it was given (a child must stamp with its parent's token)", () => {
    const env: Record<string, string | undefined> = { SONSTELLATION_PEER_TOKEN: TOKEN };
    expect(prepareNext(env, ["node", "x", "start"], "/s", "/n").token).toBe(TOKEN);
    expect(env.NODE_OPTIONS).toBe('--require "/s/peer-preload.cjs"');
  });

  it("is what npm run dev and npm start run, and what Playwright starts", () => {
    const pkg = require("../package.json") as { scripts: Record<string, string> };
    expect(pkg.scripts.dev).toBe("node scripts/next-with-peer.cjs dev");
    expect(pkg.scripts.start).toBe("node scripts/next-with-peer.cjs start");
    expect(readFileSync(new URL("../playwright.config.ts", import.meta.url), "utf8")).toContain("node scripts/next-with-peer.cjs start -p");
  });
});

describe("setup-host-v2 in the web tier", () => {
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
    ["music.example.org", false], // v2: the public host is what a proxy or tunnel on this computer sends
    ["evil.example:3000", false], // DNS rebinding: the page's own name now resolves to 127.0.0.1
    ["localhost.evil.example", false],
    ["127.0.0.1.nip.io", false],
    ["0.0.0.0:3000", false],
    ["", false],
    [null, false],
  ])("host %s → %s", (host, allowed) => {
    expect(isAllowedSetupHost(host)).toBe(allowed);
  });
});

describe("setup-origin-v2 in the web tier", () => {
  it.each([
    [null, null, "localhost:3000", true],
    [null, "same-origin", "localhost:3000", true],
    [null, "none", "localhost:3000", true],
    [null, "same-site", "localhost:3000", false],
    [null, "cross-site", "localhost:3000", false],
    ["http://localhost:3000", "same-origin", "localhost:3000", true],
    ["http://LOCALHOST:3000", null, "localhost:3000", true],
    ["http://127.0.0.1:3000", null, "127.0.0.1:3000", true],
    ["http://[::1]:3000", null, "[::1]:3000", true],
    ["http://localhost", null, "localhost:80", true], // one http origin
    ["http://localhost:5173", null, "localhost:3000", false], // another program's page on this computer
    ["http://127.0.0.1:3000", null, "localhost:3000", false],
    ["https://localhost:3000", null, "localhost:3000", true], // the scheme is the origin's: the Host header carries none
    ["https://music.example.org", null, "music.example.org", false],
    ["http://evil.example:3000", "same-origin", "evil.example:3000", false],
    ["http://localhost:3000", null, null, false],
    ["http://localhost:3000/", null, "localhost:3000", false],
    ["http://user@localhost:3000", null, "localhost:3000", false],
    ["null", null, "localhost:3000", false],
    ["ftp://localhost", null, "localhost", false],
    ["not a url", null, "localhost:3000", false],
  ])("origin %s, fetch site %s, host %s → %s", (origin, site, host, allowed) => {
    expect(isTrustedSetupOrigin(origin, site, host)).toBe(allowed);
  });
});

describe("setup-access-v3 in the web tier", () => {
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
    expect(isLocalAddress(address, gateway, "loopback", 0, false)).toBe(local);
  });

  // setup-access-v3: the gateway proves "this computer" only behind a port published on loopback; published anywhere else, behind a
  // declared proxy, or passed on by anything, setup answers nobody. Each condition flips the outcome on its own.
  it.each([
    ["172.30.0.1", "loopback", 0, false, true],
    ["172.30.0.1", "direct", 0, false, false],
    ["172.30.0.1", "exposed", 0, false, false],
    ["172.30.0.1", "loopback", 1, false, false],
    ["172.30.0.1", "loopback", 0, true, false],
    ["127.0.0.1", "direct", 0, false, true],
    ["127.0.0.1", "direct", 0, true, false], // a proxy or tunnel on this computer connects from loopback
    ["127.0.0.1", "loopback", 1, false, false], // v2 believed a declared proxy's "loopback": a forged X-Forwarded-For opened setup
    ["127.0.0.1", "exposed", 0, false, false],
    ["::1", "exposed", 2, false, false],
  ] as const)("address %s, binding %s, %i proxy hops, forwarded %s → %s", (address, binding, hops, forwarded, local) => {
    expect(isLocalAddress(address, gateway, binding, hops, forwarded)).toBe(local);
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
