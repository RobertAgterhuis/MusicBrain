// Pure logic of the "waking up" front page (D-59, ADR 0019): no DOM, no network, no clock of its own — tested with node:test.

/** Paths of the app that are open without sign-in (D-58): nobody has to wait for the sign-in service to see them. */
const PUBLIC_PATH = /^\/(?:en|nl)\/(?:help|shared)(?:\/|$)/;

const DEFAULTS = Object.freeze({
  probe: "cors",
  readinessPath: "/en/help",
  signInOrigin: "",
  signInWarmPath: "/realms/sonstellation/.well-known/openid-configuration",
  timeoutSeconds: 180,
  pollSeconds: 2,
  graceMilliseconds: 700,
});

/** An origin exactly as `URL.origin` writes it: https, or http on this computer only. Anything else is refused. */
export function parseOrigin(value) {
  if (typeof value !== "string" || value === "") return null;
  let url;
  try {
    url = new URL(value);
  } catch {
    return null;
  }
  const local = url.hostname === "localhost" || url.hostname === "127.0.0.1";
  if (url.protocol !== "https:" && !(url.protocol === "http:" && local)) return null;
  if (url.username !== "" || url.password !== "") return null;
  return url.origin === value ? url.origin : null;
}

function isSitePath(value) {
  return typeof value === "string" && value.startsWith("/") && !value.startsWith("//") && !value.includes("\\");
}

function boundedNumber(value, fallback, min, max) {
  return typeof value === "number" && Number.isFinite(value) && value >= min && value <= max ? value : fallback;
}

/** The deployment's settings (config.js), checked. `null` when the app's address is missing or not an origin. */
export function parseConfig(raw) {
  const input = raw !== null && typeof raw === "object" ? raw : {};
  const appOrigin = parseOrigin(input.appOrigin);
  if (appOrigin === null) return null;
  return {
    appOrigin,
    probe: input.probe === "image" ? "image" : DEFAULTS.probe,
    readinessPath: isSitePath(input.readinessPath) ? input.readinessPath : DEFAULTS.readinessPath,
    signInOrigin: parseOrigin(input.signInOrigin) ?? DEFAULTS.signInOrigin,
    signInWarmPath: isSitePath(input.signInWarmPath) ? input.signInWarmPath : DEFAULTS.signInWarmPath,
    timeoutMs: boundedNumber(input.timeoutSeconds, DEFAULTS.timeoutSeconds, 10, 900) * 1000,
    pollMs: boundedNumber(input.pollSeconds, DEFAULTS.pollSeconds, 1, 30) * 1000,
    graceMs: boundedNumber(input.graceMilliseconds, DEFAULTS.graceMilliseconds, 0, 5000),
  };
}

/**
 * Where to send the visitor: the configured app origin plus the path, query and fragment they asked this page for.
 * The target is never read from a parameter, and the result is checked to be on the app's origin: no open redirect.
 * A path that could change the host (`//host`, a backslash) or carry a control character falls back to the app's start page.
 */
export function buildTarget(appOrigin, location) {
  const origin = parseOrigin(appOrigin);
  if (origin === null) return null;
  const path = typeof location?.pathname === "string" ? location.pathname : "/";
  const search = typeof location?.search === "string" ? location.search : "";
  const hash = typeof location?.hash === "string" ? location.hash : "";
  const start = `${origin}/`;
  const safePath = isSitePath(path) && !/[\u0000-\u001f\u007f]/.test(path + search + hash) && path !== "/index.html";
  if (!safePath) return start;
  let url;
  try {
    url = new URL(origin + path + search + hash);
  } catch {
    return start;
  }
  return url.origin === origin && url.href.startsWith(start) ? url.href : start;
}

export function isPublicPath(pathname) {
  return typeof pathname === "string" && PUBLIC_PATH.test(pathname);
}

/** The app answered; the sign-in service matters only when one is configured and the page asked for needs sign-in. */
export function isReady({ appOk, signInNeeded, signInAnswered }) {
  return appOk === true && (signInNeeded !== true || signInAnswered === true);
}

