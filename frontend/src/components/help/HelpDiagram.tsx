import { getTranslations } from "next-intl/server";
import type { Locale } from "@/i18n/routing";
import { localeTag } from "@/lib/format";
import { DIAGRAM_NAMES } from "@/lib/help/guides";

// Architecture diagrams (D-55, kit rule 09 adapted): SVG built in TSX, numbers formatted per locale (D-06), colours from the design tokens
// (CSS variables, so the print stylesheet turns them light). Every diagram has a title, a description and the same content in words.

type Tone = "plain" | "accent" | "personal" | "muted";
interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
  lines: string[];
  tone?: Tone;
}
interface Arrow {
  d: string;
  label?: string;
  lx?: number;
  ly?: number;
  dashed?: boolean;
}
interface Diagram {
  title: string;
  desc: string;
  width: number;
  height: number;
  boxes: Box[];
  arrows: Arrow[];
  /** The diagram in words: one line per box or flow. */
  words: string[];
}

/** Full-dump counts of the local import (CLAUDE.md working note 51, catalogue stats of slice 4.0j); shown as an example of scale. */
const ARTISTS = 3_058_617;
const CONNECTIONS = 13_507_047;

function diagrams(locale: string): Record<string, Diagram> {
  const n = (v: number) => new Intl.NumberFormat(localeTag(locale)).format(v);
  const nl = locale === "nl";
  const lane = (y: number, label: string): Box => ({ x: 10, y, w: 170, h: 96, lines: [label], tone: "accent" });
  const chips = (y: number, labels: string[], tone: Tone = "plain"): Box[] =>
    labels.map((l, i) => ({ x: 200 + (i % 4) * 190, y: y + Math.floor(i / 4) * 52, w: 176, h: 42, lines: [l], tone }));

  const anyone = nl
    ? [
        "Zoeken",
        "Hemel en paneel",
        "Lenzen en filters",
        "Tijd en bezetting",
        "Routes en verhalen",
        "Stel een vraag",
        "Verras me",
        "Luisteren",
      ]
    : [
        "Search",
        "Sky and panel",
        "Lenses and filters",
        "Time and line-up",
        "Routes and stories",
        "Ask a question",
        "Surprise me",
        "Listen",
      ];
  const signedIn = nl
    ? ["Sporen en kaarten", "Notities, links, tags", "Obsidian heen en terug", "Meeluisteren", "Je gegevens", "AI en je notities"]
    : ["Trails and maps", "Notes, links, tags", "Obsidian out and back", "Listen along", "Your data", "AI and your notes"];
  const admin = nl
    ? ["AI-instellingen en prijzen", "Sleutels (alleen schrijven)", "Wijzigingslog", "Verwijderde accounts"]
    : ["AI settings and prices", "Keys (write-only)", "Change log", "Deleted accounts"];

  const functional: Diagram = {
    title: nl ? "Functioneel overzicht" : "Functional overview",
    desc: nl
      ? "Drie soorten gebruikers en de functies die ze kunnen gebruiken."
      : "Three kinds of user and the functions each of them can use.",
    width: 960,
    height: 360,
    boxes: [
      lane(10, nl ? "Iedereen (geen account)" : "Anyone (no account)"),
      ...chips(12, anyone),
      lane(130, nl ? "Ingelogd" : "Signed in"),
      ...chips(132, signedIn, "personal"),
      lane(250, nl ? "Beheerder" : "Administrator"),
      ...chips(266, admin, "muted"),
    ],
    arrows: [],
    words: [
      `${nl ? "Iedereen, zonder account" : "Anyone, without an account"}: ${anyone.join(", ")}.`,
      `${nl ? "Ingelogd, daarnaast" : "Signed in, in addition"}: ${signedIn.join(", ")}.`,
      `${nl ? "Beheerder, daarnaast" : "Administrator, in addition"}: ${admin.join(", ")}.`,
    ],
  };

  const dataPath: Diagram = {
    title: nl ? "Gegevenspad" : "Data path",
    desc: nl
      ? "Van open bronnen via de import en de catalogus naar de API, de webserver en je browser; het AI-model krijgt alleen bronnen en vertelt alleen."
      : "From open sources through the import and the catalogue to the API, the web server and your browser; the AI model only gets sources and only tells.",
    width: 960,
    height: 330,
    boxes: [
      { x: 10, y: 20, w: 170, h: 52, lines: ["MusicBrainz", nl ? "dump · CC0" : "dump · CC0"] },
      { x: 10, y: 86, w: 170, h: 52, lines: ["Wikidata · Wikipedia", "CC0 · CC BY-SA"] },
      { x: 10, y: 152, w: 170, h: 52, lines: ["Discogs", nl ? "dump · CC0" : "dump · CC0"] },
      {
        x: 220,
        y: 60,
        w: 150,
        h: 104,
        lines: [nl ? "Import" : "Ingest", nl ? "licentiebeleid" : "licence policy", nl ? "afgeleide verbindingen" : "derived connections"],
      },
      {
        x: 410,
        y: 52,
        w: 170,
        h: 120,
        lines: [
          "PostgreSQL",
          nl ? "catalogus" : "catalogue",
          `${n(ARTISTS)} ${nl ? "artiesten" : "artists"}`,
          `${n(CONNECTIONS)} ${nl ? "verbindingen" : "connections"}`,
        ],
        tone: "accent",
      },
      { x: 620, y: 70, w: 140, h: 84, lines: ["API (.NET)", nl ? "regels · cache" : "rules · cache"] },
      { x: 800, y: 20, w: 150, h: 60, lines: [nl ? "Webserver" : "Web server", "Next.js"] },
      { x: 800, y: 144, w: 150, h: 60, lines: [nl ? "Je browser" : "Your browser", nl ? "de hemel" : "the sky"], tone: "accent" },
      { x: 600, y: 250, w: 180, h: 60, lines: [nl ? "AI-model" : "AI model", nl ? "alleen uitleg" : "explains only"], tone: "personal" },
    ],
    arrows: [
      { d: "M180 46 L220 90" },
      { d: "M180 112 L220 112" },
      { d: "M180 178 L220 134" },
      { d: "M370 112 L410 112", label: nl ? "importruns" : "import runs", lx: 390, ly: 100 },
      { d: "M580 112 L620 112" },
      { d: "M760 98 L800 56" },
      { d: "M875 80 L875 144" },
      { d: "M660 154 L660 250", label: nl ? "bronnen" : "sources", lx: 600, ly: 210, dashed: true },
      { d: "M720 250 L720 154", label: nl ? "gecontroleerd verhaal" : "checked story", lx: 728, ly: 210, dashed: true },
    ],
    words: nl
      ? [
          "Bronnen: de MusicBrainz-dump (CC0), Wikidata en Wikipedia (CC0 en CC BY-SA) en de Discogs-dump (CC0).",
          "De import leest elke bron als een importrun, past het licentiebeleid toe en leidt verbindingen af (zoals gedeelde zijprojecten).",
          `De catalogus in PostgreSQL houdt bij een volledige import ${n(ARTISTS)} artiesten en ${n(CONNECTIONS)} verbindingen.`,
          "De API (.NET) past de vaste regels toe en bewaart antwoorden kort in een cache; de webserver (Next.js) maakt de pagina's; je browser tekent de hemel.",
          "Voor een verhaal stuurt de API alleen de bronnen van de route naar het AI-model en toont alleen delen die aan een stap gekoppeld zijn.",
        ]
      : [
          "Sources: the MusicBrainz dump (CC0), Wikidata and Wikipedia (CC0 and CC BY-SA) and the Discogs dump (CC0).",
          "The ingest reads each source as an import run, applies the licence policy and derives connections (such as shared side projects).",
          `The PostgreSQL catalogue holds ${n(ARTISTS)} artists and ${n(CONNECTIONS)} connections after a full import.`,
          "The API (.NET) applies the fixed rules and keeps answers briefly in a cache; the web server (Next.js) renders the pages; your browser draws the sky.",
          "For a story the API sends only the route's sources to the AI model and shows only parts tied to a step.",
        ],
  };

  const technical: Diagram = {
    title: nl ? "Technisch overzicht" : "Technical overview",
    desc: nl
      ? "De containers van Sonstellation en hoe ze met elkaar praten."
      : "The containers of Sonstellation and how they talk to each other.",
    width: 960,
    height: 400,
    boxes: [
      { x: 10, y: 150, w: 150, h: 70, lines: [nl ? "Browser" : "Browser", "three.js"], tone: "accent" },
      { x: 210, y: 140, w: 170, h: 90, lines: ["web", "Next.js · Node 26", nl ? "pagina's · BFF · sessie" : "pages · BFF · session"] },
      { x: 430, y: 140, w: 170, h: 90, lines: ["api", "ASP.NET Core · .NET 11", nl ? "regels · beleid" : "rules · policies"] },
      { x: 650, y: 110, w: 300, h: 150, lines: ["PostgreSQL 19"], tone: "accent" },
      { x: 670, y: 150, w: 120, h: 40, lines: ["catalog"] },
      { x: 810, y: 150, w: 120, h: 40, lines: ["narration"] },
      { x: 670, y: 204, w: 120, h: 40, lines: [nl ? "personal (RLS)" : "personal (RLS)"], tone: "personal" },
      { x: 810, y: 204, w: 120, h: 40, lines: ["admin"] },
      { x: 210, y: 20, w: 170, h: 70, lines: ["Keycloak", nl ? "inloggen (OIDC)" : "sign-in (OIDC)"] },
      {
        x: 430,
        y: 300,
        w: 170,
        h: 70,
        lines: [nl ? "AI-aanbieder" : "AI provider", nl ? "Anthropic of eigen" : "Anthropic or own"],
        tone: "personal",
      },
      { x: 680, y: 300, w: 240, h: 70, lines: ["ingest", nl ? "import en onderhoud" : "import and maintenance"] },
      { x: 430, y: 20, w: 170, h: 70, lines: ["OpenTelemetry", "Grafana LGTM"], tone: "muted" },
    ],
    arrows: [
      { d: "M160 185 L210 185", label: "HTTPS", lx: 166, ly: 176 },
      { d: "M380 185 L430 185", label: "JSON", lx: 388, ly: 176 },
      { d: "M600 185 L650 185", label: "SQL", lx: 608, ly: 176 },
      { d: "M295 140 L295 90", label: "OIDC", lx: 302, ly: 120 },
      { d: "M515 230 L515 300", dashed: true },
      { d: "M800 300 L800 260", label: "SQL", lx: 808, ly: 285 },
      { d: "M515 140 L515 90", dashed: true },
    ],
    words: nl
      ? [
          "De browser praat alleen met web (Next.js): pagina's, de BFF-routes en de sessiecookie.",
          "web roept api (ASP.NET Core, .NET 11) aan met JSON; inloggen gaat via Keycloak (OIDC); de API controleert het token.",
          "api leest en schrijft PostgreSQL 19 met de schema's catalog, narration, personal (rijbeveiliging per eigenaar) en admin.",
          "Voor verhalen en vragen roept api de AI-aanbieder aan (Anthropic of een eigen OpenAI-compatibel model).",
          "ingest importeert de bronnen in de catalogus; sporen en metingen gaan naar OpenTelemetry en Grafana.",
        ]
      : [
          "The browser talks only to web (Next.js): pages, the BFF routes and the session cookie.",
          "web calls api (ASP.NET Core, .NET 11) with JSON; signing in goes through Keycloak (OIDC); the API checks the token.",
          "api reads and writes PostgreSQL 19 with the schemas catalog, narration, personal (row-level security per owner) and admin.",
          "For stories and questions api calls the AI provider (Anthropic or an own OpenAI-compatible model).",
          "ingest imports the sources into the catalogue; traces and metrics go to OpenTelemetry and Grafana.",
        ],
  };

  return { functional, "data-path": dataPath, technical } satisfies Record<(typeof DIAGRAM_NAMES)[number], Diagram>;
}

