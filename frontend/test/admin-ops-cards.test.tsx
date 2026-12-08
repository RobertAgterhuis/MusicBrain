// Slices 4.3 and 4.4: the "Source data" and "Database" cards render what the API says, in English and Dutch, with the override box only
// after a refused import, the update button off while busy or without room, and the Docker Desktop caveat.
import { NextIntlClientProvider } from "next-intl";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it, vi } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import type { DataStatus, DatabaseStatus, Job } from "@/lib/admin-ops";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), refresh: vi.fn() }),
  usePathname: () => "/en/admin",
  useSearchParams: () => new URLSearchParams(),
}));
vi.mock("@/app/[locale]/admin/actions", () => ({
  requestDataUpdate: vi.fn(),
  checkForUpdates: vi.fn(),
  runMaintenance: vi.fn(),
}));

const { SourceDataCard, OverrideNotice } = await import("@/components/admin/SourceDataCard");
const { DatabaseCard } = await import("@/components/admin/DatabaseCard");

/** Sizes read in decimal units (1 GB = 10^9 bytes), the same on every screen and in the worker's log. */
const GB = 1000 ** 3;
const MB = 1000 ** 2;
/** The server's render time: a day before the fixture's next check. */
const NOW = "2026-12-09T12:00:00Z";

function status(over: Partial<DataStatus> = {}): DataStatus {
  return {
    sources: [
      {
        source: "musicbrainz",
        installedVersion: "2026-12-02 00:22:34+00 (schema 31)",
        installedReleasedAt: "2026-12-02T00:22:34Z",
        importedAt: "2026-12-02T03:00:00Z",
        availableVersion: "20261209-001502",
        availableReleasedAt: "2026-12-09T00:15:02Z",
        availableBytes: 6 * GB,
        checkedAt: "2026-12-09T06:00:00Z",
        checkError: null,
        advice: "update_available",
        lastImportError: null,
      },
      {
        source: "wikimedia",
        installedVersion: "s",
        installedReleasedAt: "2026-12-01T00:00:00Z",
        importedAt: "2026-12-01T00:00:00Z",
        availableVersion: null,
        availableReleasedAt: null,
        availableBytes: null,
        checkedAt: null,
        checkError: null,
        advice: "up_to_date",
        lastImportError: null,
      },
      {
        source: "discogs",
        installedVersion: "20261101",
        installedReleasedAt: "2026-11-01T00:00:00Z",
        importedAt: "2026-11-05T00:00:00Z",
        availableVersion: "20261201",
        availableReleasedAt: "2026-12-01T00:00:00Z",
        availableBytes: 11 * GB,
        checkedAt: "2026-12-09T06:00:00Z",
        checkError: "source_unavailable",
        advice: "update_available",
        lastImportError: "delete_guard",
      },
    ],
    disk: {
      probedAt: "2026-12-09T06:00:00Z",
      fresh: true,
      dataFreeBytes: 400 * GB,
      dataTotalBytes: 1000 * GB,
      databaseFreeBytes: null,
      databaseTotalBytes: null,
      shared: true,
      virtualDisk: true,
    },
    estimate: {
      sources: ["musicbrainz"],
      downloadBytes: 6 * GB,
      filesBytes: 30 * GB,
      databaseGrowthBytes: 20 * GB,
      fits: true,
      requiredBytes: 50 * GB,
      freeBytes: 400 * GB,
      disk: "shared",
      lastDurationSeconds: 2 * 3600 + 5 * 60,
    },
    nextCheckAt: "2026-12-10T06:20:00Z",
    lastCheckAt: "2026-12-09T06:00:00Z",
    chain: null,
    chainRunning: false,
    guardFailures: [{ source: "discogs", version: "20261101" }],
    ...over,
  };
}

const render = (node: React.ReactNode, locale: "en" | "nl" = "en") =>
  renderToStaticMarkup(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : nl} timeZone="UTC">
      {node}
    </NextIntlClientProvider>,
  );

const attr = (html: string, testId: string, name: string) =>
  new RegExp(`data-testid="${testId}"[^>]*?${name}="([^"]*)"|${name}="([^"]*)"[^>]*?data-testid="${testId}"`).exec(html);

