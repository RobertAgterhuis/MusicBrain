// The site's own words (D-06: English and Dutch; D-14: British English): the frame around the generated pages, and the hand-written text
// of the home page and the two section pages. Everything else on the site is generated from the repository's sources (ADR 0020).
//
// The sentences marked [D-57], [D-58], [D-60] and [D-59] state a product decision of 2026-12-08. Check them against the app and the help
// guides whenever one of those decisions changes: this file is the one place where the site can say something the app does not do.

export const LOCALES = ["en", "nl"];
export const LANG_TAG = { en: "en-GB", nl: "nl-NL" };
export const OG_LOCALE = { en: "en_GB", nl: "nl_NL" };

export const strings = {
  en: {
    siteName: "Sonstellation",
    tagline: "Every artist is a star. Every connection is a story.",
    description:
      "Sonstellation is a visual, explorable map of the music world: type an artist, see its connections light up as stars, travel on, find the route between two artists and keep your journeys as maps with your own notes.",
    skip: "Skip to content",
    navMain: "Site",
    navSection: "In this section",
    navPage: "On this page",
    menu: "Menu",
    use: "Use it",
    build: "Run or build it",
    releaseNotes: "Release notes",
    source: "Source on GitHub",
    language: "Language",
    languageNames: { en: "English", nl: "Nederlands" },
    otherLanguageMissing: "This page exists in English only",
    englishOnly: "English",
    search: "Search",
    searchLabel: "Search this site",
    searchPlaceholder: "Search guides and docs…",
    searchNone: "Nothing found.",
    searchCount: "{n} results",
    searchOne: "1 result",
    searchLoading: "Loading the index…",
    searchFailed: "Search is unavailable right now.",
    searchClose: "Close the results",
    table: "Table",
    letters: "Jump to a letter",
    explainedIn: "Explained in",
    seeAlso: "See also",
    allReleases: "All releases",
    version: "Version",
    date: "Date",
    highlights: "Highlights",
    releaseGroups: { new: "New", improved: "Improved", fixed: "Fixed" },
    glossary: "Glossary",
    diagramInApp:
      "The diagram that belongs here is drawn inside the app: open Help → Architecture in a running installation. The text and tables on this page say the same in words.",
    diagramSource: "Diagram source (Mermaid). GitHub draws it: ",
    diagramSourceLink: "open this document on GitHub",
    viewSource: "View the source of this page on GitHub",
    generatedFrom: "Generated from",
    footerLicence:
      "Code: AGPL-3.0-only. The music data belongs to its sources and keeps their licences; that is why Sonstellation is non-commercial.",
    footerLicenceLink: "Licences and notices",
    footerBuilt: "Built from commit",
    footerOf: "of",
    footerLocal: "with local changes",
    footerNoTracking: "This site sets no cookies and loads nothing from other websites.",
    notFoundTitle: "This star is not on the map",
    notFoundText: "The page you asked for does not exist, or it moved. Start again from one of these:",
    home: "Home",
    yes: "yes",
    apiTitle: "API reference",
    apiSummary: "Every endpoint and schema of the Sonstellation API, generated from the contract in the repository.",
    apiVersion: "Version",
    apiOperations: "Operations",
    apiSchemas: "Schemas",
    apiParameters: "Parameters",
    apiRequestBody: "Request body",
    apiRequiredBody: "required",
    apiResponses: "Responses",
    apiName: "Name",
    apiIn: "In",
    apiType: "Type",
    apiRequired: "Required",
    apiDescription: "Description",
    apiStatus: "Status",
    apiBody: "Body",
    apiProperty: "Property",
    adrTitle: "Architecture decisions",
    adrSummary: "Every significant decision as an architecture decision record: context, options, the decision and what it does not solve.",
    adrIntro:
      "One record per significant decision. A record is not rewritten after it is accepted; later decisions are added to it as dated amendments or supersede it with a new number.",
    adrNumber: "ADR",
    adrStatus: "Status",
    adrDecision: "Decision",
    qualityTitle: "Quality gates",
    qualitySummary: "The checks every change must pass: criticality tiers with their coverage thresholds, and the jobs of the CI workflow.",
    qualityIntro:
      "Every pull request runs the CI workflow below; a failing job blocks the merge. How strictly code is tested depends on its criticality tier. Both tables are generated from the repository: the tiers from quality/tiers.json, the jobs from .github/workflows/ci.yml.",
    qualityThresholds: "Thresholds per tier",
    qualityTier: "Tier",
    qualityBranch: "Branch coverage",
    qualityLine: "Line coverage",
    qualityMutation: "Mutation score",
    qualityReportOnly: "reported, not gated",
    qualityProjects: "Tier per project",
    qualityProject: "Project",
    qualityCritical: "Critical code",
    qualityPattern: "Code",
    qualityWhy: "Why it is critical",
    qualityJobs: "CI jobs",
    qualityJob: "Job",
    qualityLocal:
      "Two things run on a developer's computer and not in CI: the end-to-end journeys with accessibility checks (Playwright and axe, on the full music data) and live AI evaluations. SonarQube and Sigrid are wired in and skip until their tokens exist.",
    // One line per plain document, for the cards, the search results and the description of the page (keyed by its path).
    docSummaries: {
      "build/install/": "Run your own Sonstellation with Docker: what you need, the first-run setup, ports, updates and stopping.",
      "build/domain-model/":
        "The things Sonstellation knows — artists, relations, sources, trails, maps, notes — and the rules that hold between them.",
      "build/terminology/": "One term per concept, in English and Dutch, with the spelling used in the interface and in the code.",
      "build/contributing/": "How a change gets in: branches, commit messages, the definition of done, tests, conventions and sign-off.",
      "build/security/": "How to report a vulnerability in private, what is supported and what is in scope.",
      "build/support/": "Where to look first and where to ask a question or report a problem.",
      "build/code-of-conduct/": "What is expected of everyone who takes part in the project.",
      "build/licences/": "The licence of the code, the licences of the music data, and the software Sonstellation is built on.",
      "build/licences/third-party/": "Every npm and NuGet package with its version and licence, generated from the lock files.",
      "build/processing-register/": "Which personal data an installation processes, why, for how long, and who receives it.",
    },
    licenceTextTitle: "GNU Affero General Public License, version 3",
    licenceTextSummary: "The full text of the licence of Sonstellation's code.",
    licenceTextIntro:
      "The unmodified licence text, as in the LICENSE file of the repository. Sonstellation's code is licensed under version 3 only (SPDX: AGPL-3.0-only).",
  },
  nl: {
    siteName: "Sonstellation",
    tagline: "Elke artiest is een ster. Elke verbinding is een verhaal.",
    description:
      "Sonstellation is een visuele kaart van de muziekwereld die je kunt verkennen: typ een artiest, zie de verbindingen oplichten als sterren, reis verder, vind de route tussen twee artiesten en bewaar je tochten als kaarten met je eigen notities.",
    skip: "Naar de inhoud",
    navMain: "Site",
    navSection: "In dit onderdeel",
    navPage: "Op deze pagina",
    menu: "Menu",
    use: "Gebruiken",
    build: "Draaien of bouwen",
    releaseNotes: "Releasenotes",
    source: "Broncode op GitHub",
    language: "Taal",
    languageNames: { en: "English", nl: "Nederlands" },
    otherLanguageMissing: "Deze pagina is er alleen in het Engels",
    englishOnly: "Engels",
    search: "Zoeken",
    searchLabel: "Zoek op deze site",
    searchPlaceholder: "Zoek in handleidingen en documentatie…",
    searchNone: "Niets gevonden.",
    searchCount: "{n} resultaten",
    searchOne: "1 resultaat",
    searchLoading: "De index wordt geladen…",
    searchFailed: "Zoeken is nu niet beschikbaar.",
    searchClose: "Sluit de resultaten",
    table: "Tabel",
    letters: "Spring naar een letter",
    explainedIn: "Uitgelegd in",
    seeAlso: "Zie ook",
    allReleases: "Alle releases",
    version: "Versie",
    date: "Datum",
    highlights: "Hoogtepunten",
    releaseGroups: { new: "Nieuw", improved: "Verbeterd", fixed: "Opgelost" },
    glossary: "Woordenlijst",
    diagramInApp:
      "Het diagram dat hier hoort, wordt in de app zelf getekend: open Help → Architectuur in een draaiende installatie. De tekst en de tabellen op deze pagina zeggen hetzelfde in woorden.",
    diagramSource: "Bron van het diagram (Mermaid). GitHub tekent het: ",
    diagramSourceLink: "open dit document op GitHub",
    viewSource: "Bekijk de bron van deze pagina op GitHub",
    generatedFrom: "Gemaakt uit",
    footerLicence: "Code: AGPL-3.0-only. De muziekdata is van de bronnen en houdt hun licenties; daarom is Sonstellation niet-commercieel.",
    footerLicenceLink: "Licenties en vermeldingen (Engels)",
    footerBuilt: "Gebouwd uit commit",
    footerOf: "van",
    footerLocal: "met lokale wijzigingen",
    footerNoTracking: "Deze site plaatst geen cookies en laadt niets van andere websites.",
    notFoundTitle: "Deze ster staat niet op de kaart",
    notFoundText: "De pagina die je zocht bestaat niet of is verplaatst. Begin opnieuw bij een van deze:",
    home: "Start",
    yes: "ja",
  },
};

