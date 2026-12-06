import Image from "next/image";
import { getTranslations } from "next-intl/server";
import type { Locale } from "@/i18n/routing";
import { Link } from "@/i18n/navigation";
import { ExternalAnchor } from "@/components/ExternalLink";
import { HelpDiagram } from "@/components/help/HelpDiagram";
import { inlineText, linkTarget, type Block, type Inline, type Section } from "@/lib/help/markdown";

/**
 * Inline Markdown as React. Internal links go through the locale-aware Link; links to other websites open in their own tab (4.0m); any
 * other scheme renders as text (`linkTarget`).
 */
export function InlineNodes({ nodes, newTab }: { nodes: Inline[]; newTab: string }) {
  return (
    <>
      {nodes.map((n, i) => {
        switch (n.t) {
          case "text":
            return <span key={i}>{n.v}</span>;
          case "strong":
            return (
              <strong key={i} className="font-semibold text-text-primary">
                <InlineNodes nodes={n.c} newTab={newTab} />
              </strong>
            );
          case "em":
            return (
              <em key={i}>
                <InlineNodes nodes={n.c} newTab={newTab} />
              </em>
            );
          case "code":
            return (
              <code key={i} className="help-code rounded bg-glass-fill px-1.5 py-0.5 text-[0.9em] text-text-primary">
                {n.v}
              </code>
            );
          case "link": {
            const cls =
              "text-accent-starlight underline decoration-accent-starlight/40 underline-offset-2 hover:decoration-accent-starlight";
            const content = <InlineNodes nodes={n.c} newTab={newTab} />;
            switch (linkTarget(n.href)) {
              case "external":
                return (
                  <ExternalAnchor key={i} href={n.href} className={cls} newTabLabel={newTab}>
                    {content}
                  </ExternalAnchor>
                );
              case "anchor":
                return (
                  <a key={i} href={n.href} className={cls}>
                    {content}
                  </a>
                );
              case "internal":
                return (
                  <Link key={i} href={n.href} className={cls}>
                    {content}
                  </Link>
                );
              default:
                // javascript:, data:, mailto:, `//host` and relative paths are never links: the text alone is shown.
                return <span key={i}>{content}</span>;
            }
          }
        }
      })}
    </>
  );
}

function BlockView({ block, locale, newTab }: { block: Block; locale: string; newTab: string }) {
  const text = "text-body leading-relaxed text-text-secondary";
  switch (block.t) {
    case "p":
      return (
        <p className={text}>
          <InlineNodes nodes={block.c} newTab={newTab} />
        </p>
      );
    case "h3":
      return (
        <h3 id={block.id} tabIndex={-1} className="help-anchor mt-4 text-[19px] font-semibold text-text-primary">
          <InlineNodes nodes={block.c} newTab={newTab} />
        </h3>
      );
    case "ul":
      return (
        <ul className={`${text} list-disc space-y-1.5 pl-6 marker:text-accent-starlight`}>
          {block.items.map((item, i) => (
            <li key={i}>
              <InlineNodes nodes={item} newTab={newTab} />
            </li>
          ))}
        </ul>
      );
    case "ol":
      return (
        <ol className={`${text} help-steps list-decimal space-y-1.5 pl-6 marker:font-semibold marker:text-accent-starlight`}>
          {block.items.map((item, i) => (
            <li key={i}>
              <InlineNodes nodes={item} newTab={newTab} />
            </li>
          ))}
        </ol>
      );
    case "note":
      return (
        <aside className="help-note rounded-card border border-accent-starlight/30 bg-accent-starlight/5 px-5 py-4">
          {block.paragraphs.map((p, i) => (
            <p key={i} className={`${text} ${i ? "mt-2" : ""}`}>
              <InlineNodes nodes={p} newTab={newTab} />
            </p>
          ))}
        </aside>
      );
    case "table":
      return (
        <div className="help-table relative overflow-x-auto">
          <table className="w-full border-collapse text-left text-small text-text-secondary">
            <thead>
              <tr>
                {block.head.map((c, i) => (
                  <th key={i} scope="col" className="border-b border-glass-border px-3 py-2 align-bottom font-semibold text-text-primary">
                    <InlineNodes nodes={c} newTab={newTab} />
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {block.rows.map((r, i) => (
                <tr key={i} className="border-b border-glass-border/60">
                  {r.map((c, j) => (
                    <td key={j} className="px-3 py-2 align-top [overflow-wrap:anywhere]">
                      <InlineNodes nodes={c} newTab={newTab} />
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      );
    case "figure":
      return (
        <figure className="help-figure">
          <Image
            src={`/help/${locale}/${block.name}.png`}
            alt={inlineText(block.caption)}
            width={1280}
            height={800}
            unoptimized
            className="h-auto w-full rounded-card border border-glass-border"
            data-testid={`help-shot-${block.name}`}
          />
          <figcaption className="mt-2 text-small text-text-muted">
            <InlineNodes nodes={block.caption} newTab={newTab} />
          </figcaption>
        </figure>
      );
    case "diagram":
      return <HelpDiagram name={block.name} locale={locale} />;
  }
}

export async function Blocks({ blocks, locale }: { blocks: Block[]; locale: string }) {
  const t = await getTranslations({ locale: locale as Locale, namespace: "common" });
  return (
    <div className="flex flex-col gap-4">
      {blocks.map((b, i) => (
        <BlockView key={i} block={b} locale={locale} newTab={t("newTab")} />
      ))}
    </div>
  );
}

/** A guide's sections, each a landmark-free `<section>` with its H2 (headings in order: H1 page, H2 section, H3 subtopic). */
export async function GuideSections({ sections, locale }: { sections: Section[]; locale: string }) {
  return (
    <>
      {sections.map((s, i) => (
        <section key={s.id} id={s.id} className="help-section help-anchor mt-12 first:mt-8">
          <h2 id={`${s.id}-title`} tabIndex={-1} className="mb-4 font-display text-[30px] leading-tight text-text-primary">
            <span className="help-number text-text-muted" aria-hidden="true">
              {i + 1}.{" "}
            </span>
            {s.title}
          </h2>
          <Blocks blocks={s.blocks} locale={locale} />
        </section>
      ))}
    </>
  );
}
