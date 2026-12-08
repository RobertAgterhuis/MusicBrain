// Clean-install rehearsal (slice 4.6), the import step of the setup screen: the Discogs import sat nine minutes under "Step: import:stage"
// without a percentage, "Download MusicBrainz" started its bar again for the unpacking, and a waiting download read "0 byte of 8.3 GB".
import { NextIntlClientProvider } from "next-intl";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { JobRow, useJobLabel } from "@/components/setup/SetupWizard";
import type { SetupJob } from "@/lib/setup-server";

const GB = 1000 ** 3;

const job = (over: Partial<SetupJob>): SetupJob =>
  ({
    id: "j",
    kind: "download",
    source: "musicbrainz",
    state: "running",
    step: null,
    bytesDone: 0,
    bytesTotal: null,
    rows: 0,
    ...over,
  }) as SetupJob;

function Row({ job: j, locale, speed = null }: { job: SetupJob; locale: string; speed?: number | null }) {
  const label = useJobLabel();
  return <JobRow job={j} label={label(j, true)} locale={locale} speed={speed} />;
}

const render = (j: SetupJob, locale: "en" | "nl" = "en", speed: number | null = null) =>
  renderToStaticMarkup(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : nl} timeZone="UTC">
      <Row job={j} locale={locale} speed={speed} />
    </NextIntlClientProvider>,
  );