// ---------------------------------------------------------------------------------------------------------------------------------------
// Home, "Use it" and "Run or build it". Plain text; `**bold**`, `*italic*`, `` `code` `` and `[text](href)` work as in the help guides,
// and a link that starts with `site:` points at a page of this site by its address without the language (`site:use/guides/account/`).
// ---------------------------------------------------------------------------------------------------------------------------------------

export const home = {
  en: {
    title: "Sonstellation — a map of the music world you can explore",
    lead: "A visual, explorable map of the music world. Type an artist and its members, side projects, collaborations and credits light up around it as stars on a night sky. Click one to travel on, find the route between any two artists, scrub through time, and keep your journeys as maps with your own notes.",
    shot: { name: "artist", guide: "howto" },
    audiences: [
      {
        key: "use",
        title: "Use it",
        text: "For people who explore: what Sonstellation does, a tour in screenshots, how to get an account, the guides, your data and privacy, AI with your own key, and the release notes.",
        href: "site:use/",
        action: "Start exploring",
      },
      {
        key: "build",
        title: "Run or build it",
        text: "For administrators and developers: install it with Docker, set it up and keep its data current, the architecture and its decisions, the API, contributing, quality gates and licences.",
        href: "site:build/",
        action: "Open the workshop",
      },
    ],
    whatTitle: "What it does",
    what: [
      [
        "The sky",
        "Every artist is a star; its connections glow around it. Lenses show people, sound or credits; filters narrow by genre, country and era.",
      ],
      [
        "Routes with stories",
        "The shortest route between two artists, every step with its source — and, if you want, told as a story in which every sentence names the steps it rests on.",
      ],
      ["Time", "Scrub through the years and watch members join and leave; read a band's line-up as it changed."],
      [
        "Your own layer",
        "Trails become maps. Add notes, your own links, tags and favourites, share a map with a read-only link and take it to Obsidian.",
      ],
      [
        "Sourced, not invented",
        "Facts come from MusicBrainz, Wikidata, Wikipedia and Discogs, each shown with its source and licence. The AI explains; it never adds facts.",
      ],
    ],
    knowTitle: "Good to know",
    know: [
      "**There is no public Sonstellation to sign up for.** It is software you, or someone you know, run on your own computer with Docker. [How to install it](site:build/install/).",
      "**It is used signed in, and accounts are by invitation**: an administrator of the installation creates yours; there is no self-registration. Only a map someone shared with you by link, and the help, open without an account. [D-58, D-36]",
      "**AI is optional and uses your own key.** The story of a route and questions in plain language work with a key for an AI provider that you enter yourself; Sonstellation never uses another person's key. Everything else works without one. [D-57]",
      "**It is non-commercial.** The code is free software (AGPL-3.0-only); part of the music data may only be used non-commercially. [Licences and notices](site:build/licences/).",
    ],
    statusTitle: "Where the project stands",
    status: [
      [
        "Built",
        "Everything in the [release notes](site:use/release-notes/), including the installation with Docker and its first-run setup screen. There is no numbered release yet: the release notes are the record.",
      ],
      [
        "Being built",
        "Three roles — Administrator, Data manager (data updates and maintenance) and User — assigned on a screen of their own, with invitations sent from the app. Until then an installation has administrators and users, and the administrator creates accounts in the sign-in service. [D-60]",
      ],
      ["Prepared, not deployed", "Hosting in Azure on a small budget. Nothing is deployed; there is no hosted service. [D-59]"],
    ],
  },
  nl: {
    title: "Sonstellation — een kaart van de muziekwereld om te verkennen",
    lead: "Een visuele kaart van de muziekwereld die je kunt verkennen. Typ een artiest en de leden, zijprojecten, samenwerkingen en credits lichten eromheen op als sterren aan een nachtelijke hemel. Klik op een ster om verder te reizen, vind de route tussen twee artiesten, schuif door de tijd en bewaar je tochten als kaarten met je eigen notities.",
    shot: { name: "artist", guide: "howto" },
    audiences: [
      {
        key: "use",
        title: "Gebruiken",
        text: "Voor wie wil verkennen: wat Sonstellation doet, een rondleiding in schermafbeeldingen, hoe je een account krijgt, de handleidingen, je gegevens en privacy, AI met je eigen sleutel en de releasenotes.",
        href: "site:use/",
        action: "Begin met verkennen",
      },
      {
        key: "build",
        title: "Draaien of bouwen",
        text: "Voor beheerders en ontwikkelaars: installeren met Docker, instellen en de data actueel houden, de architectuur en de besluiten, de API, meewerken, kwaliteitseisen en licenties. Grotendeels in het Engels.",
        href: "site:build/",
        action: "Open de werkplaats",
      },
    ],
    whatTitle: "Wat het doet",
    what: [
      [
        "De hemel",
        "Elke artiest is een ster; de verbindingen gloeien eromheen. Lenzen tonen mensen, klank of credits; filters beperken op genre, land en periode.",
      ],
      [
        "Routes met verhalen",
        "De kortste route tussen twee artiesten, elke stap met zijn bron — en als je wilt verteld als verhaal waarin elke zin de stappen noemt waarop hij rust.",
      ],
      ["Tijd", "Schuif door de jaren en zie leden komen en gaan; lees de bezetting van een band door de jaren heen."],
      [
        "Je eigen laag",
        "Sporen worden kaarten. Voeg notities, eigen links, tags en favorieten toe, deel een kaart met een alleen-lezen link en neem hem mee naar Obsidian.",
      ],
      [
        "Met bron, niet verzonnen",
        "Feiten komen van MusicBrainz, Wikidata, Wikipedia en Discogs, elk met bron en licentie. De AI legt uit en voegt nooit feiten toe.",
      ],
    ],
    knowTitle: "Goed om te weten",
    know: [
      "**Er is geen openbare Sonstellation om je bij aan te melden.** Het is software die jij, of iemand die je kent, met Docker op een eigen computer draait. [Zo installeer je het (Engels)](site:build/install/).",
      "**Je gebruikt het ingelogd, en een account krijg je op uitnodiging**: een beheerder van de installatie maakt het voor je aan; je kunt je niet zelf registreren. Alleen een kaart die iemand via een link met je deelde, en de help, werken zonder account. [D-58, D-36]",
      "**AI is optioneel en gebruikt je eigen sleutel.** Het verhaal van een route en vragen in gewone taal werken met een sleutel van een AI-aanbieder die je zelf invult; Sonstellation gebruikt nooit de sleutel van iemand anders. Al het andere werkt zonder. [D-57]",
      "**Het is niet-commercieel.** De code is vrije software (AGPL-3.0-only); een deel van de muziekdata mag alleen niet-commercieel worden gebruikt. [Licenties en vermeldingen (Engels)](site:build/licences/).",
    ],
    statusTitle: "Hoe het project ervoor staat",
    status: [
      [
        "Gebouwd",
        "Alles in de [releasenotes](site:use/release-notes/), ook de installatie met Docker en het instelscherm bij de eerste start. Er is nog geen genummerde release: de releasenotes zijn het overzicht.",
      ],
      [
        "In aanbouw",
        "Drie rollen — Beheerder, Databeheerder (data-updates en onderhoud) en Gebruiker — toe te kennen op een eigen scherm, met uitnodigingen vanuit de app. Tot die tijd kent een installatie beheerders en gebruikers en maakt de beheerder accounts aan in de inlogdienst. [D-60]",
      ],
      ["Voorbereid, niet uitgerold", "Hosting in Azure met een klein budget. Er is niets uitgerold; er is geen gehoste dienst. [D-59]"],
    ],
  },
};

