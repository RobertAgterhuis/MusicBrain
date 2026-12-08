// Clean-install rehearsal (slice 4.6): the screens showed the worker's raw step id ("import:stage") and one bar that started again under
// "Download MusicBrainz" when the unpacking began.
import { describe, expect, it } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { countedUnit, jobPhase, progressMeasure, stepLabel, unpacks, type StepKey } from "@/lib/job-steps";

describe("stepLabel", () => {
  it("names every stage of an import, the long file-reading one and the set-based ones", () => {
    const keys = [
      "import",
      "import:stage",
      "import:prepare",
      "import:project",
      "import:derive",
      "import:apply",
      "import:analyse",
      "import:finalise",
      "done",
    ].map((step) => stepLabel("import", step)?.key);
    expect(keys).toEqual([
      "importStart",
      "importStage",
      "importPrepare",
      "importProject",
      "importDerive",
      "importApply",
      "importAnalyse",
      "importFinalise",
      "done",
    ]);
  });

  it("names the three phases of a Wikimedia fetch (the owner's install: 32 minutes under one step)", () => {
    expect(stepLabel("download", "wikimedia:influences")).toEqual({ key: "wikimediaInfluences", name: "" });
    expect(stepLabel("download", "wikimedia:sitelinks")).toEqual({ key: "wikimediaSitelinks", name: "" });
    expect(stepLabel("download", "wikimedia:texts")).toEqual({ key: "wikimediaTexts", name: "" });
    expect(stepLabel("download", "wikimedia:quantum")).toBeNull();
    expect(stepLabel("import", "wikimedia:texts")).toBeNull();
  });

  it("names the steps of a download with the file they are about", () => {
    expect(stepLabel("download", "resolve")).toEqual({ key: "resolve", name: "" });
    expect(stepLabel("download", "disk-check")).toEqual({ key: "diskCheck", name: "" });
    expect(stepLabel("download", "fetch:mbdump.tar.bz2")).toEqual({ key: "fetchFile", name: "mbdump.tar.bz2" });
    expect(stepLabel("download", "verify:mbdump-derived.tar.bz2")).toEqual({ key: "verifyFile", name: "mbdump-derived.tar.bz2" });
    expect(stepLabel("download", "extract:mbdump.tar.bz2")).toEqual({ key: "extractFile", name: "mbdump.tar.bz2" });
    // The same word without a file is the Wikimedia snapshot.
    expect(stepLabel("download", "fetch")).toEqual({ key: "wikimediaFetch", name: "" });
    expect(stepLabel("download", "artists")).toEqual({ key: "wikimediaArtists", name: "" });
  });

  it("names maintenance and update-check steps, keeping a name that itself holds a colon or a dot", () => {
    expect(stepLabel("maintenance", "leftovers")?.key).toBe("leftovers");
    expect(stepLabel("maintenance", "vacuum:catalog.relation")).toEqual({ key: "vacuumTable", name: "catalog.relation" });
    expect(stepLabel("maintenance", "reindex:catalog.ix_a:b")).toEqual({ key: "reindexIndex", name: "catalog.ix_a:b" });
    expect(stepLabel("maintenance", "estimate")?.key).toBe("estimate");
    expect(stepLabel("update-check", "check:musicbrainz")).toEqual({ key: "checkSource", name: "MusicBrainz" });
    expect(stepLabel("update-check", "check:somethingnew")).toEqual({ key: "checkSource", name: "somethingnew" });
  });

  it("is null for an id it does not know, so the caller shows the raw id", () => {
    expect(stepLabel("import", "import:quantum")).toBeNull();
    expect(stepLabel("import", "fetch:mbdump.tar.bz2")).toBeNull(); // a download's step on another kind
    expect(stepLabel("download", "import:stage")).toBeNull();
    expect(stepLabel("probe", "disk")).toBeNull();
    expect(stepLabel("download", "fetch:")).toBeNull();
    expect(stepLabel("download", ":x")).toBeNull();
    expect(stepLabel("download", "")).toBeNull();
    expect(stepLabel("download", null)).toBeNull();
    expect(stepLabel("download", undefined)).toBeNull();
    // Names that exist on every object are not steps or kinds.
    expect(stepLabel("download", "constructor")).toBeNull();
    expect(stepLabel("download", "toString:x")).toBeNull();
    expect(stepLabel("__proto__", "resolve")).toBeNull();
    expect(stepLabel("update-check", "check:constructor")).toEqual({ key: "checkSource", name: "constructor" });
  });

  it("has a message in both languages for every key it can return, with {name} exactly where a name is given", () => {
    const named: StepKey[] = ["fetchFile", "verifyFile", "extractFile", "vacuumTable", "reindexIndex", "checkSource"];
    const plain: StepKey[] = [
      "resolve",
      "diskCheck",
      "wikimediaArtists",
      "wikimediaFetch",
      "wikimediaInfluences",
      "wikimediaSitelinks",
      "wikimediaTexts",
      "importStart",
      "importStage",
      "importPrepare",
      "importProject",
      "importDerive",
      "importApply",
      "importAnalyse",
      "importFinalise",
      "leftovers",
      "estimate",
      "done",
    ];
    for (const messages of [en, nl]) {
      const steps: Record<string, string> = messages.jobs.steps;
      expect(Object.keys(steps).sort()).toEqual([...named, ...plain].sort());
      for (const key of named) expect(steps[key]).toContain("{name}");
      for (const key of plain) expect(steps[key]).not.toContain("{");
    }
  });
});