describe("SourceDataCard", () => {
  it("shows badges, sizes, the estimate, the duration last time and the Docker Desktop caveat", () => {
    const html = render(<SourceDataCard now={NOW} status={status()} />);
    expect(html).toContain("New data available");
    expect(html).toContain("Up to date");
    expect(html).toContain("6.0 GB");
    expect(html).toContain("Download 6.0 GB; needs 50.0 GB on the disk, 400.0 GB is free.");
    expect(html).toContain("Took about 2 hours 5 minutes last time.");
    expect(html).toContain("Sonstellation stays usable");
    expect(html).toContain("virtual disk");
    expect(html).toContain("The last check failed (source_unavailable)");
    expect(html).toContain("delete guard");
    expect(html).not.toContain('data-testid="allow-large-delete"'); // Discogs is not chosen
  });

  it("offers the override only when a refused source is chosen", () => {
    const html = render(<SourceDataCard now={NOW} status={status({ estimate: { ...status().estimate, sources: ["discogs"] } })} />);
    expect(html).toContain('data-testid="allow-large-delete"');
    expect(html).toContain("(Discogs 20261101)");
  });

  it("turns Update off while a chain runs or the update does not fit, and shows the chain", () => {
    const running = render(
      <SourceDataCard
        now={NOW}
        status={status({
          chainRunning: true,
          chain: {
            chainId: "c",
            state: "running",
            requestedBy: "Admin",
            createdAt: "2026-12-09T06:00:00Z",
            jobs: [
              {
                id: "j1",
                chainId: "c",
                chainOrder: 0,
                kind: "download",
                source: "musicbrainz",
                state: "running",
                step: "fetch:mbdump.tar.bz2",
                bytesDone: 2 * GB,
                bytesTotal: 8 * GB,
                rows: 0,
                attempt: 1,
                errorCode: null,
                requestedBy: "Admin",
                createdAt: "2026-12-09T06:00:00Z",
                startedAt: "2026-12-09T06:00:00Z",
                finishedAt: null,
                cancelRequested: false,
              },
            ],
          },
        })}
      />,
    );
    expect(running).toMatch(/<button[^>]*disabled=""[^>]*data-testid="update-now"/);
    // Clean-install rehearsal: the step in words (the raw id stays as data), the phase, and the bytes in the unit of every other screen.
    expect(running).toContain("Download and unpack · MusicBrainz");
    expect(running).toContain("Downloading mbdump.tar.bz2");
    expect(running).toContain('data-step="fetch:mbdump.tar.bz2"');
    expect(running).toContain(">downloading<");
    expect(running).toContain('value="0.25"');
    expect(running).toContain("2.0 GB of 8.0 GB");
    expect(running).not.toContain('data-testid="job-busy"');
  });

  it("names what a job is doing in every phase, and shows a moving band instead of a bar when a step has no percentage", () => {
    const chainWith = (jobs: Partial<Job>[], locale: "en" | "nl" = "en") =>
      render(
        <SourceDataCard
          now={NOW}
          status={status({
            chainRunning: true,
            chain: {
              chainId: "c",
              state: "running",
              requestedBy: "Admin",
              createdAt: "2026-12-09T06:00:00Z",
              jobs: jobs.map((over, i) => ({
                id: `j${i}`,
                chainId: "c",
                chainOrder: i,
                kind: "import",
                source: "discogs",
                state: "running",
                step: null,
                bytesDone: 0,
                bytesTotal: null,
                rows: 0,
                attempt: 1,
                errorCode: null,
                requestedBy: "Admin",
                createdAt: "2026-12-09T06:00:00Z",
                startedAt: "2026-12-09T06:00:00Z",
                finishedAt: null,
                cancelRequested: false,
                ...over,
              })),
            },
          })}
        />,
        locale,
      );

    // The download job's bar starts again when it unpacks: the row says so.
    const unpacking = chainWith([
      { kind: "download", source: "musicbrainz", step: "extract:mbdump.tar.bz2", bytesDone: 0, bytesTotal: 8 * GB },
    ]);
    expect(unpacking).toContain(">unpacking<");
    expect(unpacking).toContain("Unpacking mbdump.tar.bz2");
    expect(unpacking).toContain("0.0 GB of 8.0 GB");
    expect(chainWith([{ kind: "download", source: "discogs", step: "verify:d.xml.gz", bytesTotal: GB }])).toContain(">checking<");
    expect(chainWith([{ kind: "download", source: "discogs", step: "verify:d.xml.gz", bytesTotal: GB }])).toContain("Download · Discogs");

    // Reading the dump has a percentage (nine silent minutes in the rehearsal) …
    const reading = chainWith([{ step: "import:stage", bytesDone: 5.7 * GB, bytesTotal: 11.4 * GB }]);
    expect(reading).toContain("Reading the downloaded files");
    expect(reading).toContain('value="0.5"');
    expect(reading).toContain("5.7 GB of 11.4 GB");
    // … and the set-based stages do not: a label and a band that moves, never a bar frozen at the last value.
    const applying = chainWith([{ step: "import:apply" }]);
    expect(applying).toContain("Writing the changes");
    expect(applying).toContain('data-testid="job-busy"');
    expect(applying).toContain("working, no percentage for this step");
    expect(applying).not.toContain("<progress");
    expect(applying).not.toContain(">import:apply<");

    // Maintenance counts tables in the same two numbers: a bar, but never "3 B of 12 B".
    const vacuum = chainWith([{ kind: "maintenance", source: null, step: "vacuum:catalog.relation", bytesDone: 3, bytesTotal: 12 }]);
    expect(vacuum).toContain("Cleaning up catalog.relation");
    expect(vacuum).toContain('value="0.25"');
    expect(vacuum).not.toMatch(/\d B of/);
    expect(vacuum).toContain(">3 of 12<");

    // The Wikimedia fetch (the owner's install: 32 minutes without movement): the phase in words, a bar, and artists or pages.
    const texts = chainWith([
      { kind: "download", source: "wikimedia", step: "wikimedia:texts", bytesDone: 7508, bytesTotal: 15016, rows: 10000 },
    ]);
    expect(texts).toContain("Download · Wikimedia");
    expect(texts).toContain("Fetching the texts from Wikipedia");
    expect(texts).toContain('value="0.5"');
    expect(texts).toContain(">7,508 of 15,016 pages<");
    expect(texts).not.toMatch(/\d k?B of/);
    const links = chainWith(
      [{ kind: "download", source: "wikimedia", step: "wikimedia:sitelinks", bytesDone: 2500, bytesTotal: 10000 }],
      "nl",
    );
    expect(links).toContain("De Wikipedia-pagina’s van de artiesten opzoeken");
    expect(links).toContain(">2.500 van 10.000 artiesten<");
    const influences = chainWith([{ kind: "download", source: "wikimedia", step: "wikimedia:influences" }]);
    expect(influences).toContain("Asking Wikidata who influenced whom");
    expect(influences).toContain('data-testid="job-busy"');

    // A step this version does not know shows as it came.
    expect(chainWith([{ step: "import:quantum" }])).toContain(">import:quantum<");

    const dutch = chainWith([{ step: "import:project" }, { kind: "download", source: "musicbrainz", state: "queued" }], "nl");
    expect(dutch).toContain("Artiesten en verbindingen koppelen");
    expect(dutch).toContain("bezig, geen percentage voor deze stap");
    expect(dutch).toContain("Downloaden en uitpakken · MusicBrainz");

    const tooBig = render(<SourceDataCard now={NOW} status={status({ estimate: { ...status().estimate, fits: false, freeBytes: GB } })} />);
    expect(tooBig).toMatch(/<button[^>]*disabled=""[^>]*data-testid="update-now"/);
    expect(tooBig).toContain("Not enough room");
    expect(attr(tooBig, "update-estimate", "data-fits")?.slice(1).find(Boolean)).toBe("false");
  });

  it("renders in Dutch with Dutch number notation", () => {
    const html = render(<SourceDataCard now={NOW} status={status()} />, "nl");
    expect(html).toContain("Nieuwe data beschikbaar");
    expect(html).toContain("6,0 GB");
    expect(html).toContain("Duurde de vorige keer ongeveer 2 uur 5 minuten.");
  });

  it("names the next check only when it lies ahead; a check that is due waits for the worker", () => {
    const ahead = render(<SourceDataCard now={NOW} status={status()} />);
    expect(ahead).toContain("next check around");
    expect(ahead).not.toContain("as soon as the worker runs");
    const due = render(<SourceDataCard now={NOW} status={status({ nextCheckAt: "1970-01-01T00:00:00Z" })} />);
    expect(due).toContain("next check as soon as the worker runs");
    expect(due).not.toContain("1970");
    const dutch = render(<SourceDataCard now={NOW} status={status({ nextCheckAt: "1970-01-01T00:00:00Z" })} />, "nl");
    expect(dutch).toContain("volgende controle zodra de worker draait");
  });

  it("says when the worker has not reported its disks", () => {
    expect(render(<SourceDataCard now={NOW} status={status({ disk: null })} />)).toContain("Is the worker running?");
    const stale = render(<SourceDataCard now={NOW} status={status({ disk: { ...status().disk!, fresh: false } })} />);
    expect(stale).toContain("the worker has not reported since");
  });
});

