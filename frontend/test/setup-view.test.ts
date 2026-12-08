import { afterEach, describe, expect, it, vi } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import type { SetupJob, SetupProgress } from "@/lib/setup-server";
import {
  addSample,
  adminJobError,
  pollWhileVisible,
  chainDone,
  chainFailed,
  currentJob,
  estimateFor,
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
    adminCreated: false,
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
    // C-M1: the account on record decides, not the latest job — a retry may have failed after the account was made, and a succeeded
    // job that left no record made no account.
    expect(initialStep(progress({ chain: [job({})], adminCreated: true, adminJob: job({ kind: "first-admin", state: "failed" }) }))).toBe(
      "done",
    );
    expect(initialStep(progress({ chain: [job({})], adminJob: job({ kind: "first-admin", state: "succeeded" }) }))).toBe("import");
  });

  it("shows a failed first-admin job's error only while there is no account", () => {
    const failed = job({ kind: "first-admin", state: "failed", errorCode: "payload_expired" });
    expect(adminJobError(progress({ adminJob: failed }))).toBe("payload_expired");
    expect(adminJobError(progress({ adminJob: { ...failed, errorCode: null } }))).toBe("?");
    expect(adminJobError(progress({ adminJob: failed, adminCreated: true }))).toBeNull();
    expect(adminJobError(progress({ adminJob: job({ kind: "first-admin", state: "running" }) }))).toBeNull();
    expect(adminJobError(progress({}))).toBeNull();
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

  it("formats remaining time in the visitor's language (D-06; sizes: format-bytes.test.ts)", () => {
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

describe("pollWhileVisible (C-L6: one request at a time, none while hidden, none after leaving)", () => {
  afterEach(() => vi.useRealTimers());

  function tab() {
    const target = new EventTarget();
    const doc = Object.assign(target, { hidden: false });
    return {
      doc,
      show(visible: boolean) {
        doc.hidden = !visible;
        target.dispatchEvent(new Event("visibilitychange"));
      },
    };
  }

  it("never starts a request while the previous one is still under way", async () => {
    vi.useFakeTimers();
    const { doc } = tab();
    const finish: Array<() => void> = [];
    const load = vi.fn(() => new Promise<void>((resolve) => finish.push(resolve)));
    const stop = pollWhileVisible(doc, load, 2000);

    await vi.advanceTimersByTimeAsync(10_000); // a slow answer: five intervals pass
    expect(load).toHaveBeenCalledTimes(1);
    finish[0]!();
    await vi.advanceTimersByTimeAsync(2000);
    expect(load).toHaveBeenCalledTimes(2);
    stop();
  });

  it("carries on after a request that failed", async () => {
    vi.useFakeTimers();
    const { doc } = tab();
    const load = vi.fn(async () => {
      throw new Error("network");
    });
    const stop = pollWhileVisible(doc, load, 2000);
    await vi.advanceTimersByTimeAsync(6000);
    expect(load).toHaveBeenCalledTimes(3);
    stop();
  });

  it("asks nothing while the tab is hidden and catches up when it is shown again", async () => {
    vi.useFakeTimers();
    const { doc, show } = tab();
    const load = vi.fn(async () => {});
    const stop = pollWhileVisible(doc, load, 2000);
    show(false);
    await vi.advanceTimersByTimeAsync(20_000);
    expect(load).toHaveBeenCalledTimes(0);
    show(true);
    await vi.advanceTimersByTimeAsync(0);
    expect(load).toHaveBeenCalledTimes(1);
    stop();
  });

  it("aborts the request under way when the screen goes away, and starts no more", async () => {
    vi.useFakeTimers();
    const { doc } = tab();
    const signals: AbortSignal[] = [];
    const load = vi.fn((signal: AbortSignal) => {
      signals.push(signal);
      return new Promise<void>(() => {});
    });
    const stop = pollWhileVisible(doc, load, 2000);
    await vi.advanceTimersByTimeAsync(2000);
    expect(signals[0]!.aborted).toBe(false);
    stop();
    expect(signals[0]!.aborted).toBe(true);
    await vi.advanceTimersByTimeAsync(10_000);
    expect(load).toHaveBeenCalledTimes(1);
  });
});

describe("what the setup screen promises (D-57, D-60)", () => {
  // The keys step is explanation only since slice 4.7: no step may announce that keys are entered during setup.
  it.each([
    ["en", en.setup.welcome.items.keys, /\benter keys\b|\bskip\b/i, /their own AI key/],
    ["nl", nl.setup.welcome.items.keys, /\binvullen\b|\boverslaan\b/i, /eigen AI-sleutel/],
  ] as const)("the welcome step (%s) announces no key to enter, and says whose key it is", (_locale, text, asks, own) => {
    expect(text).not.toMatch(asks);
    expect(text).toMatch(own);
  });

  // Since slice 4.9 the first administrator also manages who gets in.
  it.each([
    ["en", en.setup.admin.intro, /who may use it/],
    ["nl", nl.setup.admin.intro, /wie het mag gebruiken/],
  ] as const)("the administrator step (%s) names the user list", (_locale, text, users) => {
    expect(text).toMatch(users);
  });
});
