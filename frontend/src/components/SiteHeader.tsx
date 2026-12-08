import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { AccountMenu } from "@/components/AccountMenu";
import { HeaderPopover } from "@/components/HeaderPopover";
import { ListViewButton } from "@/components/ListViewButton";

/**
 * Top bar: logo, an optional centre slot (search, lens), the account menu (FR-090) and the language switch, which keeps the current page
 * (`href`). Below `md` (design 07) it is one row: the logo mark, the centre slot, an optional lens button and a menu button holding the
 * list view, Help (D-55), the language switch and the account entries.
 */
export async function SiteHeader({
  href,
  locale,
  children,
  links,
  lens,
  listViewHref,
}: {
  href: string;
  locale: string;
  children?: React.ReactNode;
  /** Page links on the right, before the account menu (design 01: How it works, Sources). */
  links?: React.ReactNode;
  /** Phones: the lens switch in a popover behind an icon button (design 07); `label` names the current lens. */
  lens?: { label: string; current: "people" | "sound" | "credits"; menu: React.ReactNode };
  /** Artist pages: the `?view=list` URL of the list view (FR-100, design 06), opened by a header button. */
  listViewHref?: string;
}) {
  const t = await getTranslations("nav");
  const th = await getTranslations("header");
  const language = (variant: "bar" | "menu") => (
    <nav
      aria-label={t("language")}
      className={
        variant === "bar"
          ? "flex shrink-0 items-center rounded-pill border border-glass-border px-1 py-1 text-small"
          : "flex items-center gap-1 border-y border-glass-border px-1 py-2 text-body"
      }
    >
      {(["en", "nl"] as const).map((l) => (
        <Link
          key={l}
          href={href}
          locale={l}
          hrefLang={l === "en" ? "en-GB" : "nl-NL"}
          aria-current={l === locale ? "true" : undefined}
          className={`rounded-pill ${variant === "bar" ? "px-3 py-1" : "flex min-h-11 min-w-11 items-center justify-center px-4"} ${
            l === locale ? "bg-sky-700 text-text-primary" : "text-text-secondary hover:text-text-primary"
          }`}
        >
          {l.toUpperCase()}
        </Link>
      ))}
    </nav>
  );
  return (
    <header className="relative z-20 flex items-center gap-2 px-3 py-3 md:h-16 md:gap-6 md:px-6 md:py-0 lg:px-8">
      <Link
        href="/"
        className="flex shrink-0 items-center gap-2 text-text-primary max-md:h-11 max-md:w-9 max-md:justify-center"
        aria-label={t("home")}
      >
        <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" className="text-accent-starlight max-md:size-[22px]">
          <path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z" />
        </svg>
        <span className="font-display text-[22px] leading-none max-md:hidden">Sonstellation</span>
      </Link>
      {/* Below md the centre slot shares the one row with the logo mark and the icon buttons (design 07); its own items may wrap. */}
      <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2 md:flex-nowrap md:justify-center md:gap-4">{children}</div>
      {lens ? (
        <HeaderPopover label={th("lens", { lens: lens.label })} icon={<LensIcon lens={lens.current} />} testId="header-lens">
          {lens.menu}
        </HeaderPopover>
      ) : null}
      <HeaderPopover
        label={th("menu")}
        testId="header-menu"
        icon={
          <svg aria-hidden="true" width="20" height="20" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.6">
            <path d="M3 5h14M3 10h14M3 15h14" />
          </svg>
        }
        whenOpen={<AccountMenu variant="menu" />}
      >
        {listViewHref ? <ListViewButton href={listViewHref} variant="item" /> : null}
        <Link
          href="/help"
          className="flex min-h-11 items-center gap-3 rounded-card px-3 text-body text-text-primary hover:bg-glass-fill"
          data-testid="header-help-menu"
        >
          <HelpIcon />
          {th("help")}
        </Link>
        {language("menu")}
      </HeaderPopover>
      <div className="ml-auto flex shrink-0 items-center gap-3 max-md:hidden">
        {listViewHref ? <ListViewButton href={listViewHref} variant="icon" /> : null}
        {links}
        <Link
          href="/help"
          aria-label={th("help")}
          title={th("help")}
          className="grid h-10 w-10 shrink-0 place-items-center rounded-full glass text-text-secondary hover:text-text-primary"
          data-testid="header-help"
        >
          <HelpIcon />
        </Link>
        <AccountMenu />
        {language("bar")}
      </div>
    </header>
  );
}

/** The current lens as an icon (design 07: people for People). Decorative; the button's name says the lens in words. */
function LensIcon({ lens }: { lens: "people" | "sound" | "credits" }) {
  const common = {
    "aria-hidden": true,
    width: 20,
    height: 20,
    viewBox: "0 0 20 20",
    fill: "none",
    stroke: "currentColor",
    strokeWidth: 1.5,
  } as const;
  if (lens === "sound")
    return (
      <svg {...common}>
        <path d="M2 10h2M6 6v8M10 3v14M14 7v6M18 10h0" strokeLinecap="round" />
      </svg>
    );
  if (lens === "credits")
    return (
      <svg {...common}>
        <circle cx="10" cy="10" r="7.5" />
        <circle cx="10" cy="10" r="2" />
      </svg>
    );
  return (
    <svg {...common}>
      <circle cx="7" cy="6.5" r="2.5" />
      <circle cx="13.5" cy="7" r="2" />
      <path d="M2.5 16c.5-3 2.3-4.6 4.5-4.6s4 1.6 4.5 4.6M12 11.8c.5-.3 1-.4 1.6-.4 2 0 3.4 1.5 3.9 4.2" />
    </svg>
  );
}

/** Help in the phone menu (D-55): a circled question mark. Decorative; the link says "Help". */
function HelpIcon() {
  return (
    <svg aria-hidden="true" width="20" height="20" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.5">
      <circle cx="10" cy="10" r="7.5" />
      <path d="M7.8 7.6a2.3 2.3 0 0 1 4.4.9c0 1.5-2.2 1.9-2.2 3.2" strokeLinecap="round" />
      <circle cx="10" cy="14.3" r=".6" fill="currentColor" stroke="none" />
    </svg>
  );
}
