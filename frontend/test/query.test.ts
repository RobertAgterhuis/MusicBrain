import { describe, expect, it } from "vitest";
import {
  chipsOf,
  parseValue,
  queryBody,
  queryFromParam,
  queryRefusal,
  QUERY_REFUSALS,
  questionText,
  removeAt,
  setValueAt,
  valueText,
  type InterpretedQuery,
} from "@/lib/query";

const base = (where: InterpretedQuery["where"]): InterpretedQuery => ({ schemaVersion: "1.0", find: "artist", where });
const drummers = base({
  all: [
    { field: "kind", op: "eq", value: "person" },
    { not: { field: "country", op: "eq", value: "US" } },
    {
      relation: { type: "member_of", direction: "outgoing", role: "drums" },
      target: {
        kind: "group",
        where: {
          all: [
            { field: "genreFamily", op: "eq", value: "Metal" },
            { field: "beginYear", op: "between", value: [1970, 1979] },
          ],
        },
      },
    },
    {
      any: [
        { field: "genre", op: "eq", value: "thrash metal" },
        { field: "genre", op: "eq", value: "doom metal" },
      ],
    },
  ],
});

describe("queryBody (BFF check, FR-080)", () => {
  it("takes exactly one of a question and a query", () => {
    expect(queryBody({ question: "  British bands\u0007 " })).toEqual({ question: "British bands" });
    expect(queryBody({ interpretedQuery: drummers })).toEqual({ interpretedQuery: drummers });
    expect(queryBody({ question: "x", interpretedQuery: drummers })).toMatch(/not both/);
    expect(queryBody({})).toMatch(/not both/);
    expect(queryBody({ question: null, interpretedQuery: null })).toMatch(/not both/);
    expect(queryBody({ question: "x", sql: "drop" })).toMatch(/Only/);
    expect(queryBody([])).toMatch(/JSON object/);
    expect(queryBody("x")).toMatch(/JSON object/);
    expect(queryBody({ question: " " })).toMatch(/1 to 300/);
    expect(queryBody({ question: "x".repeat(301) })).toMatch(/1 to 300/);
    expect(queryBody({ question: 5 })).toMatch(/1 to 300/);
    expect(queryBody({ interpretedQuery: { ...drummers, schemaVersion: "2.0" } })).toMatch(/schemaVersion/);
    expect(queryBody({ interpretedQuery: { ...drummers, find: "album" } })).toMatch(/schemaVersion/);
    expect(queryBody({ interpretedQuery: { schemaVersion: "1.0", find: "artist", where: [] } })).toMatch(/schemaVersion/);
    expect(queryBody({ interpretedQuery: "{}" })).toMatch(/schemaVersion/);
  });

  it("questionText keeps 300 characters and refuses non-strings", () => {
    expect(questionText("x".repeat(300))).toHaveLength(300);
    expect(questionText(undefined)).toBeNull();
  });

  it("reads a shared ?query= only when it is a query", () => {
    expect(queryFromParam(JSON.stringify(drummers))).toEqual(drummers);
    expect(queryFromParam(null)).toBeNull();
    expect(queryFromParam("{")).toBeNull();
    expect(queryFromParam('{"question":"x"}')).toBeNull();
    expect(queryFromParam(JSON.stringify({ ...drummers, pad: "x".repeat(9000) }))).toBeNull();
  });

  it("passes on only the refusals it knows for a status (D-57: own key, own cap)", () => {
    expect(queryRefusal(401, "sign_in_required")).toBe("sign_in_required");
    expect(queryRefusal(401, "anything")).toBe("sign_in_required");
    expect(queryRefusal(409, "no_key")).toBe("no_key");
    expect(queryRefusal(409, "key_other_endpoint")).toBe("key_other_endpoint");
    expect(queryRefusal(409, "key_refused")).toBe("key_refused");
    expect(queryRefusal(409, "cap_reached")).toBeNull();
    expect(queryRefusal(409, undefined)).toBeNull();
    expect(queryRefusal(429, "quota_exceeded")).toBe("quota_exceeded");
    expect(queryRefusal(429, "cap_reached")).toBe("cap_reached");
    expect(queryRefusal(429, "global_cap_reached")).toBe("rate_limited");
    expect(queryRefusal(429, null)).toBe("rate_limited");
    expect(queryRefusal(503, "price_unknown")).toBe("price_unknown");
    expect(queryRefusal(503, "busy")).toBe("busy");
    expect(queryRefusal(503, "provider_unavailable")).toBe("provider_unavailable");
    expect(queryRefusal(503, { code: "x" })).toBe("provider_unavailable");
    expect(queryRefusal(400, "no_key")).toBeNull();
    expect(queryRefusal(500, "no_key")).toBeNull();
    expect(QUERY_REFUSALS).not.toContain("global_cap_reached");
  });
});

