import { describe, expect, it } from "vitest";
import { accountOutcome, exportOutcome, vaultFileName } from "@/lib/vault";

describe("vaultFileName (FR-096)", () => {
  it("keeps the API's slug name", () => {
    expect(vaultFileName("attachment; filename=sonstellation-seattle-roots.zip; filename*=UTF-8''sonstellation-seattle-roots.zip")).toBe(
      "sonstellation-seattle-roots.zip",
    );
    expect(vaultFileName('attachment; filename="sonstellation-a.zip"')).toBe("sonstellation-a.zip");
  });

  it("falls back for anything that is not a plain slug", () => {
    for (const bad of [
      null,
      "",
      "attachment",
      'attachment; filename="../x.zip"',
      'attachment; filename="a\r\nb.zip"',
      'attachment; filename="A.zip"',
      'attachment; filename="x.exe"',
    ]) {
      expect(vaultFileName(bad)).toBe("sonstellation-vault.zip");
    }
    expect(vaultFileName(`attachment; filename="${"a".repeat(92)}.zip"`)).toBe("sonstellation-vault.zip");
  });
});

describe("exportOutcome", () => {
  it("accepts only the known outcomes", () => {
    expect(exportOutcome("failed")).toBe("failed");
    expect(exportOutcome("notFound")).toBe("notFound");
    expect(exportOutcome("signedOut")).toBe("signedOut");
    expect(exportOutcome("done")).toBeNull();
    expect(exportOutcome(undefined)).toBeNull();
  });
});

describe("accountOutcome (NFR-06)", () => {
  it("knows the three messages and nothing else", () => {
    expect(accountOutcome("signedOut")).toBe("signedOut");
    expect(accountOutcome("failed")).toBe("failed");
    expect(accountOutcome("unconfirmed")).toBe("unconfirmed");
    expect(accountOutcome("lastAdministrator")).toBe("lastAdministrator");
    expect(accountOutcome("<script>")).toBeNull();
    expect(accountOutcome(undefined)).toBeNull();
  });
});