describe("jobPhase", () => {
  const download = (step: string | null, state = "running") => ({ kind: "download", source: "musicbrainz", state, step });

  it("says whether a running download job is downloading, checking or unpacking", () => {
    expect(jobPhase(download("fetch:mbdump.tar.bz2"))).toBe("downloading");
    expect(jobPhase(download("verify:mbdump.tar.bz2"))).toBe("checking");
    expect(jobPhase(download("extract:mbdump.tar.bz2"))).toBe("unpacking");
    expect(jobPhase({ kind: "download", source: "wikimedia", state: "running", step: "fetch" })).toBe("downloading");
    for (const step of ["wikimedia:influences", "wikimedia:sitelinks", "wikimedia:texts"])
      expect(jobPhase({ kind: "download", source: "wikimedia", state: "running", step })).toBe("downloading");
  });

  it("has no phase before the first file, when the job does not run, or for another kind", () => {
    expect(jobPhase(download("resolve"))).toBeNull();
    expect(jobPhase(download("disk-check"))).toBeNull();
    expect(jobPhase(download(null))).toBeNull();
    expect(jobPhase(download("extract:mbdump.tar.bz2", "succeeded"))).toBeNull();
    expect(jobPhase(download("fetch:mbdump.tar.bz2", "queued"))).toBeNull();
    expect(jobPhase({ kind: "import", source: "musicbrainz", state: "running", step: "import:stage" })).toBeNull();
  });

  it("has a word in both languages for every phase", () => {
    for (const messages of [en, nl]) expect(Object.keys(messages.jobs.phases).sort()).toEqual(["checking", "downloading", "unpacking"]);
  });
});

describe("unpacks and progressMeasure", () => {
  it("knows that only the MusicBrainz download unpacks", () => {
    expect(unpacks({ kind: "download", source: "musicbrainz" })).toBe(true);
    expect(unpacks({ kind: "download", source: "discogs" })).toBe(false);
    expect(unpacks({ kind: "download", source: "wikimedia" })).toBe(false);
    expect(unpacks({ kind: "import", source: "musicbrainz" })).toBe(false);
  });

  it("counts bytes for downloads and imports and things for the rest", () => {
    expect(progressMeasure({ kind: "download" })).toBe("bytes");
    expect(progressMeasure({ kind: "import" })).toBe("bytes");
    expect(progressMeasure({ kind: "maintenance" })).toBe("items");
    expect(progressMeasure({ kind: "update-check" })).toBe("items");
  });

  it("counts artists and pages, not bytes, while Wikimedia is fetched", () => {
    const wikimedia = (step: string | null) => ({ kind: "download", source: "wikimedia", step });
    expect(progressMeasure(wikimedia("wikimedia:sitelinks"))).toBe("items");
    expect(progressMeasure(wikimedia("wikimedia:texts"))).toBe("items");
    expect(progressMeasure(wikimedia("wikimedia:influences"))).toBe("items");
    expect(progressMeasure(wikimedia("artists"))).toBe("bytes");
    expect(progressMeasure({ kind: "download", step: "fetch:mbdump.tar.bz2" })).toBe("bytes");
    expect(countedUnit(wikimedia("wikimedia:sitelinks"))).toBe("artists");
    expect(countedUnit(wikimedia("wikimedia:texts"))).toBe("pages");
    expect(countedUnit(wikimedia("wikimedia:influences"))).toBeNull();
    expect(countedUnit({ kind: "maintenance", step: "vacuum:catalog.relation" })).toBeNull();
    expect(countedUnit({ kind: "import", step: "wikimedia:texts" })).toBeNull();
    for (const messages of [en, nl]) {
      expect(Object.keys(messages.jobs.counted).sort()).toEqual(["artists", "pages"]);
      for (const text of Object.values(messages.jobs.counted)) expect(text).toMatch(/\{done\}.*\{total\}/);
    }
  });
});
