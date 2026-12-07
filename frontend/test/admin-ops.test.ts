// Slices 4.3 and 4.4: helpers of the "Source data" and "Database" cards.
import { describe, expect, it } from "vitest";
import {
  currentJob,
  defaultChoice,
  durationParts,
  formatBytes,
  jobFraction,
  overrideOffered,
  parseSources,
  withChoice,
  type DataStatus,
  type Job,
  type JobChain,
  type SourceStatus,
} from "@/lib/admin-ops";

const job = (over: Partial<Job>): Job => ({
  id: crypto.randomUUID(),
  chainId: "c",
  chainOrder: 0,
  kind: "download",
  source: "discogs",
  state: "queued",
  step: null,
  bytesDone: 0,
  bytesTotal: null,
  rows: 0,
  attempt: 0,
  errorCode: null,
  requestedBy: "admin",
  createdAt: "2026-12-09T06:00:00Z",
  startedAt: null,
  finishedAt: null,
  cancelRequested: false,
  ...over,
});

const source = (name: string, advice: string): SourceStatus => ({
  source: name,
  installedVersion: null,
  installedReleasedAt: null,
  importedAt: null,
  availableVersion: null,
  availableReleasedAt: null,
  availableBytes: null,
  checkedAt: null,
  checkError: null,
  advice,
  lastImportError: null,
});

describe("parseSources", () => {
  it("keeps known names in the canonical order without duplicates", () => {
    expect(parseSources("discogs, musicbrainz,discogs")).toEqual(["musicbrainz", "discogs"]);
    expect(parseSources(["wikimedia", "discogs"])).toEqual(["wikimedia", "discogs"]);
  });
  it("is null when absent or unreadable, empty for an explicit none", () => {
    expect(parseSources(undefined)).toBeNull();
    expect(parseSources("spotify")).toBeNull();
    expect(parseSources("")).toBeNull();
    expect(parseSources("none")).toEqual([]);
  });
});

describe("withChoice", () => {
  const status = { estimate: { sources: ["discogs"], downloadBytes: 5 } } as unknown as DataStatus;
  it("empties the estimate when nothing is chosen and keeps it otherwise", () => {
    expect(withChoice(status, []).estimate.sources).toEqual([]);
    expect(withChoice(status, []).estimate.downloadBytes).toBeNull();
    expect(withChoice(status, null)).toBe(status);
    expect(withChoice(status, ["discogs"])).toBe(status);
  });
});

describe("formatBytes", () => {
  it("uses binary units with one decimal from MB up, in the page's language", () => {
    expect(formatBytes("en", 0)).toBe("0 B");
    expect(formatBytes("en", 1536)).toBe("2 KB");
    expect(formatBytes("en", 10 * 1024 ** 3)).toBe("10.0 GB");
    expect(formatBytes("nl", 1.5 * 1024 ** 3)).toBe("1,5 GB");
    expect(formatBytes("en", "1099511627776")).toBe("1.0 TB");
    expect(formatBytes("en", 2 * 1024 ** 5)).toBe("2,048.0 TB");
  });
  it("shows a dash for nothing", () => {
    expect(formatBytes("en", null)).toBe("—");
    expect(formatBytes("en", "x")).toBe("—");
  });
});

describe("durationParts", () => {
  it("rounds to minutes, splits hours, and marks under half a minute", () => {
    expect(durationParts(5)).toEqual({ hours: 0, minutes: 0, under: true });
    expect(durationParts(40)).toEqual({ hours: 0, minutes: 1, under: false });
    expect(durationParts(3 * 3600 + 25 * 60)).toEqual({ hours: 3, minutes: 25, under: false });
    expect(durationParts("120")).toEqual({ hours: 0, minutes: 2, under: false });
  });
  it("is null when unknown", () => {
    expect(durationParts(null)).toBeNull();
    expect(durationParts(-1)).toBeNull();
  });
});

describe("chain progress", () => {
  it("names the running job, else the first queued one, else none", () => {
    const running = job({ state: "running" });
    const queued = job({ kind: "import" });
    const chain = (jobs: Job[]): JobChain => ({ chainId: "c", state: "running", requestedBy: "a", createdAt: "", jobs });
    expect(currentJob(chain([job({ state: "succeeded" }), running, queued]))).toBe(running);
    expect(currentJob(chain([job({ state: "succeeded" }), queued]))).toBe(queued);
    expect(currentJob(chain([job({ state: "succeeded" })]))).toBeNull();
    expect(currentJob(null)).toBeNull();
  });
  it("gives a fraction only when the job reports bytes", () => {
    expect(jobFraction(job({ bytesDone: 50, bytesTotal: 200 }))).toBe(0.25);
    expect(jobFraction(job({ bytesDone: 300, bytesTotal: "200" }))).toBe(1);
    expect(jobFraction(job({ bytesTotal: null }))).toBeNull();
    expect(jobFraction(job({ bytesTotal: 0 }))).toBeNull();
  });
});

describe("choices", () => {
  it("offers the guard override only for a chosen source whose import it refused", () => {
    expect(overrideOffered(["discogs"], ["discogs", "musicbrainz"])).toBe(true);
    expect(overrideOffered(["discogs"], ["musicbrainz"])).toBe(false);
    expect(overrideOffered([], ["discogs"])).toBe(false);
  });
  it("chooses every source with an update by default", () => {
    expect(
      defaultChoice([source("discogs", "update_available"), source("musicbrainz", "update_available"), source("wikimedia", "up_to_date")]),
    ).toEqual(["musicbrainz", "discogs"]);
  });
});