export const use = {
  en: {
    title: "Use Sonstellation",
    summary:
      "What Sonstellation does, a tour in screenshots, how to get an account, the guides, your data and privacy, AI with your own key, and the release notes.",
    lead: "Sonstellation turns the music world into a night sky you can walk through. This part of the site is for people who use it. The guides are the same ones the app shows under **Help**, with the same screenshots.",
    tourTitle: "A tour",
    tour: ["landing", "artist", "filters", "time", "path", "narration", "ask", "map", "note"],
    blocks: [
      {
        id: "account",
        title: "Getting an account",
        text: [
          "Sonstellation is not a public website. Each installation is run by someone — for themselves, or for the people they invite. To use one, ask its administrator for an account: accounts are **by invitation** and there is no self-registration. [D-36]",
          "You use Sonstellation signed in. Without an account you can open a map that someone shared with you by link, and read the help. [D-58]",
          "Want an installation of your own? [Install it with Docker](site:build/install/); the setup screen makes you its first administrator.",
        ],
        more: [["Your account", "site:use/guides/account/"]],
      },
      {
        id: "data",
        title: "Your data and privacy",
        text: [
          "An account holds no name and no e-mail address in Sonstellation itself — only the sign-in service's identifier — plus what you make: maps, trails, notes, links, tags and favourites. Only you can read them. You can download everything as a ZIP and delete your account yourself.",
        ],
        more: [["Your data and privacy", "site:use/guides/privacy/"]],
      },
      {
        id: "ai",
        title: "AI with your own key",
        text: [
          "Two things use an AI model: the **story of a route** and **questions in plain language**. Both work with **your own key** for an AI provider, which you enter yourself; Sonstellation never uses another person's key, and without a key everything else works as before. A story that was told before over public data is shown to anyone; a new one is made only with the asker's key. [D-57]",
          "The model only explains what the sources say: every part of a story names the steps it rests on, and a part that names none is dropped. Your own notes reach a prompt only if you allow it.",
        ],
        more: [
          ["Routes and stories", "site:use/guides/paths/"],
          ["Ask a question", "site:use/guides/ask/"],
          ["AI and your notes", "site:use/guides/ai/"],
        ],
      },
    ],
    guidesTitle: "The guides",
    guidesIntro: "Start with **How to** for step-by-step instructions, or pick a subject.",
    referenceTitle: "Look something up",
  },
  nl: {
    title: "Sonstellation gebruiken",
    summary:
      "Wat Sonstellation doet, een rondleiding in schermafbeeldingen, hoe je een account krijgt, de handleidingen, je gegevens en privacy, AI met je eigen sleutel en de releasenotes.",
    lead: "Sonstellation maakt van de muziekwereld een nachtelijke hemel waar je doorheen kunt lopen. Dit deel van de site is voor wie het gebruikt. De handleidingen zijn dezelfde als onder **Help** in de app, met dezelfde schermafbeeldingen.",
    tourTitle: "Een rondleiding",
    tour: ["landing", "artist", "filters", "time", "path", "narration", "ask", "map", "note"],
    blocks: [
      {
        id: "account",
        title: "Een account krijgen",
        text: [
          "Sonstellation is geen openbare website. Elke installatie wordt door iemand gedraaid — voor zichzelf of voor de mensen die hij of zij uitnodigt. Wil je er een gebruiken, vraag de beheerder dan om een account: accounts zijn **op uitnodiging** en je kunt je niet zelf registreren. [D-36]",
          "Je gebruikt Sonstellation ingelogd. Zonder account kun je een kaart openen die iemand via een link met je deelde, en de help lezen. [D-58]",
          "Wil je een eigen installatie? [Installeer het met Docker (Engels)](site:build/install/); het instelscherm maakt jou de eerste beheerder.",
        ],
        more: [["Je account", "site:use/guides/account/"]],
      },
      {
        id: "data",
        title: "Je gegevens en privacy",
        text: [
          "Een account bevat in Sonstellation zelf geen naam en geen e-mailadres — alleen het kenmerk van de inlogdienst — plus wat je maakt: kaarten, sporen, notities, links, tags en favorieten. Alleen jij kunt ze lezen. Je kunt alles als ZIP downloaden en je account zelf verwijderen.",
        ],
        more: [["Je gegevens en privacy", "site:use/guides/privacy/"]],
      },
      {
        id: "ai",
        title: "AI met je eigen sleutel",
        text: [
          "Twee dingen gebruiken een AI-model: het **verhaal van een route** en **vragen in gewone taal**. Beide werken met **je eigen sleutel** van een AI-aanbieder, die je zelf invult; Sonstellation gebruikt nooit de sleutel van iemand anders, en zonder sleutel werkt al het andere gewoon. Een verhaal dat eerder over openbare data is verteld, krijgt iedereen te zien; een nieuw verhaal wordt alleen gemaakt met de sleutel van wie erom vraagt. [D-57]",
          "Het model legt alleen uit wat de bronnen zeggen: elk deel van een verhaal noemt de stappen waarop het rust, en een deel dat er geen noemt vervalt. Je eigen notities komen alleen in een prompt als jij dat toestaat.",
        ],
        more: [
          ["Routes en verhalen", "site:use/guides/paths/"],
          ["Een vraag stellen", "site:use/guides/ask/"],
          ["AI en je notities", "site:use/guides/ai/"],
        ],
      },
    ],
    guidesTitle: "De handleidingen",
    guidesIntro: "Begin bij **Hoe doe je het** voor stap-voor-stap-instructies, of kies een onderwerp.",
    referenceTitle: "Iets opzoeken",
  },
};

