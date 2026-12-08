import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import vm from "node:vm";
import {
  MESSAGES,
  buildTarget,
  elapsedParts,
  formatElapsed,
  initialState,
  isPublicPath,
  isReady,
  parseConfig,
  parseOrigin,
  pickLocale,
  step,
} from "../wake-core.mjs";

const APP = "https://app.example.invalid";
const read = (name) => readFileSync(new URL(`../${name}`, import.meta.url), "utf8");

test("an origin is https, or http on this computer, written exactly as an origin", () => {
  assert.equal(parseOrigin(APP), APP);
  assert.equal(parseOrigin("http://127.0.0.1:4010"), "http://127.0.0.1:4010");
  assert.equal(parseOrigin("http://localhost:4010"), "http://localhost:4010");
  for (const bad of [
    "",
    null,
    42,
    "app.example.invalid",
    "http://app.example.invalid",
    `${APP}/`,
    `${APP}/path`,
    "https://user:pw@app.example.invalid",
    "javascript:alert(1)",
    "data:text/html,x",
    "//app.example.invalid",
    "HTTPS://APP.EXAMPLE.INVALID",
  ]) {
    assert.equal(parseOrigin(bad), null, String(bad));
  }
});

test("the target keeps path, query and fragment on the app's origin", () => {
  assert.equal(buildTarget(APP, { pathname: "/", search: "", hash: "" }), `${APP}/`);
  assert.equal(
    buildTarget(APP, { pathname: "/nl/artist/abc", search: "?lens=sound&at=1984", hash: "#connections" }),
    `${APP}/nl/artist/abc?lens=sound&at=1984#connections`,
  );
  assert.equal(buildTarget(APP, { pathname: "/en/shared/a_b-c", search: "", hash: "" }), `${APP}/en/shared/a_b-c`);
  assert.equal(buildTarget(APP, { pathname: "/index.html", search: "", hash: "" }), `${APP}/`);
});

test("no open redirect: a path that could name another host goes to the app's start page", () => {
  for (const pathname of ["//evil.example/x", "/\\evil.example", "\\\\evil.example", "evil.example", "", "/a\nb", "///evil.example"]) {
    const target = buildTarget(APP, { pathname, search: "", hash: "" });
    assert.equal(target, `${APP}/`, JSON.stringify(pathname));
  }
  // A target named in the query is never used: the query only travels along.
  const withParameter = buildTarget(APP, { pathname: "/", search: "?to=https://evil.example&next=//evil.example", hash: "" });
  assert.equal(new URL(withParameter).origin, APP);
  // Whatever the input, the result is on the app's origin or absent.
  for (const pathname of ["/@evil.example", "/.evil.example", "/%2F%2Fevil.example", "/..//evil.example", "/x/../../evil.example"]) {
    assert.equal(new URL(buildTarget(APP, { pathname, search: "?a=b", hash: "#c" })).origin, APP, pathname);
  }
  assert.equal(buildTarget("https://evil.example/path", { pathname: "/", search: "", hash: "" }), null);
  assert.equal(buildTarget(APP, undefined), `${APP}/`);
});

test("settings: the app's address is required, the rest has bounded defaults", () => {
  assert.equal(parseConfig(undefined), null);
  assert.equal(parseConfig({ appOrigin: "http://app.example.invalid" }), null);
  const minimal = parseConfig({ appOrigin: APP });
  assert.deepEqual(minimal, {
    appOrigin: APP,
    probe: "cors",
    readinessPath: "/en/help",
    signInOrigin: "",
    signInWarmPath: "/realms/sonstellation/.well-known/openid-configuration",
    timeoutMs: 180_000,
    pollMs: 2_000,
    graceMs: 700,
  });
  const odd = parseConfig({
    appOrigin: APP,
    probe: "image",
    readinessPath: "//evil.example/x",
    signInOrigin: "https://id.example.invalid/realms",
    timeoutSeconds: 5,
    pollSeconds: 0,
    graceMilliseconds: 99_999,
  });
  assert.equal(odd.probe, "image");
  assert.equal(odd.readinessPath, "/en/help");
  assert.equal(odd.signInOrigin, "");
  assert.equal(odd.timeoutMs, 180_000);
  assert.equal(odd.pollMs, 2_000);
  assert.equal(odd.graceMs, 700);
  assert.equal(parseConfig({ appOrigin: APP, timeoutSeconds: 10, pollSeconds: 1, graceMilliseconds: 0 }).timeoutMs, 10_000);
});