describe("setup JobRow", () => {
  it("says which phase a download job is in, so a bar that starts again is not read as a restart", () => {
    const downloading = render(job({ step: "fetch:mbdump.tar.bz2", bytesDone: 4.15 * GB, bytesTotal: 8.3 * GB }), "en", 15_000_000);
    expect(downloading).toContain("Download and unpack MusicBrainz · Downloading");
    expect(downloading).toContain("Step: Downloading mbdump.tar.bz2");
    expect(downloading).toContain('value="50"');
    expect(downloading).toContain("4.2 GB of 8.3 GB · 15.0 MB/s · about 5 minutes left");

    const unpacking = render(job({ step: "extract:mbdump.tar.bz2", bytesDone: 0, bytesTotal: 8.3 * GB }));
    expect(unpacking).toContain("Download and unpack MusicBrainz · Unpacking");
    expect(unpacking).toContain("Step: Unpacking mbdump.tar.bz2");
    // The unit of the total, never "0 byte of 8.3 GB".
    expect(unpacking).toContain("0.0 GB of 8.3 GB");

    expect(render(job({ step: "verify:mbdump.tar.bz2", bytesTotal: GB }))).toContain("Download and unpack MusicBrainz · Checking");
    // Discogs is read compressed: its download job does not unpack.
    const discogs = render(job({ source: "discogs", step: "fetch:discogs_20261201_releases.xml.gz", bytesTotal: GB }));
    expect(discogs).toContain("Download Discogs · Downloading");
    expect(discogs).not.toContain("unpack");
    // No phase once it is done or before it runs.
    expect(render(job({ state: "succeeded", step: "done", bytesDone: GB, bytesTotal: GB }))).not.toContain(" · ");
    expect(render(job({ state: "queued" }))).toContain(">Download and unpack MusicBrainz<");
  });

  it("shows a percentage while an import reads its files and a moving band in the stages that have none", () => {
    const reading = render(job({ kind: "import", source: "discogs", step: "import:stage", bytesDone: 2.85 * GB, bytesTotal: 11.4 * GB }));
    expect(reading).toContain("Step: Reading the downloaded files");
    expect(reading).toContain('value="25"');
    expect(reading).toContain("2.9 GB of 11.4 GB");
    expect(reading).not.toContain('data-testid="setup-job-busy"');

    for (const [step, words] of [
      ["import:prepare", "Preparing what was read"],
      ["import:project", "Matching artists and connections"],
      ["import:derive", "Deriving connections"],
      ["import:apply", "Writing the changes"],
      ["import:analyse", "Updating the database statistics"],
      ["import:finalise", "Finishing"],
    ] as const) {
      const html = render(job({ kind: "import", source: "musicbrainz", step }));
      expect(html).toContain(`Step: ${words}`);
      expect(html).toContain('data-testid="setup-job-busy"');
      expect(html).toContain('role="progressbar"');
      expect(html).not.toContain("aria-valuenow"); // indeterminate for assistive technology too
      expect(html).toContain("Working. This step cannot show a percentage.");
      expect(html).not.toContain("<progress");
      expect(html).not.toContain(`Step: ${step}`);
    }
  });

  it("falls back to the raw id for a step it does not know, and keeps the id as data for a known one", () => {
    expect(render(job({ kind: "import", step: "import:quantum" }))).toContain("Step: import:quantum");
    expect(render(job({ kind: "import", step: "import:apply" }))).toContain('data-step="import:apply"');
  });

  it("counts tables for maintenance instead of calling them bytes, and shows the rows of a finished import", () => {
    const vacuum = render(
      job({ kind: "maintenance", source: null, step: "vacuum:catalog.relation", bytesDone: 3, bytesTotal: 12 }),
      "en",
      5,
    );
    expect(vacuum).toContain("Database maintenance");
    expect(vacuum).toContain("Step: Cleaning up catalog.relation");
    expect(vacuum).toContain("3 of 12");
    expect(vacuum).not.toMatch(/\d k?B\b/);
    expect(vacuum).toContain(">3 of 12<"); // no speed, no time left

    const imported = render(job({ kind: "import", state: "succeeded", step: "done", rows: 1234 }));
    expect(imported).toContain("1,234 rows");
    expect(imported).not.toContain("Step:");
  });

  it("shows where a Wikimedia fetch is: the phase in words, a percentage, and artists or pages instead of bytes", () => {
    const wikimedia = (over: Partial<SetupJob>) => job({ source: "wikimedia", rows: 10000, ...over });
    const links = render(wikimedia({ step: "wikimedia:sitelinks", bytesDone: 2500, bytesTotal: 10000 }), "en", 50);
    expect(links).toContain("Download Wikimedia · Downloading");
    expect(links).toContain("Step: Looking up the Wikipedia pages of the artists");
    expect(links).toContain('value="25"');
    expect(links).toContain(">2,500 of 10,000 artists<"); // no bytes, no speed, no time left
    const texts = render(wikimedia({ step: "wikimedia:texts", bytesDone: 7508, bytesTotal: 15016 }));
    expect(texts).toContain("Step: Fetching the texts from Wikipedia");
    expect(texts).toContain('value="50"');
    expect(texts).toContain(">7,508 of 15,016 pages<");
    expect(texts).not.toMatch(/\d k?B\b/);
    // One query without a counter: the moving band.
    const influences = render(wikimedia({ step: "wikimedia:influences", bytesDone: 0, bytesTotal: null }));
    expect(influences).toContain("Step: Asking Wikidata who influenced whom");
    expect(influences).toContain('data-testid="setup-job-busy"');
    expect(render(wikimedia({ step: "wikimedia:texts", bytesDone: 7508, bytesTotal: 15016 }), "nl")).toContain(
      ">7.508 van 15.016 pagina’s<",
    );
    expect(render(wikimedia({ step: "wikimedia:sitelinks", bytesDone: 2500, bytesTotal: 10000 }), "nl")).toContain(
      "Stap: De Wikipedia-pagina’s van de artiesten opzoeken",
    );
  });

  it("reads the same in Dutch, with Dutch number notation", () => {
    const html = render(job({ step: "extract:mbdump.tar.bz2", bytesDone: 4.15 * GB, bytesTotal: 8.3 * GB }), "nl");
    expect(html).toContain("MusicBrainz downloaden en uitpakken · Uitpakken");
    expect(html).toContain("Stap: mbdump.tar.bz2 uitpakken");
    expect(html).toContain("4,2 GB van 8,3 GB");
    expect(render(job({ kind: "import", step: "import:apply" }), "nl")).toContain("Bezig. Deze stap kan geen percentage tonen.");
  });
});