describe("the guard override names the release it is for (review M1)", () => {
  const chosen = () => status({ estimate: { ...status().estimate, sources: ["discogs"] } });

  it("in the box and in the confirmation, English and Dutch", () => {
    const html = render(<SourceDataCard now={NOW} status={chosen()} />);
    expect(html).toContain("(Discogs 20261101)");
    // Not ticked yet: the confirmation says the guard stays on for that release.
    expect(html).toContain("The delete guard stays on: Discogs 20261101 was refused before");
    const ticked = render(<OverrideNotice lift releases="Discogs 20261101" />);
    expect(ticked).toContain('data-lifted="true"');
    expect(ticked).toContain("The delete guard is lifted only for Discogs 20261101. If a newer release has been published since");
    expect(render(<OverrideNotice lift releases="Discogs 20261101" />, "nl")).toContain(
      "De verwijderbeveiliging wordt alleen opgeheven voor Discogs 20261101",
    );
    expect(render(<SourceDataCard now={NOW} status={chosen()} />, "nl")).toContain("De verwijderbeveiliging blijft aan: Discogs 20261101");
  });

  it("says nothing of it when no chosen source was refused", () => {
    const html = render(<SourceDataCard now={NOW} status={status()} />);
    expect(html).not.toContain("The delete guard");
    expect(html).not.toContain('data-testid="allow-large-delete"');
  });
});