test("ready: the app answers, and sign-in too when the page asked for needs it", () => {
  assert.equal(isReady({ appOk: false, signInNeeded: false, signInAnswered: false }), false);
  assert.equal(isReady({ appOk: true, signInNeeded: false, signInAnswered: false }), true);
  assert.equal(isReady({ appOk: true, signInNeeded: true, signInAnswered: false }), false);
  assert.equal(isReady({ appOk: true, signInNeeded: true, signInAnswered: true }), true);
  assert.equal(isReady({ appOk: false, signInNeeded: true, signInAnswered: true }), false);
  assert.equal(isPublicPath("/en/help"), true);
  assert.equal(isPublicPath("/nl/help/administration"), true);
  assert.equal(isPublicPath("/nl/shared/abc"), true);
  assert.equal(isPublicPath("/en/helpful"), false);
  assert.equal(isPublicPath("/en/artist/x"), false);
  assert.equal(isPublicPath("/"), false);
});

test("states: nothing shown at first, then waking, then timed out; ready forwards from either", () => {
  const config = parseConfig({ appOrigin: APP, timeoutSeconds: 10, graceMilliseconds: 700 });
  let state = initialState(1_000);
  assert.equal(state.name, "checking");
  state = step(state, { type: "tick", now: 1_500 }, config);
  assert.equal(state.name, "checking");
  assert.equal(step(state, { type: "ready" }, config).name, "ready");
  state = step(state, { type: "tick", now: 1_700 }, config);
  assert.deepEqual(state, { name: "waking", startedAt: 1_000, elapsedMs: 700 });
  state = step(state, { type: "tick", now: 6_000 }, config);
  assert.deepEqual(state, { name: "waking", startedAt: 1_000, elapsedMs: 5_000 });
  assert.equal(step(state, { type: "ready" }, config).name, "ready");
  assert.equal(step(state, { type: "retry", now: 6_000 }, config), state);
  state = step(state, { type: "tick", now: 11_000 }, config);
  assert.deepEqual(state, { name: "timedOut", startedAt: 1_000, elapsedMs: 10_000 });
  // After the time limit nothing forwards by itself any more, and the clock stands still.
  assert.equal(step(state, { type: "ready" }, config), state);
  assert.equal(step(state, { type: "tick", now: 99_000 }, config), state);
  assert.equal(step(state, { type: "unknown" }, config), state);
  state = step(state, { type: "retry", now: 20_000 }, config);
  assert.deepEqual(state, { name: "waking", startedAt: 20_000, elapsedMs: 0 });
  // A clock that jumps back never gives a negative wait.
  assert.equal(step(state, { type: "tick", now: 19_000 }, config).elapsedMs, 0);
});

test("back button: a returned page never forwards by itself; retry starts over", () => {
  const config = parseConfig({ appOrigin: APP });
  let state = step(initialState(0), { type: "returned" }, config);
  assert.equal(state.name, "returned");
  assert.equal(step(state, { type: "ready" }, config), state);
  assert.equal(step(state, { type: "tick", now: 5_000 }, config), state);
  state = step(state, { type: "retry", now: 7_000 }, config);
  assert.deepEqual(state, { name: "waking", startedAt: 7_000, elapsedMs: 0 });
});

