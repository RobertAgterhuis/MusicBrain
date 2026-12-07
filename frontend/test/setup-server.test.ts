import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { FORWARDED_MARK_HEADER, PEER_HEADER } from "@/lib/client-ip";
import { setupGate } from "@/lib/setup-gate";
import { installationPhase, loadSetupProgress, resetInstallationPhaseCache, setupRefusal } from "@/lib/setup-server";

const TOKEN = "t".repeat(43);
const ENV = [
  "SONSTELLATION_API_URL",
  "SONSTELLATION_PEER_TOKEN",
  "SONSTELLATION_TRUSTED_PROXY_HOPS",
  "SONSTELLATION_BIND_ADDRESS",
  "SONSTELLATION_SETUP_LOCAL_NETWORKS",
] as const;
const saved = Object.fromEntries(ENV.map((name) => [name, process.env[name]]));

function answer(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

beforeEach(() => {
  for (const name of ENV) delete process.env[name];
  process.env.SONSTELLATION_API_URL = "http://api:8080";
  process.env.SONSTELLATION_PEER_TOKEN = TOKEN;
  resetInstallationPhaseCache();
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  for (const name of ENV) {
    if (saved[name] === undefined) delete process.env[name];
    else process.env[name] = saved[name];
  }
});

describe("installationPhase (C-M3 / S-L5: only an explicit answer is final)", () => {
  it("remembers completed for good, and asks no more", async () => {
    const fetch = vi.fn(async () => answer(200, { phase: "completed" }));
    vi.stubGlobal("fetch", fetch);
    expect(await installationPhase(0)).toBe("completed");
    expect(await installationPhase(60_000)).toBe("completed");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it.each([404, 500, 502, 503])("takes a %i as unavailable, never as completed, and asks again", async (status) => {
    const fetch = vi.fn(async () => answer(status, { title: "x" }));
    vi.stubGlobal("fetch", fetch);
    expect(await installationPhase(0)).toBe("unavailable");
    fetch.mockImplementation(async () => answer(200, { phase: "not_started" }));
    expect(await installationPhase(1)).toBe("not_started");
  });

  it("takes an unreachable API and an answer it does not know as unavailable", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => {
        throw new TypeError("fetch failed");
      }),
    );
    expect(await installationPhase(0)).toBe("unavailable");
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => answer(200, { phase: "upgrading" })),
    );
    expect(await installationPhase(0)).toBe("unavailable");
  });

  it("keeps an open phase for two seconds", async () => {
    const fetch = vi.fn(async () => answer(200, { phase: "in_progress" }));
    vi.stubGlobal("fetch", fetch);
    expect(await installationPhase(0)).toBe("in_progress");
    expect(await installationPhase(1999)).toBe("in_progress");
    expect(fetch).toHaveBeenCalledTimes(1);
    await installationPhase(2001);
    expect(fetch).toHaveBeenCalledTimes(2);
  });

  it("knows nothing without an API (a static build), which gates nothing", async () => {
    delete process.env.SONSTELLATION_API_URL;
    expect(await installationPhase(0)).toBeNull();
  });
});

describe("setupGate (D-49, C-L3)", () => {
  it.each([
    ["not_started", "GET", "/en/artist/x", "redirect"],
    ["in_progress", "HEAD", "/", "redirect"],
    ["in_progress", "GET", "/setup", "pass"],
    ["in_progress", "GET", "/nl/setup", "pass"],
    ["in_progress", "GET", "/en/help/administration", "pass"],
    ["in_progress", "POST", "/en/admin", "pass"],
    ["completed", "GET", "/en/artist/x", "pass"],
    [null, "GET", "/en/artist/x", "pass"],
    // The API is starting, down, or answers something else: never the ungated app.
    ["unavailable", "GET", "/en/artist/x", "starting"],
    ["unavailable", "GET", "/", "starting"],
    ["unavailable", "GET", "/nl/setup", "pass"], // the setup page says so itself
    ["unavailable", "GET", "/en/help/administration", "pass"],
    ["unavailable", "POST", "/en/admin", "pass"],
  ] as const)("phase %s, %s %s → %s", (phase, method, path, outcome) => {
    expect(setupGate(phase, method, path)).toBe(outcome);
  });
});

describe("setupRefusal (setup-access-v3, setup-host-v2)", () => {
  const request = (entries: Record<string, string> = {}, peer = "127.0.0.1") =>
    new Headers({ host: "localhost:3000", [PEER_HEADER]: `${TOKEN} ${peer}`, ...entries });

  it("answers a browser on this computer", () => {
    expect(setupRefusal(request())).toBeNull();
    process.env.SONSTELLATION_BIND_ADDRESS = "127.0.0.1";
    process.env.SONSTELLATION_SETUP_LOCAL_NETWORKS = "172.30.0.1/32";
    expect(setupRefusal(request({}, "::ffff:172.30.0.1"))).toBeNull();
  });

  it("names why it refuses, the widest reason first", () => {
    expect(setupRefusal(request({}, "192.168.1.20"))).toBe("remote");
    expect(setupRefusal(request({ host: "music.example.org" }))).toBe("host");
    expect(setupRefusal(request({ host: "music.example.org" }, "192.168.1.20"))).toBe("remote");
    expect(setupRefusal(request({ [FORWARDED_MARK_HEADER]: TOKEN }))).toBe("forwarded");

    process.env.SONSTELLATION_TRUSTED_PROXY_HOPS = "1";
    expect(setupRefusal(request({ "x-forwarded-for": "127.0.0.1" }))).toBe("proxy");
    process.env.SONSTELLATION_BIND_ADDRESS = "0.0.0.0";
    expect(setupRefusal(request())).toBe("exposed");
  });

  it("answers nobody from a server started without the peer stamp, and says so (C-M2)", () => {
    delete process.env.SONSTELLATION_PEER_TOKEN;
    expect(setupRefusal(new Headers({ host: "localhost:3000" }))).toBe("no_peer");
    expect(setupRefusal(new Headers({ host: "localhost:3000", [PEER_HEADER]: `${TOKEN} 127.0.0.1` }))).toBe("no_peer");
  });
});

describe("loadSetupProgress (S-L5)", () => {
  const local = new Headers({ host: "localhost:3000", [PEER_HEADER]: `${TOKEN} 127.0.0.1` });

  it("tells the host rule's refusal from any other, and logs it once", async () => {
    const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => answer(404, { title: "Not Found", status: 404, code: "setup_host" })),
    );
    expect(await loadSetupProgress(local)).toEqual({ kind: "host" });
    expect(await loadSetupProgress(local)).toEqual({ kind: "host" });
    expect(warn).toHaveBeenCalledTimes(1);
    expect(String(warn.mock.calls[0]?.[0])).toContain("Setup__AllowedHosts");

    vi.stubGlobal(
      "fetch",
      vi.fn(async () => answer(404, { title: "Not Found", status: 404 })),
    );
    expect(await loadSetupProgress(local)).toEqual({ kind: "refused" });
  });

  it("passes the progress on and throws on anything else", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => answer(200, { phase: "not_started", adminCreated: false })),
    );
    expect(await loadSetupProgress(local)).toMatchObject({ kind: "progress", progress: { phase: "not_started" } });
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => answer(500, {})),
    );
    await expect(loadSetupProgress(local)).rejects.toThrow(/500/);
  });
});