const fill: Record<Tone, string> = {
  plain: "var(--color-sky-800)",
  accent: "var(--color-sky-700)",
  personal: "var(--color-sky-800)",
  muted: "var(--color-sky-900)",
};
const stroke: Record<Tone, string> = {
  plain: "var(--color-glass-border)",
  accent: "var(--color-accent-starlight)",
  personal: "var(--color-personal-aurora)",
  muted: "var(--color-glass-border)",
};

export async function HelpDiagram({ name, locale }: { name: string; locale: string }) {
  const t = await getTranslations({ locale: locale as Locale, namespace: "help" });
  const d = diagrams(locale)[name];
  if (!d) throw new Error(`Unknown diagram "${name}"`);
  const id = `diagram-${name}`;
  return (
    <figure className="help-figure help-diagram" data-testid={id}>
      <svg
        role="img"
        aria-labelledby={`${id}-title ${id}-desc`}
        viewBox={`0 0 ${d.width} ${d.height}`}
        className="h-auto w-full rounded-card border border-glass-border bg-sky-950"
        fontFamily="var(--font-family-ui)"
      >
        <title id={`${id}-title`}>{d.title}</title>
        <desc id={`${id}-desc`}>{`${d.desc} ${d.words.join(" ")}`}</desc>
        <defs>
          <marker id={`${id}-arrow`} viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
            <path d="M0 0 L10 5 L0 10 z" fill="var(--color-text-secondary)" />
          </marker>
        </defs>
        {d.boxes.map((b, i) => {
          const tone = b.tone ?? "plain";
          const lineHeight = 17;
          const top = b.y + b.h / 2 - ((b.lines.length - 1) * lineHeight) / 2;
          const nested = b.lines.length === 1 && b.h >= 140;
          return (
            <g key={i}>
              <rect x={b.x} y={b.y} width={b.w} height={b.h} rx={10} fill={fill[tone]} stroke={stroke[tone]} strokeWidth={1.2} />
              {b.lines.map((line, j) => (
                <text
                  key={j}
                  x={b.x + b.w / 2}
                  y={nested ? b.y + 22 : top + j * lineHeight}
                  textAnchor="middle"
                  dominantBaseline="middle"
                  fontSize={j === 0 ? 14 : 12}
                  fontWeight={j === 0 ? 600 : 400}
                  fill={j === 0 ? "var(--color-text-primary)" : "var(--color-text-secondary)"}
                >
                  {line}
                </text>
              ))}
            </g>
          );
        })}
        {d.arrows.map((a, i) => (
          <g key={i}>
            <path
              d={a.d}
              fill="none"
              stroke="var(--color-text-secondary)"
              strokeWidth={1.4}
              strokeDasharray={a.dashed ? "5 4" : undefined}
              markerEnd={`url(#${id}-arrow)`}
            />
            {a.label ? (
              <text x={a.lx} y={a.ly} fontSize={11} fill="var(--color-text-muted)">
                {a.label}
              </text>
            ) : null}
          </g>
        ))}
      </svg>
      <figcaption className="mt-2 text-small text-text-muted">{d.title}</figcaption>
      <details className="help-diagram-text mt-2 text-small text-text-secondary">
        <summary className="cursor-pointer text-text-primary">{t("diagramText")}</summary>
        <ul className="mt-2 list-disc space-y-1 pl-6">
          {d.words.map((w, i) => (
            <li key={i}>{w}</li>
          ))}
        </ul>
      </details>
    </figure>
  );
}
