// The front page's glue: probes the app, shows the state, forwards. All decisions are in wake-core.mjs.
import { MESSAGES, buildTarget, formatElapsed, initialState, isPublicPath, isReady, parseConfig, pickLocale, step } from "./wake-core.mjs";

const LOCALE_KEY = "sonstellation.wake.locale";
const PROBE_TIMEOUT_MS = 10_000;

const root = document.documentElement;
const view = document.getElementById("wake");
const config = parseConfig(window.SONSTELLATION_WAKE);

function storedLocale() {
  try {
    return window.localStorage.getItem(LOCALE_KEY);
  } catch {
    return null;
  }
}

let locale = pickLocale(navigator.languages, storedLocale());
let state = initialState(Date.now());
let appOk = false;
let signInAnswered = false;
let announced = 0;
let timer = 0;
let run = 0;

const target = config === null ? null : buildTarget(config.appOrigin, window.location);
const signInNeeded = config !== null && config.signInOrigin !== "" && !isPublicPath(window.location.pathname);

function text(id, value) {
  const node = document.getElementById(id);
  if (node !== null) node.textContent = value;
}

function render() {
  const m = MESSAGES[locale];
  root.lang = locale;
  root.dataset.state = config === null ? "misconfigured" : state.name;
  view.hidden = state.name === "checking" && config !== null;
  for (const button of document.querySelectorAll("[data-locale]")) {
    button.setAttribute("aria-pressed", String(button.dataset.locale === locale));
  }
  text("language-label", m.language);
  if (config === null) {
    text("title", "Sonstellation");
    text("lead", m.misconfigured);
    return;
  }
  const limit = formatElapsed(config.timeoutMs, locale);
  const titles = { timedOut: m.timedOutTitle, returned: m.returnedTitle };
  const leads = { timedOut: m.timedOutLead.replace("{limit}", limit), returned: m.returnedLead };
  text("title", titles[state.name] ?? m.title);
  text("lead", leads[state.name] ?? m.lead);
  text("elapsed-label", m.elapsedLabel);
  text("elapsed", formatElapsed(state.elapsedMs, locale));
  text("forwarding", m.forwarding);
  text("retry", m.retry);
  text("open", m.open);
  document.getElementById("open").href = target;
  document.getElementById("progress").hidden = state.name !== "waking";
  document.getElementById("actions").hidden = state.name !== "timedOut" && state.name !== "returned";
}

// A screen reader hears the wait every quarter of a minute, not every second.
function announce() {
  const quarter = Math.floor(state.elapsedMs / 15_000);
  if (state.name !== "waking" || quarter === announced) return;
  announced = quarter;
  text("status", MESSAGES[locale].stillWaiting.replace("{elapsed}", formatElapsed(state.elapsedMs, locale)));
}

function dispatch(event) {
  const before = state.name;
  state = step(state, event, config);
  if (state.name === "ready") {
    window.clearInterval(timer);
    // replace(): this page leaves no entry in the history, so the back button never returns to a page that forwards again.
    window.location.replace(target);
    return;
  }
  if (state.name === "timedOut" && before !== "timedOut") document.getElementById("title").focus();
  render();
  announce();
}

function probeByFetch(signal) {
  return fetch(config.appOrigin + config.readinessPath, { mode: "cors", credentials: "omit", cache: "no-store", signal }).then((r) => r.ok);
}

// Without a readable answer (no CORS at the app's edge): an image loads only when the web tier itself serves it.
function probeByImage(signal) {
  return new Promise((resolve) => {
    const image = new Image();
    image.onload = () => resolve(true);
    image.onerror = () => resolve(false);
    signal.addEventListener("abort", () => resolve(false));
    image.src = `${config.appOrigin}${config.readinessPath}?wake=${Date.now()}`;
  });
}

// The sign-in service answers nothing this page may read; any answer at all means it is up.
function warmSignIn(signal) {
  return fetch(config.signInOrigin + config.signInWarmPath, { mode: "no-cors", credentials: "omit", cache: "no-store", signal }).then(
    () => true,
  );
}

async function attempt(probe) {
  const controller = new AbortController();
  const limit = window.setTimeout(() => controller.abort(), PROBE_TIMEOUT_MS);
  try {
    return await probe(controller.signal);
  } catch {
    return false;
  } finally {
    window.clearTimeout(limit);
  }
}

async function poll(current) {
  while (current === run && (state.name === "checking" || state.name === "waking")) {
    const started = Date.now();
    const [app, signIn] = await Promise.all([
      appOk ? true : attempt(config.probe === "image" ? probeByImage : probeByFetch),
      !signInNeeded || signInAnswered ? true : attempt(warmSignIn),
    ]);
    if (current !== run) return;
    appOk = app;
    signInAnswered = signIn;
    if (isReady({ appOk, signInNeeded, signInAnswered })) {
      dispatch({ type: "ready" });
      return;
    }
    await new Promise((resolve) => window.setTimeout(resolve, Math.max(0, config.pollMs - (Date.now() - started))));
  }
}

function start() {
  run += 1;
  appOk = false;
  signInAnswered = false;
  announced = 0;
  window.clearInterval(timer);
  timer = window.setInterval(() => dispatch({ type: "tick", now: Date.now() }), 250);
  void poll(run);
}

for (const button of document.querySelectorAll("[data-locale]")) {
  button.addEventListener("click", () => {
    locale = button.dataset.locale === "nl" ? "nl" : "en";
    try {
      window.localStorage.setItem(LOCALE_KEY, locale);
    } catch {
      // Private mode: the choice lasts for this page only.
    }
    render();
  });
}

if (config === null) {
  render();
} else {
  document.getElementById("retry").addEventListener("click", () => {
    dispatch({ type: "retry", now: Date.now() });
    start();
  });
  // Restored from the browser's page cache by the back button: show a link, do not forward again.
  window.addEventListener("pageshow", (event) => {
    if (!event.persisted) return;
    run += 1;
    window.clearInterval(timer);
    dispatch({ type: "returned" });
  });
  render();
  start();
}
