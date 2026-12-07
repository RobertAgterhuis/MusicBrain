// Clean-install rehearsal (slice 4.6): the setup screen said "8.3 GB", the job log "7.3 GiB" and the admin card "7.8 GB" for binary
// values. One formatter for every size a person reads: decimal (SI) units, 1 GB = 10^9 bytes, as the worker's log lines (ByteSize.Format).
import { describe, expect, it } from "vitest";
import { formatBytes } from "@/lib/format";

describe("formatBytes", () => {
  it("uses decimal units, one decimal from MB up, in the page's language (D-06)", () => {
    expect(formatBytes("en", 0)).toBe("0 B");
    expect(formatBytes("en", 999)).toBe("999 B");
    expect(formatBytes("en", 1_000)).toBe("1 kB");
    expect(formatBytes("en", 1_500)).toBe("2 kB");
    expect(formatBytes("en", 1_575_928)).toBe("1.6 MB");
    expect(formatBytes("en", 10_000_000_000)).toBe("10.0 GB");
    expect(formatBytes("nl", 6_500_000_000)).toBe("6,5 GB");
    expect(formatBytes("en", "1000000000000")).toBe("1.0 TB");
    expect(formatBytes("en", 2_048_000_000_000_000)).toBe("2,048.0 TB");
    expect(formatBytes("nl", 2_048_000_000_000_000)).toBe("2.048,0 TB");
    expect(formatBytes("en", -5)).toBe("0 B");
  });

  it("lets the rounded value choose the unit, so nothing reads 1,000.0 MB", () => {
    expect(formatBytes("en", 999_499)).toBe("999 kB");
    expect(formatBytes("en", 999_500)).toBe("1.0 MB");
    expect(formatBytes("en", 999_949_999)).toBe("999.9 MB");
    expect(formatBytes("en", 999_950_000)).toBe("1.0 GB");
  });

  it("shows a binary size as what it really is, never as a binary value labelled MB or GB", () => {
    expect(formatBytes("en", 64 * 1024 ** 2)).toBe("67.1 MB"); // the reindex threshold of maintenance-v2 (64 MiB)
    expect(formatBytes("en", 7.3 * 1024 ** 3)).toBe("7.8 GB"); // the MusicBrainz core archive
    expect(formatBytes("en", 1024 ** 3)).toBe("1.1 GB");
  });

  it("can borrow the unit of another size, so progress reads 0.0 GB of 8.3 GB and not 0 byte of 8.3 GB", () => {
    expect(formatBytes("en", 0, { unitOf: 8_300_000_000 })).toBe("0.0 GB");
    expect(formatBytes("en", 420_000_000, { unitOf: 8_300_000_000 })).toBe("0.4 GB");
    expect(formatBytes("nl", 8_300_000_000, { unitOf: 8_300_000_000 })).toBe("8,3 GB");
    expect(formatBytes("en", 5_000, { unitOf: 900_000 })).toBe("5 kB");
    expect(formatBytes("en", 12, { unitOf: null })).toBe("12 B");
    expect(formatBytes("en", 12, { unitOf: "x" })).toBe("12 B");
  });

  it("shows a dash for nothing", () => {
    expect(formatBytes("en", null)).toBe("—");
    expect(formatBytes("en", undefined)).toBe("—");
    expect(formatBytes("en", "x")).toBe("—");
  });
});