describe("DatabaseCard", () => {
  const db = (over: Partial<DatabaseStatus> = {}): DatabaseStatus => ({
    databaseBytes: 15 * GB,
    disk: status().disk,
    lastMaintenance: {
      jobId: "m",
      state: "succeeded",
      errorCode: null,
      requestedBy: "Sonstellation (daily check)",
      startedAt: "2026-12-09T06:00:00Z",
      finishedAt: "2026-12-09T06:04:00Z",
      durationMilliseconds: 240000,
      tablesVacuumed: 12,
      indexesEstimated: 40,
      rebuilt: [
        {
          index: "catalog.ix_relation_source",
          bytesBefore: 900 * MB,
          bytesAfter: 400 * MB,
          estimatedBloatBytes: 500 * MB,
        },
      ],
      skipped: [{ index: "catalog.ix_big", bytes: 2 * GB, estimatedBloatBytes: GB, reason: "disk_space" }],
      droppedLeftovers: ["catalog.ix_ccnew"],
      thresholdPercent: 30,
      thresholdBytes: 64 * 1024 ** 2, // the rule's own value, 64 MiB
      warnings: [],
    },
    chainRunning: false,
    ...over,
  });

  it("shows size, the last run with what it did, and the button", () => {
    const html = render(<DatabaseCard status={db()} />);
    expect(html).toContain("Database size: 15.0 GB");
    expect(html).toContain("took 4 minutes");
    expect(html).toContain("12 tables vacuumed and analysed; 40 indexes checked, 1 rebuilt (threshold: 30 % bloat and at least 67.1 MB).");
    expect(html).toContain("rebuilt: 900.0 MB → 400.0 MB");
    expect(html).toContain("not enough free disk");
    expect(html).toContain("Removed 1 leftover of an interrupted rebuild.");
    expect(html).not.toMatch(/<button[^>]*disabled=""[^>]*data-testid="run-maintenance"/);
  });

  it("shows the run's warnings and why an index was skipped (review M2, L1, L2); Dutch too", () => {
    const run = db().lastMaintenance!;
    const withWarnings = db({
      lastMaintenance: {
        ...run,
        skipped: [
          { index: "catalog.ix_a", bytes: GB, estimatedBloatBytes: GB / 2, reason: "database_disk_unknown" },
          { index: "catalog.ix_b", bytes: GB, estimatedBloatBytes: GB / 2, reason: "rebuild_failed" },
          { index: "catalog.ix_c", bytes: GB, estimatedBloatBytes: GB / 2, reason: "something_new" },
        ],
        warnings: [
          { code: "suspect_index_name", subject: "catalog.ix_old_ccnew" },
          { code: "database_disk_unknown", subject: null },
          { code: "rebuild_failed", subject: "catalog.ix_b" },
          { code: "something_new", subject: null },
        ],
      },
    });
    const html = render(<DatabaseCard status={withWarnings} />);
    expect(html).toContain('data-testid="maintenance-warnings"');
    expect(html).toContain("<code>catalog.ix_old_ccnew</code> is a valid index named like the copy of an interrupted rebuild");
    expect(html).toContain("No index was rebuilt: the worker does not know the database’s disk (Worker__DatabaseDiskPath)");
    expect(html).toContain("<code>catalog.ix_b</code> could not be rebuilt");
    expect(html).toContain("Warning something_new");
    expect(html).toContain("the database’s disk is not known");
    expect(html).toContain("the rebuild failed");
    expect(html).toContain("not rebuilt (1.0 GB): something_new");
    const dutch = render(<DatabaseCard status={withWarnings} />, "nl");
    expect(dutch).toContain("Geen index opnieuw opgebouwd");
    expect(render(<DatabaseCard status={db()} />)).not.toContain('data-testid="maintenance-warnings"');
  });

  it("says when it never ran and turns the button off while a chain runs; Dutch too", () => {
    const html = render(<DatabaseCard status={db({ lastMaintenance: null, chainRunning: true })} />, "nl");
    expect(html).toContain("Nog niet gedraaid.");
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*data-testid="run-maintenance"/);
  });
});