describe("chips", () => {
  it("lists conditions in reading order with an implicit top-level all", () => {
    const chips = chipsOf(drummers.where);
    expect(chips.map((c) => [c.kind, c.depth, c.negated, JSON.stringify(c.path)])).toEqual([
      ["field", 0, false, "[0]"],
      ["field", 0, true, '[1,"not"]'],
      ["relation", 0, false, "[2]"],
      ["field", 1, false, '[2,"target",0]'],
      ["field", 1, false, '[2,"target",1]'],
      ["group", 0, false, "[3]"],
      ["field", 1, false, "[3,0]"],
      ["field", 1, false, "[3,1]"],
    ]);
    expect(chipsOf({ not: { any: [{ field: "name", op: "eq", value: "x" }] } })[0]).toMatchObject({
      kind: "group",
      join: "any",
      negated: true,
    });
    expect(chipsOf({ field: "name", op: "eq", value: "x" })).toHaveLength(1);
    expect(chipsOf({ relation: { type: "credit", direction: "outgoing" }, target: { kind: "any" } })).toHaveLength(1);
  });

  it("removes a condition and drops groups left empty", () => {
    const noCountry = removeAt(drummers, [1, "not"])!;
    expect(chipsOf(noCountry.where)).toHaveLength(7);
    const noGenreFamily = removeAt(removeAt(drummers, [2, "target", 0])!, [2, "target", 0])!;
    expect((noGenreFamily.where as { all: unknown[] }).all[2]).toEqual({
      relation: { type: "member_of", direction: "outgoing", role: "drums" },
      target: { kind: "group" },
    });
    const oneGenre = removeAt(drummers, [3, 0])!;
    expect((oneGenre.where as { all: unknown[] }).all[3]).toEqual({ any: [{ field: "genre", op: "eq", value: "doom metal" }] });
    expect(removeAt(base({ field: "name", op: "eq", value: "x" }), [])).toBeNull();
    expect(removeAt(drummers, [9])).toEqual(drummers);
    expect(removeAt(drummers, [0, "target"])).toEqual(drummers);
  });

  it("sets a value only on a field condition", () => {
    const changed = setValueAt(drummers, [2, "target", 1], [1980, 1989]);
    expect(chipsOf(changed.where)[4]).toMatchObject({ value: [1980, 1989] });
    expect(setValueAt(drummers, [2], "x")).toEqual(drummers);
  });

  it("parses typed values in the shape they had", () => {
    expect(parseValue("GB", " DE ")).toBe("DE");
    expect(parseValue(1960, "1970")).toBe(1970);
    expect(parseValue(1960, "70")).toBeNull();
    expect(parseValue([1960, 1969], "1970, 1979")).toEqual([1970, 1979]);
    expect(parseValue([1960, 1969], "1970")).toBeNull();
    expect(parseValue(["a"], "b, c,")).toEqual(["b", "c"]);
    expect(parseValue(["a"], ",")).toBeNull();
    expect(parseValue("x", "  ")).toBeNull();
    expect(valueText([1960, 1969])).toBe("1960, 1969");
    expect(valueText("GB")).toBe("GB");
  });
});
