// 4.0m: which links open in their own tab, and how the anchor is rendered.
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { ExternalAnchor } from "@/components/ExternalLink";
import { isExternalHref, newTabRel } from "@/lib/external-link";

describe("isExternalHref", () => {
  it.each([
    "https://musicbrainz.org/",
    "http://example.org/x",
    "HTTPS://WWW.WIKIDATA.ORG/",
    "//cdn.example.org/x",
    "  https://example.org  ",
  ])("treats %j as another website", (href) => expect(isExternalHref(href)).toBe(true));

  it.each([
    "/",
    "/en/artist/x",
    "/api/auth/login?returnTo=%2Fen",
    "/api/me/export",
    "#main",
    "",
    "?tab=links",
    "en/artist/x",
    "mailto:someone@example.org",
    "tel:+31000000",
    "javascript:alert(1)",
    "data:text/html,x",
    "https:/missing-slash",
    "///triple",
  ])("keeps %j in the same tab", (href) => expect(isExternalHref(href)).toBe(false));

  it("compares with the page's own origin when given", () => {
    expect(isExternalHref("http://localhost:3000/en", "http://localhost:3000")).toBe(false);
    expect(isExternalHref("//localhost:3000/en", "http://localhost:3000/en/artist/x")).toBe(false);
    expect(isExternalHref("http://localhost:3001/en", "http://localhost:3000")).toBe(true);
    expect(isExternalHref("https://localhost:3000/en", "http://localhost:3000")).toBe(true);
    expect(isExternalHref("https://musicbrainz.org/", "http://localhost:3000")).toBe(true);
  });

  it("ignores an unparseable own origin", () => expect(isExternalHref("https://example.org/", "not a url")).toBe(true));
});

describe("newTabRel", () => {
  it("always has noopener and noreferrer, keeps extra tokens once", () => {
    expect(newTabRel()).toBe("noopener noreferrer");
    expect(newTabRel("license noopener")).toBe("license noopener noreferrer");
    expect(newTabRel(" nofollow  noreferrer ugc ")).toBe("nofollow noreferrer ugc noopener");
    expect(newTabRel("nofollow noopener noreferrer ugc")).toBe("nofollow noopener noreferrer ugc");
  });
});

describe("ExternalAnchor", () => {
  it("opens in a new tab and says so after the visible text", () => {
    const html = renderToStaticMarkup(
      <ExternalAnchor href="https://musicbrainz.org/" rel="license" newTabLabel="(opens in a new tab)" className="underline">
        MusicBrainz
      </ExternalAnchor>,
    );
    expect(html).toBe(
      '<a class="underline" href="https://musicbrainz.org/" target="_blank" rel="license noopener noreferrer">MusicBrainz<span class="sr-only"> (opens in a new tab)</span></a>',
    );
  });

  it("renders the decorative icon hidden from assistive technology", () => {
    const html = renderToStaticMarkup(
      <ExternalAnchor href="https://example.org/" icon>
        x
      </ExternalAnchor>,
    );
    expect(html).toContain('<span aria-hidden="true"');
    expect(html).not.toContain("sr-only");
  });
});