/**
 * The page's states:
 *   checking — first moments, nothing shown yet (an app that is awake forwards without a flash)
 *   waking   — the message and the elapsed time are shown
 *   ready    — forward now
 *   timedOut — a message and a retry button
 *   returned — the visitor came back to this page with the browser's back button: a link, never an automatic forward (no loop)
 */
export function initialState(now) {
  return { name: "checking", startedAt: now, elapsedMs: 0 };
}

export function step(state, event, config) {
  switch (event.type) {
    case "tick": {
      if (state.name !== "checking" && state.name !== "waking") return state;
      const elapsedMs = Math.max(0, event.now - state.startedAt);
      if (elapsedMs >= config.timeoutMs) return { ...state, name: "timedOut", elapsedMs };
      if (state.name === "checking" && elapsedMs >= config.graceMs) return { ...state, name: "waking", elapsedMs };
      return { ...state, elapsedMs };
    }
    case "ready":
      return state.name === "checking" || state.name === "waking" ? { ...state, name: "ready" } : state;
    case "retry":
      return state.name === "timedOut" || state.name === "returned" ? { name: "waking", startedAt: event.now, elapsedMs: 0 } : state;
    case "returned":
      return { ...state, name: "returned" };
    default:
      return state;
  }
}

/** Dutch for a browser that prefers Dutch, English otherwise; the visitor's own choice wins. */
export function pickLocale(languages, stored) {
  if (stored === "en" || stored === "nl") return stored;
  const first = Array.isArray(languages) ? languages.find((l) => typeof l === "string" && l !== "") : undefined;
  return typeof first === "string" && /^nl(?:-|$)/i.test(first) ? "nl" : "en";
}

/** Whole seconds waited, split for the message "1 minute 5 seconds". */
export function elapsedParts(elapsedMs) {
  const total = Math.max(0, Math.floor(elapsedMs / 1000));
  return { minutes: Math.floor(total / 60), seconds: total % 60 };
}

export const MESSAGES = Object.freeze({
  en: {
    title: "Sonstellation is waking up",
    lead: "Sonstellation sleeps when nobody is using it. Starting it takes about a minute, sometimes a little longer.",
    elapsedLabel: "Waiting for",
    minute: ["minute", "minutes"],
    second: ["second", "seconds"],
    forwarding: "You go on to the page you asked for as soon as it answers.",
    timedOutTitle: "Sonstellation has not answered yet",
    timedOutLead: "It did not start within {limit}. It may still be starting, or it may be out of order.",
    retry: "Try again",
    open: "Open Sonstellation",
    returnedTitle: "Back at the front page",
    returnedLead: "You came back here from Sonstellation.",
    misconfigured: "This front page has not been set up: the address of Sonstellation is missing.",
    language: "Language",
    stillWaiting: "Still waiting: {elapsed}.",
  },
  nl: {
    title: "Sonstellation wordt wakker",
    lead: "Sonstellation slaapt als niemand het gebruikt. Opstarten duurt ongeveer een minuut, soms iets langer.",
    elapsedLabel: "Wachttijd",
    minute: ["minuut", "minuten"],
    second: ["seconde", "seconden"],
    forwarding: "Je gaat door naar de pagina die je vroeg zodra die antwoordt.",
    timedOutTitle: "Sonstellation heeft nog niet geantwoord",
    timedOutLead: "Het is niet binnen {limit} gestart. Misschien start het nog, misschien is er een storing.",
    retry: "Opnieuw proberen",
    open: "Sonstellation openen",
    returnedTitle: "Terug op de voorpagina",
    returnedLead: "Je bent vanuit Sonstellation hier teruggekomen.",
    misconfigured: "Deze voorpagina is nog niet ingesteld: het adres van Sonstellation ontbreekt.",
    language: "Taal",
    stillWaiting: "Nog aan het wachten: {elapsed}.",
  },
});

export function formatElapsed(elapsedMs, locale) {
  const m = MESSAGES[locale] ?? MESSAGES.en;
  const { minutes, seconds } = elapsedParts(elapsedMs);
  const unit = (n, forms) => `${n} ${n === 1 ? forms[0] : forms[1]}`;
  if (minutes === 0) return unit(seconds, m.second);
  return seconds === 0 ? unit(minutes, m.minute) : `${unit(minutes, m.minute)} ${unit(seconds, m.second)}`;
}
