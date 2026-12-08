// The site renders the in-app help with the app's own parser (frontend/src/lib/help), so the two cannot drift apart (ADR 0020).
// Those modules are pure TypeScript with extensionless relative imports. Node runs TypeScript by stripping the types, but asks for the
// file extension; the two hooks below add it and name the format, for files inside that one folder only.
//
// `browserModule` gives the same source with the types stripped, for the search scorer the browser runs. It uses
// `module.stripTypeScriptTypes`, which Node still marks experimental: if that API changes, the build and its tests fail loudly here.
import { existsSync, readFileSync } from "node:fs";
import { registerHooks, stripTypeScriptTypes } from "node:module";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

export const REPO_ROOT = fileURLToPath(new URL("../../", import.meta.url));
const HELP_LIB = join(REPO_ROOT, "frontend", "src", "lib", "help");
const HELP_LIB_URL = pathToFileURL(HELP_LIB).href + "/";

registerHooks({
  resolve(specifier, context, nextResolve) {
    if (context.parentURL?.startsWith(HELP_LIB_URL) && /^\.\.?\//.test(specifier) && !/\.[a-z]+$/.test(specifier)) {
      const url = new URL(`${specifier}.ts`, context.parentURL);
      if (existsSync(fileURLToPath(url))) return nextResolve(url.href, context);
    }
    return nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    if (url.startsWith(HELP_LIB_URL) && url.endsWith(".ts")) return nextLoad(url, { ...context, format: "module-typescript" });
    return nextLoad(url, context);
  },
});

const load = (name) => import(pathToFileURL(join(HELP_LIB, `${name}.ts`)).href);

export const markdown = await load("markdown");
export const guides = await load("guides");
export const releases = await load("releases");
export const glossary = await load("glossary");
export const glossaryMeta = await load("glossary-meta");
export const search = await load("search");

/** A help module as a browser ES module: types stripped, relative imports given their `.js` extension. */
export function browserModule(name) {
  const source = readFileSync(join(HELP_LIB, `${name}.ts`), "utf8").replace(/\r\n/g, "\n");
  return stripTypeScriptTypes(source, { mode: "strip" }).replace(/(from\s+")(\.\/[^"]+)(")/g, "$1$2.js$3");
}
