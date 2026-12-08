// Clean-install rehearsal (slice 4.6): what a job is doing, in words. The worker reports a step id per job ("import:stage",
// "extract:mbdump.tar.bz2"); the setup screen and the admin card showed that raw id. Pure helpers (no React): the id → a message key, the
// phase of a download job (it also verifies and, for MusicBrainz, unpacks), and what a job's progress counts.

export type StepKey =
  | "resolve"
  | "diskCheck"
  | "fetchFile"
  | "verifyFile"
  | "extractFile"
  | "wikimediaArtists"
  | "wikimediaFetch"
  | "wikimediaInfluences"
  | "wikimediaSitelinks"
  | "wikimediaTexts"
  | "importStart"
  | "importStage"
  | "importPrepare"
  | "importProject"
  | "importDerive"
  | "importApply"
  | "importAnalyse"
  | "importFinalise"
  | "leftovers"
  | "vacuumTable"
  | "estimate"
  | "reindexIndex"
  | "checkSource"
  | "done";

/** A known step: its message key under `jobs.steps`, and the file, table, index or source it names (`{name}` in the message). */
export interface StepLabel {
  key: StepKey;
  name: string;
}

type JobLike = { kind: string; source?: string | null; state: string; step?: string | null };

const PLAIN: Record<string, Record<string, StepKey>> = {
  download: {
    resolve: "resolve",
    "disk-check": "diskCheck",
    artists: "wikimediaArtists",
    // A worker from before D-56 reported the whole Wikimedia fetch as one step; since then each phase is its own, with a counter.
    fetch: "wikimediaFetch",
    "wikimedia:influences": "wikimediaInfluences",
    "wikimedia:sitelinks": "wikimediaSitelinks",
    "wikimedia:texts": "wikimediaTexts",
    done: "done",
  },
  import: {
    import: "importStart",
    "import:stage": "importStage",
    "import:prepare": "importPrepare",
    "import:project": "importProject",
    "import:derive": "importDerive",
    "import:apply": "importApply",
    "import:analyse": "importAnalyse",
    "import:finalise": "importFinalise",
    done: "done",
  },
  maintenance: { leftovers: "leftovers", estimate: "estimate", done: "done" },
  "update-check": { done: "done" },
};

const NAMED: Record<string, Record<string, StepKey>> = {
  download: { fetch: "fetchFile", verify: "verifyFile", extract: "extractFile" },
  maintenance: { vacuum: "vacuumTable", reindex: "reindexIndex" },
  "update-check": { check: "checkSource" },
};

const SOURCE_NAMES: Record<string, string> = { musicbrainz: "MusicBrainz", wikimedia: "Wikimedia", discogs: "Discogs" };

/**
 * The label of a step id for a job of this kind, or null for an id this version does not know (a newer worker): the caller then shows the
 * raw id, which is still better than nothing. Ids are `<step>` or `<step>:<name>`; the same word can mean different things per kind
 * (`fetch` is the Wikimedia download, `fetch:<file>` one file of a dump).
 */
export function stepLabel(kind: string, step: string | null | undefined): StepLabel | null {
  if (!step) return null;
  const plain = entry(entry(PLAIN, kind) ?? {}, step);
  if (plain) return { key: plain, name: "" };
  const colon = step.indexOf(":");
  if (colon <= 0 || colon === step.length - 1) return null;
  const named = entry(entry(NAMED, kind) ?? {}, step.slice(0, colon));
  if (!named) return null;
  const name = step.slice(colon + 1);
  return { key: named, name: named === "checkSource" ? (entry(SOURCE_NAMES, name) ?? name) : name };
}

/** A table's own entry only: "constructor" and "__proto__" are not steps. */
function entry<T>(table: Record<string, T>, key: string): T | undefined {
  return Object.hasOwn(table, key) ? table[key] : undefined;
}

export type JobPhase = "downloading" | "checking" | "unpacking";

/**
 * What a running download job is doing now. One job downloads, checks the files against their published checksums and — for MusicBrainz —
 * unpacks them, and its bar starts again for each: without the phase a bar that jumps back to 0 under "Download" reads as a restart.
 */
export function jobPhase(job: JobLike): JobPhase | null {
  if (job.kind !== "download" || job.state !== "running") return null;
  const key = stepLabel(job.kind, job.step)?.key;
  if (key === "fetchFile" || key === "wikimediaFetch" || (key && Object.hasOwn(WIKIMEDIA_UNITS, key))) return "downloading";
  if (key === "verifyFile") return "checking";
  return key === "extractFile" ? "unpacking" : null;
}

/** Whether a download job also unpacks what it downloads: only the MusicBrainz archives (Discogs is read compressed; Wikimedia is a snapshot). */
export function unpacks(job: Pick<JobLike, "kind" | "source">): boolean {
  return job.kind === "download" && job.source === "musicbrainz";
}

/** The phases of a Wikimedia fetch and what each counts; the influence query is one request and counts nothing. */
const WIKIMEDIA_UNITS: Partial<Record<StepKey, CountedUnit | null>> = {
  wikimediaInfluences: null,
  wikimediaSitelinks: "artists",
  wikimediaTexts: "pages",
};

export type CountedUnit = "artists" | "pages";

/**
 * What a job's done/total counts: bytes for downloads and imports, things for every other kind (maintenance reports "table 3 of 12" in
 * the same pair of numbers, which must never read as "3 B of 12 B") and for the Wikimedia fetch, which counts artists and pages.
 */
export function progressMeasure(job: Pick<JobLike, "kind" | "step">): "bytes" | "items" {
  if (job.kind !== "download" && job.kind !== "import") return "items";
  const key = stepLabel(job.kind, job.step)?.key;
  return key && Object.hasOwn(WIKIMEDIA_UNITS, key) ? "items" : "bytes";
}

/** The things a counting step counts, when the screen can name them ("2,500 of 10,000 artists"); null for bytes and for plain counts. */
export function countedUnit(job: Pick<JobLike, "kind" | "step">): CountedUnit | null {
  const key = stepLabel(job.kind, job.step)?.key;
  return (key && WIKIMEDIA_UNITS[key]) || null;
}
