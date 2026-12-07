// Slices 4.3 and 4.4: the "Source data" and "Database" cards render what the API says, in English and Dutch, with the override box only
// after a refused import, the update button off while busy or without room, and the Docker Desktop caveat.
import { NextIntlClientProvider } from "next-intl";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it, vi } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import type { DataStatus, DatabaseStatus } from "@/lib/admin-ops";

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

const GiB = 1024 ** 3;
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
        availableBytes: 6 * GiB,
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
        availableBytes: 11 * GiB,
        checkedAt: "2026-12-09T06:00:00Z",
        checkError: "source_unavailable",
        advice: "update_available",
        lastImportError: "delete_guard",
      },
    ],
    disk: {
      probedAt: "2026-12-09T06:00:00Z",
      fresh: true,
      dataFreeBytes: 400 * GiB,
      dataTotalBytes: 1000 * GiB,
      databaseFreeBytes: null,
      databaseTotalBytes: null,
      shared: true,
      virtualDisk: true,
    },
    estimate: {
      sources: ["musicbrainz"],
      downloadBytes: 6 * GiB,
      filesBytes: 30 * GiB,
      databaseGrowthBytes: 20 * GiB,
      fits: true,
      requiredBytes: 50 * GiB,
      freeBytes: 400 * GiB,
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
                bytesDone: 1,
                bytesTotal: 4,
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
    expect(running).toContain("fetch:mbdump.tar.bz2");
    expect(running).toContain('value="0.25"');

    const tooBig = render(
      <SourceDataCard now={NOW} status={status({ estimate: { ...status().estimate, fits: false, freeBytes: GiB } })} />,
    );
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
    databaseBytes: 15 * GiB,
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
          bytesBefore: 900 * 1024 ** 2,
          bytesAfter: 400 * 1024 ** 2,
          estimatedBloatBytes: 500 * 1024 ** 2,
        },
      ],
      skipped: [{ index: "catalog.ix_big", bytes: 2 * GiB, estimatedBloatBytes: GiB, reason: "disk_space" }],
      droppedLeftovers: ["catalog.ix_ccnew"],
      thresholdPercent: 30,
      thresholdBytes: 64 * 1024 ** 2,
      warnings: [],
    },
    chainRunning: false,
    ...over,
  });

  it("shows size, the last run with what it did, and the button", () => {
    const html = render(<DatabaseCard status={db()} />);
    expect(html).toContain("Database size: 15.0 GB");
    expect(html).toContain("took 4 minutes");
    expect(html).toContain("12 tables vacuumed and analysed; 40 indexes checked, 1 rebuilt (threshold: 30 % bloat and at least 64.0 MB).");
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
          { index: "catalog.ix_a", bytes: GiB, estimatedBloatBytes: GiB / 2, reason: "database_disk_unknown" },
          { index: "catalog.ix_b", bytes: GiB, estimatedBloatBytes: GiB / 2, reason: "rebuild_failed" },
          { index: "catalog.ix_c", bytes: GiB, estimatedBloatBytes: GiB / 2, reason: "something_new" },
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
