// D-55 review: help text renders only web, in-page and same-site links; any other scheme is shown as plain text.
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it, vi } from "vitest";
import { InlineNodes } from "@/components/help/GuideBody";
import { parseInline } from "@/lib/help/markdown";

// The locale-aware Link needs the Next runtime; a plain anchor stands in for it.
vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children, className }: { href: string; children: React.ReactNode; className?: string }) => (
    <a href={href} className={className} data-link="internal">
      {children}
    </a>
  ),
}));
vi.mock("next-intl/server", () => ({ getTranslations: async () => (k: string) => k }));

const html = (src: string) => renderToStaticMarkup(<InlineNodes nodes={parseInline(src)} newTab="(opens in a new tab)" />);

describe("InlineNodes links", () => {
  it.each(["javascript:alert(1)", "data:text/html,x", "mailto:a@example.org", "//evil.example/x", "help/paths"])(
    "renders [text](%s) as text without an anchor",
    (href) => {
      const out = html(`see [the text](${href}) here`);
      expect(out).not.toContain("<a");
      expect(out).not.toContain(href);
      expect(out).toContain("the text");
    },
  );

  it("opens other websites in their own tab and keeps in-page anchors and same-site paths", () => {
    expect(html("[paths](/help/paths#rule)")).toContain('<a href="/help/paths#rule"');
    expect(html("[MB](https://musicbrainz.org/)")).toMatch(/<a [^>]*href="https:\/\/musicbrainz.org\/"[^>]*target="_blank"/);
    expect(html("[up](#rule)")).toContain('<a href="#rule"');
  });
});
