// FR-092: a note rendered sanitised — a CommonMark subset as React elements (never raw HTML), no images, links only to http(s) and mailto
// with rel="nofollow noopener noreferrer ugc"; web links open in a new tab (4.0m). Headings are rendered one level small so a note never outranks the page's own headings.
import Markdown, { type Components } from "react-markdown";
import { ExternalAnchor } from "@/components/ExternalLink";
import { isExternalHref } from "@/lib/external-link";
import { safeNoteUrl } from "@/lib/notes";

const ALLOWED = [
  "p",
  "br",
  "em",
  "strong",
  "del",
  "a",
  "ul",
  "ol",
  "li",
  "blockquote",
  "code",
  "pre",
  "hr",
  "h1",
  "h2",
  "h3",
  "h4",
  "h5",
  "h6",
];

const heading = ({ children }: { children?: React.ReactNode }) => <p className="font-semibold text-text-primary">{children}</p>;

const components = (newTabLabel: string | undefined): Components => ({
  a: ({ href, children }) => {
    const url = href ? safeNoteUrl(href) : null;
    if (!url) return <span>{children}</span>;
    // 4.0m: a web link opens in its own tab; a mail link opens the mail client and has nothing to open a tab for.
    return isExternalHref(url) ? (
      <ExternalAnchor href={url} rel="nofollow noopener noreferrer ugc" newTabLabel={newTabLabel} className="underline">
        {children}
      </ExternalAnchor>
    ) : (
      <a href={url} rel="nofollow noopener noreferrer ugc" className="underline">
        {children}
      </a>
    );
  },
  h1: heading,
  h2: heading,
  h3: heading,
  h4: heading,
  h5: heading,
  h6: heading,
  ul: ({ children }) => <ul className="list-disc pl-5">{children}</ul>,
  ol: ({ children }) => <ol className="list-decimal pl-5">{children}</ol>,
  blockquote: ({ children }) => <blockquote className="border-l-2 border-glass-border pl-3 text-text-secondary">{children}</blockquote>,
  code: ({ children }) => <code className="rounded bg-sky-900 px-1">{children}</code>,
});

/** `newTabLabel` is the visually hidden "(opens in a new tab)" after a web link (4.0m); the caller passes it translated. */
export function NoteMarkdown({ body, newTabLabel }: { body: string; newTabLabel?: string }) {
  return (
    <div className="flex flex-col gap-2 break-words text-small text-text-secondary" data-testid="note-markdown">
      <Markdown
        skipHtml
        allowedElements={ALLOWED}
        unwrapDisallowed
        urlTransform={(url) => safeNoteUrl(url) ?? ""}
        components={components(newTabLabel)}
      >
        {body}
      </Markdown>
    </div>
  );
}
