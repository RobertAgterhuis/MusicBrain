import { afterEach, describe, expect, it, vi } from "vitest";
import { installationPhase, resetInstallationPhaseCache, type SetupJob, type SetupProgress } from "@/lib/setup-server";
import {
  addSample,
  chainDone,
  chainFailed,
  currentJob,
  estimateFor,
  formatBytes,
  formatDuration,
  initialStep,
  speedOf,
  tenth,
} from "@/lib/setup-view";

const job = (over: Partial<SetupJob>): SetupJob =>
  ({ id: "j", kind: "download", source: "musicbrainz", state: "queued", bytesDone: 0, bytesTotal: null, rows: 0, ...over }) as SetupJob;
const progress = (over: Partial<SetupProgress>): SetupProgress =>
  ({
    phase: "not_started",
    probeJob: null,
    probe: null,
    estimates: [],
    chain: [],
    log: [],
    adminJob: null,
    missing: [],
    ...over,
  }) as SetupProgress;

describe("setup view (D-49)", () => {
  it("lands on the step the server's state gives after a reload", () => {
    expect(initialStep(progress({}))).toBe("welcome");
    expect(initialStep(progress({ probeJob: job({ kind: "probe", state: "running" }) }))).toBe("disk");
    expect(
      initialStep(progress({ probe: { sources: [], dataFreeBytes: 1, databaseFreeBytes: null, sharedDisk: true, checkedAt: "x" } })),
    ).toBe("disk");
    expect(initialStep(progress({ chain: [job({})] }))).toBe("import");
    expect(initialStep(progress({ chain: [job({})], adminJob: job({ kind: "first-admin", state: "running" }) }))).toBe("admin");
    expect(initialStep(progress({ chain: [job({})], adminJob: job({ kind: "first-admin", state: "failed" }) }))).toBe("import");
    expect(initialStep(progress({ adminJob: job({ kind: "first-admin", state: "succeeded" }) }))).toBe("done");
  });

  it("finds the estimate for exactly the selection, in any order", () => {
    const both = { sources: ["musicbrainz", "discogs"], allowed: true } as never;
    const p = progress({ estimates: [{ sources: ["musicbrainz"], allowed: true } as never, both] });
    expect(estimateFor(p, ["discogs", "musicbrainz"])).toBe(both);
    expect(estimateFor(p, ["musicbrainz", "wikimedia"])).toBeNull();
  });

  it("reads the chain: current job, failure, done", () => {
    const chain = [job({ id: "a", state: "succeeded" }), job({ id: "b", state: "running" }), job({ id: "c" })];
    expect(currentJob(chain)?.id).toBe("b");
    expect(currentJob([job({ id: "a", state: "succeeded" }), job({ id: "c" })])?.id).toBe("c");
    expect(currentJob([])).toBeNull();
    expect(chainFailed(chain)).toBeNull();
    expect(chainFailed([job({ id: "x", state: "cancelled" })])?.id).toBe("x");
    expect(chainDone(chain)).toBe(false);
    expect(chainDone([job({ state: "succeeded" })])).toBe(true);
    expect(chainDone([])).toBe(false);
  });

  it("formats sizes and remaining time in the visitor's language (D-06)", () => {
    expect(formatBytes("en", 999)).toBe("999 byte");
    expect(formatBytes("en", 1_575_928)).toBe("1.6 MB");
    expect(formatBytes("nl", 6_500_000_000)).toBe("6,5 GB");
    expect(formatBytes("en", 975_954_907_136)).toBe("976 GB");
    expect(formatBytes("en", -5)).toBe("0 byte");
    expect(formatDuration("en", 20)).toBe("20 seconds");
    expect(formatDuration("en", 600)).toBe("10 minutes");
    expect(formatDuration("en", 3600)).toBe("1 hour");
    expect(formatDuration("nl", 5400)).toBe("1 uur 30 minuten");
  });

  it("measures speed from the samples of one job and announces every tenth", () => {
    let samples = addSample([], { jobId: "a", bytes: 0, at: 0 });
    expect(speedOf(samples, "a")).toBeNull();
    samples = addSample(samples, { jobId: "a", bytes: 4_000_000, at: 2000 });
    expect(speedOf(samples, "a")).toBe(2_000_000);
    expect(speedOf(samples, "b")).toBeNull();
    samples = addSample(samples, { jobId: "b", bytes: 10, at: 3000 }); // a new job starts its own window
    expect(samples).toEqual([{ jobId: "b", bytes: 10, at: 3000 }]);
    expect(tenth(job({ bytesDone: 55, bytesTotal: 100 }))).toBe(5);
    expect(tenth(job({ bytesDone: "100", bytesTotal: "100" }))).toBe(10);
    expect(tenth(job({ bytesDone: 5, bytesTotal: null }))).toBeNull();
  });
});

describe("installationPhase (proxy redirect, D-49)", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
    resetInstallationPhaseCache();
  });

  it("asks the API's public status, keeps the answer two seconds, and never asks again once completed", async () => {
    vi.stubEnv("SONSTELLATION_API_URL", "http://api:8080");
    const answers = [Response.json({ phase: "in_progress" }), new Response(null, { status: 404 })];
    const fetchMock = vi.fn(async () => answers.shift()!);
    vi.stubGlobal("fetch", fetchMock);

    expect(await installationPhase(1000)).toBe("in_progress");
    expect(await installationPhase(2500)).toBe("in_progress");
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(await installationPhase(3100)).toBe("completed");
    expect(await installationPhase(99_000)).toBe("completed");
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(String(fetchMock.mock.calls[0]![0 as never])).toBe("http://api:8080/api/v1/setup/status");
  });

  it("answers null — the page loads as usual — when the API is unset, down or says something else", async () => {
    expect(await installationPhase(0)).toBeNull();
    vi.stubEnv("SONSTELLATION_API_URL", "http://api:8080");
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => {
        throw new Error("down");
      }),
    );
    expect(await installationPhase(0)).toBeNull();
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response("oops", { status: 500 })),
    );
    expect(await installationPhase(0)).toBeNull();
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => Response.json({ phase: "completed" })),
    );
    expect(await installationPhase(0)).toBeNull();
  });
});
