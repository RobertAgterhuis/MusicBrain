// D-56: setup may be finished while Wikimedia and Discogs are still imported. Every visitor then sees one slim notice that names, in
// words, what is still being added; the API read behind it gives source names only.
import { NextIntlClientProvider } from "next-intl";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { AdditionsNoticeView } from "@/components/AdditionsNotice";
import { AboutEmpty } from "@/components/artist/AboutEmpty";
import { additionsStore, parseAdditions, type AdditionSource } from "@/lib/additions";

const render = (node: React.ReactNode, locale: "en" | "nl" = "en") =>
  renderToStaticMarkup(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : nl} timeZone="UTC">
      {node}
    </NextIntlClientProvider>,
  );

describe("parseAdditions", () => {
  it("keeps the sources it can put into words, once each, in the order of the chain", () => {
    expect(parseAdditions({ sources: ["discogs", "wikimedia"] })).toEqual(["wikimedia", "discogs"]);
    expect(parseAdditions({ sources: ["discogs", "discogs"] })).toEqual(["discogs"]);
    expect(parseAdditions({ sources: [] })).toEqual([]);
  });

  it("is empty for anything else: an unknown name, another shape, an error body", () => {
    expect(parseAdditions({ sources: ["musicbrainz", "somethingnew", 3, null] })).toEqual([]);
    expect(parseAdditions({ sources: "wikimedia" })).toEqual([]);
    expect(parseAdditions({ type: "about:blank", status: 502 })).toEqual([]);
    expect(parseAdditions(null)).toEqual([]);
    expect(parseAdditions("wikimedia")).toEqual([]);
  });
});

describe("AdditionsNoticeView", () => {
  const view = (sources: AdditionSource[], over: { admin?: boolean; dismissed?: boolean } = {}, locale: "en" | "nl" = "en") =>
    render(
      <AdditionsNoticeView sources={sources} admin={over.admin ?? false} dismissed={over.dismissed ?? false} onDismiss={() => {}} />,
      locale,
    );

  it("says in words what is still being added and that the app can be used already", () => {
    const html = view(["wikimedia", "discogs"]);
    expect(html).toContain('role="status"');
    expect(html).toContain("Still adding data: texts from Wikimedia and credits from Discogs.");
    expect(html).toContain("You can explore already; artist pages and routes get richer when it is done.");
    expect(html).toContain('data-sources="wikimedia discogs"');
    expect(view(["discogs"])).toContain("Still adding data: credits from Discogs.");
    expect(view(["wikimedia"])).toContain("Still adding data: texts from Wikimedia.");
  });

  it("reads the same in Dutch", () => {
    const html = view(["wikimedia", "discogs"], {}, "nl");
    expect(html).toContain("Er worden nog gegevens toegevoegd: teksten van Wikimedia en credits van Discogs.");
    expect(html).toContain("Je kunt al verkennen; artiestpagina’s en routes worden rijker zodra het klaar is.");
    expect(html).toContain(">Melding sluiten<");
  });

  it("keeps the status region in the page but empty when nothing is pending or the visitor closed it", () => {
    for (const html of [view([]), view(["discogs"], { dismissed: true })]) {
      expect(html).toContain('role="status"');
      expect(html).not.toContain("Still adding");
      expect(html).not.toContain("<button");
    }
  });

  it("can be closed with a named button, and gives only an administrator the way to the progress", () => {
    const visitor = view(["discogs"]);
    expect(visitor).toMatch(/<button[^>]*type="button"[^>]*>.*Close this notice/s);
    expect(visitor).not.toContain("/admin");
    const admin = view(["discogs"], { admin: true });
    expect(admin).toContain('href="/en/admin#source-data"');
    expect(admin).toContain("See the progress");
    expect(view(["discogs"], { admin: true }, "nl")).toContain('href="/nl/admin#source-data"');
  });

  it("shows nothing a visitor should not see: no bytes, job, step, error or log", () => {
    const text = view(["wikimedia", "discogs"], { admin: true }).replace(/<[^>]*>/g, " ");
    expect(text).toContain("Still adding data");
    expect(text).not.toMatch(/\d|job|step|error|failed|log\b/i);
  });
});

describe("AboutEmpty", () => {
  it("does not say there is no biography while the texts are still being added", () => {
    expect(render(<AboutEmpty pending={[]} />)).toContain("No biography is available for this artist yet.");
    expect(render(<AboutEmpty pending={["discogs"]} />)).toContain("No biography is available for this artist yet.");
    const pending = render(<AboutEmpty pending={["wikimedia", "discogs"]} />);
    expect(pending).toContain("No biography yet: the texts from Wikimedia are still being added.");
    expect(pending).not.toContain("No biography is available");
    expect(render(<AboutEmpty pending={["wikimedia"]} />, "nl")).toContain(
      "Nog geen biografie: de teksten van Wikimedia worden nog toegevoegd.",
    );
  });
});

describe("additionsStore", () => {
  const doc = { hidden: false, addEventListener: vi.fn(), removeEventListener: vi.fn() };
  const answers: (() => Promise<Response>)[] = [];
  const json =
    (body: unknown, status = 200) =>
    () =>
      Promise.resolve(new Response(JSON.stringify(body), { status }));

  beforeEach(() => {
    vi.useFakeTimers();
    answers.length = 0;
    vi.stubGlobal(
      "fetch",
      vi.fn(() => (answers.shift() ?? json({ sources: [] }))()),
    );
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it("asks once for every listener, asks again each minute while something is pending, and stops when it is done", async () => {
    answers.push(json({ sources: ["wikimedia", "discogs"] }), json({ sources: ["discogs"] }), json({ sources: [] }));
    const store = additionsStore(doc);
    const seen: AdditionSource[][] = [];
    const stop = store.subscribe(() => seen.push(store.get()));
    store.subscribe(() => {});
    expect(store.get()).toEqual([]);

    await vi.advanceTimersByTimeAsync(0);
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledWith("/api/additions", { cache: "no-store" });
    expect(store.get()).toEqual(["wikimedia", "discogs"]);

    await vi.advanceTimersByTimeAsync(60_000);
    expect(store.get()).toEqual(["discogs"]);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(store.get()).toEqual([]);
    await vi.advanceTimersByTimeAsync(300_000);
    expect(fetch).toHaveBeenCalledTimes(3); // done: nobody is asked again
    expect(seen).toEqual([["wikimedia", "discogs"], ["discogs"], []]);
    stop();
  });

  it("shows nothing when the first answer fails, and keeps what it knew when a later one does", async () => {
    answers.push(() => Promise.reject(new TypeError("fetch failed")));
    const failing = additionsStore(doc);
    failing.subscribe(() => {});
    await vi.advanceTimersByTimeAsync(0);
    expect(failing.get()).toEqual([]);
    await vi.advanceTimersByTimeAsync(300_000);
    expect(fetch).toHaveBeenCalledTimes(1);

    answers.push(json({ sources: ["discogs"] }), json({ title: "Bad gateway" }, 502), json({ sources: [] }));
    const store = additionsStore(doc);
    store.subscribe(() => {});
    await vi.advanceTimersByTimeAsync(0);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(store.get()).toEqual(["discogs"]); // one failed poll does not end the notice
    await vi.advanceTimersByTimeAsync(60_000);
    expect(store.get()).toEqual([]);
  });
});
