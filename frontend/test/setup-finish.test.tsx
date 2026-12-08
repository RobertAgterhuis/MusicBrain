// D-56 (rule setup-finish-v2): setup can be finished as soon as MusicBrainz is imported and the administrator exists. The Finish step
// shows the same job rows as the Import step, in two groups — what has to be done first, and what goes on in the background — and the
// finished screen says once what is still being added.
import { NextIntlClientProvider } from "next-intl";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { FinishProgress, Finished } from "@/components/setup/SetupWizard";
import type { SetupJob, SetupProgress } from "@/lib/setup-server";
import { finishGroups, pendingSources } from "@/lib/setup-view";

const GB = 1000 ** 3;
let next = 0;
const job = (over: Partial<SetupJob>): SetupJob =>
  ({
    id: `j${next++}`,
    kind: "download",
    source: "musicbrainz",
    state: "queued",
    step: null,
    bytesDone: 0,
    bytesTotal: null,
    rows: 0,
    ...over,
  }) as SetupJob;

/** The chain setup starts for all three sources, with the first `done` jobs finished and the next one running. */
function chain(done: number, running: Partial<SetupJob> = {}): SetupJob[] {
  const plan: Partial<SetupJob>[] = [
    { kind: "download", source: "musicbrainz" },
    { kind: "import", source: "musicbrainz" },
    { kind: "download", source: "wikimedia" },
    { kind: "import", source: "wikimedia" },
    { kind: "download", source: "discogs" },
    { kind: "import", source: "discogs" },
    { kind: "maintenance", source: null },
  ];
  return plan.map((p, i) => job({ ...p, ...(i < done ? { state: "succeeded" } : i === done ? { state: "running", ...running } : {}) }));
}

const progress = (over: Partial<SetupProgress>): SetupProgress =>
  ({
    phase: "in_progress",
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

const render = (node: React.ReactNode, locale: "en" | "nl" = "en") =>
  renderToStaticMarkup(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : nl} timeZone="UTC">
      {node}
    </NextIntlClientProvider>,
  );

describe("finishGroups and pendingSources", () => {
  it("puts the MusicBrainz jobs before the finish and everything else in the background", () => {
    const groups = finishGroups(chain(2));
    expect(groups.needed.map((j) => `${j.kind}:${j.source}`)).toEqual(["download:musicbrainz", "import:musicbrainz"]);
    expect(groups.background.map((j) => `${j.kind}:${j.source}`)).toEqual([
      "download:wikimedia",
      "import:wikimedia",
      "download:discogs",
      "import:discogs",
      "maintenance:null",
    ]);
    expect(finishGroups([])).toEqual({ needed: [], background: [] });
  });

  it("names the sources that are still being downloaded or imported, never the maintenance", () => {
    expect(pendingSources(chain(0))).toEqual(["wikimedia", "discogs"]); // MusicBrainz is what Finish waits for, not an addition
    expect(pendingSources(chain(2))).toEqual(["wikimedia", "discogs"]);
    expect(pendingSources(chain(3))).toEqual(["wikimedia", "discogs"]);
    expect(pendingSources(chain(4))).toEqual(["discogs"]);
    expect(pendingSources(chain(6))).toEqual([]);
    expect(pendingSources(chain(7))).toEqual([]);
    // A failed source is not "still being added": the rest of its chain is cancelled.
    const failed = chain(2).map((j, i) => (i === 2 ? { ...j, state: "failed" } : i > 2 ? { ...j, state: "cancelled" } : j)) as SetupJob[];
    expect(pendingSources(failed)).toEqual([]);
  });
});

describe("FinishProgress", () => {
  const show = (p: SetupProgress, locale: "en" | "nl" = "en") =>
    render(<FinishProgress progress={p} locale={locale} samples={[]} />, locale);

  it("shows the running MusicBrainz import with its bar under what has to be done first, and the rest as waiting", () => {
    const html = show(
      progress({ chain: chain(1, { step: "import:stage", bytesDone: 2 * GB, bytesTotal: 8 * GB }), missing: ["catalogue", "admin"] }),
    );
    const [needed, background] = html.split('data-testid="finish-background"');
    expect(needed).toContain("Needed before you can finish");
    expect(needed).toContain("Import MusicBrainz");
    expect(needed).toContain('value="25"');
    expect(needed).toContain("Step: Reading the downloaded files");
    expect(needed).toMatch(/data-testid="finish-admin" data-state="todo"/);
    expect(needed).toContain("Administrator account");
    expect(needed).not.toContain("Wikimedia");
    expect(background).toContain("Continues in the background");
    expect(background).toContain("Download Wikimedia");
    expect(background).toContain("Import Discogs");
    expect(background).toContain("Database maintenance");
    expect(background).toContain(
      "These go on after you finish. You can use Sonstellation meanwhile; some texts and credits appear later. Their progress is on the admin screen, under Source data.",
    );
    expect(html.match(/data-testid="setup-job"/g)).toHaveLength(7);
  });

  it("shows the background import visually once MusicBrainz and the administrator are there", () => {
    const html = show(
      progress({
        chain: chain(2, { step: "wikimedia:texts", bytesDone: 7508, bytesTotal: 15016 }),
        adminCreated: true,
        missing: [],
      }),
    );
    const [needed, background] = html.split('data-testid="finish-background"');
    expect(needed).toMatch(/data-testid="finish-admin" data-state="done"/);
    expect(needed).not.toContain("<progress");
    expect(background).toContain("Download Wikimedia · Downloading");
    expect(background).toContain('value="50"');
    expect(background).toContain("7,508 of 15,016 pages");
    expect(background).toContain("Step: Fetching the texts from Wikipedia");
  });

  it("has no background group when only MusicBrainz was chosen, and no rows before an import was started", () => {
    const only = show(progress({ chain: chain(1).slice(0, 2), missing: ["catalogue"] }));
    expect(only).toContain("Needed before you can finish");
    expect(only).not.toContain('data-testid="finish-background"');
    const none = show(progress({ missing: ["catalogue", "admin"] }));
    expect(none).not.toContain('data-testid="setup-job"');
    expect(none).toContain("No import has started yet.");
  });

  it("reads the same in Dutch", () => {
    const html = show(progress({ chain: chain(2, { step: "wikimedia:influences" }), adminCreated: true }), "nl");
    expect(html).toContain("Nodig voordat je kunt afronden");
    expect(html).toContain("Gaat op de achtergrond verder");
    expect(html).toContain("Beheerdersaccount");
    expect(html).toContain("Wikimedia downloaden · Downloaden");
  });
});

describe("Finished", () => {
  const ref = { current: null };

  it("says once what is still being added, and links to the app and to the admin screen", () => {
    const html = render(<Finished locale="en" headingRef={ref} background={["wikimedia", "discogs"]} />);
    expect(html).toContain("Setup is complete.");
    expect(html).toContain(
      "Still being added in the background: texts from Wikimedia and credits from Discogs. You can explore already; artist pages and routes get richer when it is done. The progress is on the admin screen, under Source data.",
    );
    expect(html).toContain('href="/api/auth/login?returnTo=%2Fen%2Fadmin"');
    expect(html).toContain('href="/en"');
  });

  it("says nothing about a background when everything is in", () => {
    const html = render(<Finished locale="nl" headingRef={ref} background={[]} />, "nl");
    expect(html).toContain("De installatie is klaar.");
    expect(html).not.toContain('data-testid="setup-finished-background"');
    expect(render(<Finished locale="nl" headingRef={ref} background={["discogs"]} />, "nl")).toContain(
      "Op de achtergrond wordt nog toegevoegd: credits van Discogs.",
    );
  });
});
