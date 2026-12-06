import { describe, expect, it } from "vitest";
import { readBytesCapped } from "@/lib/bff";
import { importItems, isImportReason, uploadError } from "@/lib/vault";

const A = "9CCFBC94-A4F4-42F7-B6F5-D903AB77CCCB";
const item = (over: Record<string, unknown> = {}) => ({
  path: "v/melvins--9ccfbc94.md",
  outcome: "conflict",
  artist: A,
  reason: null,
  vaultText: "there",
  currentText: "here",
  currentVersion: 2,
  ...over,
});

describe("vault re-import report (FR-097)", () => {
  it("accepts a well-formed report and lower-cases artist ids", () => {
    expect(
      importItems({
        rule: "vault-import-v1",
        items: [
          item(),
          item({
            outcome: "ignored",
            artist: null,
            reason: "notANote",
            vaultText: undefined,
            currentText: undefined,
            currentVersion: undefined,
          }),
        ],
      }),
    ).toEqual([
      {
        path: "v/melvins--9ccfbc94.md",
        outcome: "conflict",
        artist: A.toLowerCase(),
        reason: null,
        vaultText: "there",
        currentText: "here",
        currentVersion: 2,
      },
      {
        path: "v/melvins--9ccfbc94.md",
        outcome: "ignored",
        artist: null,
        reason: "notANote",
        vaultText: null,
        currentText: null,
        currentVersion: null,
      },
    ]);
  });

  it.each([
    ["no items", { rule: "x" }],
    ["not an object", "x"],
    ["unknown outcome", { items: [item({ outcome: "merged" })] }],
    ["artist not a uuid", { items: [item({ artist: "../x" })] }],
    ["empty path", { items: [item({ path: "" })] }],
    ["bad version", { items: [item({ currentVersion: 0 })] }],
    ["text too long", { items: [item({ vaultText: "x".repeat(20_001) })] }],
    ["item not an object", { items: [1] }],
  ])("refuses %s", (_, body) => expect(importItems(body)).toBeNull());

  it("maps upload refusals and reasons to known codes only", () => {
    expect(uploadError("notAZip")).toBe("notAZip");
    expect(uploadError("busy")).toBe("busy");
    expect(isImportReason("badNoteId")).toBe(true);
    expect(uploadError("<script>")).toBe("failed");
    expect(uploadError(undefined)).toBe("failed");
    expect(isImportReason("unsafePath")).toBe(true);
    expect(isImportReason("A note has at most 10,000 characters.")).toBe(false);
    expect(isImportReason(null)).toBe(false);
  });
});

describe("readBytesCapped", () => {
  const req = (body: BodyInit | null, length?: string) =>
    new Request("http://x/", { method: "POST", body, headers: length ? { "content-length": length } : {} });

  it("returns the bytes within the cap and gives up beyond it", async () => {
    expect(Array.from((await readBytesCapped(req(new Uint8Array([1, 2, 3])), 3))!)).toEqual([1, 2, 3]);
    expect(await readBytesCapped(req(new Uint8Array([1, 2, 3, 4])), 3)).toBeNull();
    expect(await readBytesCapped(req("x", "999"), 3)).toBeNull();
    expect((await readBytesCapped(new Request("http://x/"), 3))!.length).toBe(0);
  });
});