export const build = {
  en: {
    title: "Run or build Sonstellation",
    summary:
      "Install Sonstellation with Docker, set it up and keep its data current, and find the architecture, the decisions, the API, the contribution guide, the quality gates and the licences.",
    lead: "Sonstellation is a Next.js web tier, a .NET API with a worker for the data, PostgreSQL and Keycloak, started together with Docker Compose. This part of the site is for the people who run an installation and for those who work on the code. Every page here is generated from a file in the repository; the link at the bottom of a page leads to that file.",
    language:
      "This part is in English. The **Administration** and **Architecture** guides also exist in Dutch, because the app's help has them in both languages.",
    groups: [
      {
        id: "run",
        title: "Run it",
        text: "One computer with Docker is enough. The first time you open it, a setup screen downloads and imports the music data — about 100 GB of disk for all three sources, mostly unattended — and creates your administrator account.",
        pages: ["build/install/", "build/administration/"],
        notes: [
          "**Hosting:** there is no hosted Sonstellation. Running it in Azure on a small budget is being prepared; nothing is deployed. [D-59]",
        ],
      },
      {
        id: "understand",
        title: "Understand it",
        text: "A modular monolith with hexagonal modules: the rules are pure code in the domain, every outcome follows a named and versioned rule, and the same question on the same data gives the same answer.",
        pages: ["build/architecture/", "build/adr/", "build/domain-model/", "build/api/", "build/terminology/"],
        notes: [],
      },
      {
        id: "work",
        title: "Work on it",
        text: "Changes arrive as pull requests and pass the same gates as everything before them: tests per criticality tier, a contract that may not drift, accessibility checks and a screenshot compared with the design.",
        pages: ["build/contributing/", "build/quality/", "build/security/", "build/support/", "build/code-of-conduct/"],
        notes: [],
      },
      {
        id: "licences",
        title: "Licences and data",
        text: "The code is free software under AGPL-3.0-only. The music data is not ours: it comes from MusicBrainz, Wikidata, Wikipedia and Discogs under their own licences, some of them non-commercial.",
        pages: ["build/licences/", "build/licences/third-party/", "build/licences/agpl-3.0/", "build/processing-register/"],
        notes: [],
      },
    ],
    releases:
      "What changed for users is in the [release notes](site:use/release-notes/). There are no numbered releases or version tags yet.",
  },
  nl: {
    title: "Sonstellation draaien of bouwen",
    summary:
      "Voor beheerders en ontwikkelaars: de Nederlandse beheer- en architectuurhandleiding, en de weg naar de Engelstalige documentatie.",
    lead: "Sonstellation bestaat uit een webtier in Next.js, een API in .NET met een worker voor de data, PostgreSQL en Keycloak, samen gestart met Docker Compose. Dit deel van de site is voor wie een installatie draait en voor wie aan de code werkt.",
    language:
      "De documentatie voor ontwikkelaars is **in het Engels**: de bronbestanden in de repository zijn Engels. Alleen de handleidingen **Beheer** en **Architectuur** zijn er ook in het Nederlands, omdat de help in de app ze in beide talen heeft.",
    dutchTitle: "In het Nederlands",
    englishTitle: "In het Engels",
    english: [
      ["Installeren met Docker", "build/install/"],
      ["Architectuurbesluiten (ADR's)", "build/adr/"],
      ["Domeinmodel", "build/domain-model/"],
      ["API-referentie", "build/api/"],
      ["Meewerken", "build/contributing/"],
      ["Kwaliteitseisen", "build/quality/"],
      ["Beveiliging melden", "build/security/"],
      ["Licenties en vermeldingen", "build/licences/"],
      ["Alles voor beheerders en ontwikkelaars", "build/"],
    ],
  },
};
