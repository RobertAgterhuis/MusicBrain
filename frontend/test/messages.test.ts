// ADR 0012 parity check: en and nl have the same message ids, no empty values and the same ICU placeholders.
import { describe, expect, it } from "vitest";
import en from "../messages/en.json";
import nl from "../messages/nl.json";

type Tree = { [k: string]: string | Tree };
const flatten = (t: Tree, prefix = ""): Record<string, string> =>
  Object.entries(t).reduce<Record<string, string>>((acc, [k, v]) => {
    const key = prefix ? `${prefix}.${k}` : k;
    return typeof v === "string" ? { ...acc, [key]: v } : { ...acc, ...flatten(v, key) };
  }, {});
// An ICU argument is `{name}` or `{name, type, ...}`; plural/select branch texts (`{No artists found}`) are not arguments.
const placeholders = (s: string) => [...s.matchAll(/\{(\w+)\s*[,}]/g)].map((m) => m[1]).sort();

describe("message catalogues", () => {
  const e = flatten(en as Tree);
  const n = flatten(nl as Tree);
  it("have the same ids", () => expect(Object.keys(n).sort()).toEqual(Object.keys(e).sort()));
  it("have no empty values", () => {
    for (const v of [...Object.values(e), ...Object.values(n)]) expect(v.trim()).not.toBe("");
  });
  it("use the same placeholders per id", () => {
    for (const k of Object.keys(e)) expect(placeholders(n[k] ?? "")).toEqual(placeholders(e[k] ?? ""));
  });
});