test("language: the visitor's choice, else Dutch for a Dutch browser, else English", () => {
  assert.equal(pickLocale(["nl-NL", "en"], null), "nl");
  assert.equal(pickLocale(["nl"], null), "nl");
  assert.equal(pickLocale(["en-GB", "nl"], null), "en");
  assert.equal(pickLocale(["nlx"], null), "en");
  assert.equal(pickLocale(["de-DE"], null), "en");
  assert.equal(pickLocale([], null), "en");
  assert.equal(pickLocale(undefined, null), "en");
  assert.equal(pickLocale(["nl-NL"], "en"), "en");
  assert.equal(pickLocale(["en-GB"], "nl"), "nl");
  assert.equal(pickLocale(["nl-NL"], "fr"), "nl");
});

test("elapsed time in words, with singular and plural", () => {
  assert.deepEqual(elapsedParts(-5), { minutes: 0, seconds: 0 });
  assert.deepEqual(elapsedParts(125_900), { minutes: 2, seconds: 5 });
  assert.equal(formatElapsed(0, "en"), "0 seconds");
  assert.equal(formatElapsed(1_000, "en"), "1 second");
  assert.equal(formatElapsed(61_000, "en"), "1 minute 1 second");
  assert.equal(formatElapsed(125_000, "en"), "2 minutes 5 seconds");
  assert.equal(formatElapsed(60_000, "en"), "1 minute");
  assert.equal(formatElapsed(180_000, "nl"), "3 minuten");
  assert.equal(formatElapsed(1_000, "nl"), "1 seconde");
  assert.equal(formatElapsed(125_000, "nl"), "2 minuten 5 seconden");
  assert.equal(formatElapsed(2_000, "xx"), "2 seconds");
});

test("both languages have the same messages", () => {
  assert.deepEqual(Object.keys(MESSAGES.nl), Object.keys(MESSAGES.en));
  for (const locale of ["en", "nl"]) {
    for (const [key, value] of Object.entries(MESSAGES[locale])) {
      const filled = Array.isArray(value) ? value.every((v) => v !== "") : value !== "";
      assert.ok(filled, `${locale}.${key}`);
    }
  }
});

test("the three places that name the app agree: config.js, the policy and the link without JavaScript", () => {
  const context = { window: {} };
  vm.runInNewContext(read("config.js"), context);
  const config = parseConfig(context.window.SONSTELLATION_WAKE);
  assert.notEqual(config, null, "config.js must hold a valid appOrigin");

  const site = JSON.parse(read("staticwebapp.config.json"));
  const policy = Object.fromEntries(
    site.globalHeaders["Content-Security-Policy"].split(";").map((part) => {
      const [name, ...sources] = part.trim().split(/\s+/);
      return [name, sources];
    }),
  );
  const expected = config.signInOrigin === "" ? [config.appOrigin] : [config.appOrigin, config.signInOrigin];
  assert.deepEqual(policy["connect-src"], expected);
  assert.deepEqual(policy["img-src"], ["'self'", config.appOrigin]);
  assert.deepEqual(policy["default-src"], ["'none'"]);
  assert.deepEqual(policy["script-src"], ["'self'"]);
  assert.deepEqual(policy["style-src"], ["'self'"]);
  assert.match(site.globalHeaders["X-Robots-Tag"], /noindex/);

  const html = read("index.html");
  const links = [...html.matchAll(/href="(https?:\/\/[^"]+)"/g)].map((m) => m[1]);
  assert.deepEqual([...new Set(links)], [`${config.appOrigin}/`]);
  assert.match(html, /<meta name="robots" content="noindex, nofollow" \/>/);
  // No request to anyone else: every script, style and picture is the page's own.
  const sources = [...html.matchAll(/(?:src|href)="([^"]+)"/g)].map((m) => m[1]).filter((s) => !s.startsWith(config.appOrigin));
  assert.ok(sources.length > 0 && sources.every((s) => s.startsWith("/") && !s.startsWith("//")), sources.join(" "));
  assert.doesNotMatch(read("wake.css"), /url\(|@import/);
});
