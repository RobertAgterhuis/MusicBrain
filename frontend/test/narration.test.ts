import { describe, expect, it } from "vitest";
import { isSameSiteRequest, narrationQuery, parseEvent, SseReader } from "@/lib/narration";
import { decimal, priceRows } from "@/lib/admin-prices";

const A = "65f4f0c5-ef9e-490c-aee3-909e7ae6b2ab";
const B = "0383dadf-2a4e-4d10-a46a-e9e041da8eb3";
const REL = "2b5a1c38-6a51-4c9f-9a0e-3c8b2b1f7d10";

describe("narrationQuery (BFF boundary)", () => {
  it("rebuilds the query from validated parts only", () => {
    const q = narrationQuery(new URLSearchParams(`from=${A.toUpperCase()}&to=${B}&types=member_of,credit&evil=1`));
    expect(q).toBeInstanceOf(URLSearchParams);
    expect((q as URLSearchParams).toString()).toBe(`from=${A}&to=${B}&types=member_of%2Ccredit`);
  });

  it("omits types when none are given", () => {
    expect((narrationQuery(new URLSearchParams(`from=${A}&to=${B}`)) as URLSearchParams).has("types")).toBe(false);
  });

  it("forwards writerCredits=true and drops false (D-33)", () => {
    expect((narrationQuery(new URLSearchParams(`from=${A}&to=${B}&writerCredits=true`)) as URLSearchParams).get("writerCredits")).toBe(
      "true",
    );
    expect((narrationQuery(new URLSearchParams(`from=${A}&to=${B}&writerCredits=false`)) as URLSearchParams).has("writerCredits")).toBe(
      false,
    );
  });

  it.each([
    [`from=${A}&to=${B}&writerCredits=1`],
    [`from=${A}`],
    [`from=x&to=${B}`],
    [`from=${A}&to=${A}`],
    [`from=${A}&to=${B}&types=member_of,bogus`],
    [`from=${A}&to=${B}&types=member_of,member_of`],
    [`from=${A}&to=${B}&types=`.concat(Array(20).fill("member_of").join(","))],
  ])("refuses %s", (raw) => {
    expect(typeof narrationQuery(new URLSearchParams(raw))).toBe("string");
  });
});

describe("SseReader", () => {
  const segment = { type: "segment", index: 0, segment: { hopIndex: 0, text: "One.", evidenceRelationIds: [REL] } };

  it("returns complete events and keeps an unfinished tail", () => {
    const r = new SseReader();
    const wire = `event: segment\ndata: ${JSON.stringify(segment)}\n\nevent: end\ndata: {"type":"end","segm`;
    expect(r.feed(wire)).toEqual([segment]);
    expect(r.feed(`entsEmitted":1,"segmentsDropped":0}\n\n`)).toEqual([{ type: "end", segmentsEmitted: 1, segmentsDropped: 0 }]);
  });

  it("handles CRLF line ends and events split mid-line", () => {
    const r = new SseReader();
    const text = `data: ${JSON.stringify(segment)}\r\n\r\n`;
    const out = [...r.feed(text.slice(0, 7)), ...r.feed(text.slice(7))];
    expect(out).toEqual([segment]);
  });

  it("skips malformed and unknown events", () => {
    const r = new SseReader();
    expect(r.feed('data: not json\n\ndata: {"type":"party"}\n\ndata: {"type":"error","code":"rm -rf"}\n\n')).toEqual([]);
  });

  it("refuses an endless event", () => {
    const r = new SseReader();
    expect(() => r.feed("data: " + "x".repeat(70_000))).toThrow();
  });
});

describe("parseEvent", () => {
  it.each([
    ['{"type":"start","narrationId":"n","model":"m","promptVersion":"p","dataVersion":"d","cached":false}', "start"],
    [
      '{"type":"start","narrationId":"n","model":"m","promptVersion":"p","dataVersion":"d","cached":false,"personalDataIncluded":true}',
      "start",
    ],
    ['{"type":"error","code":"quota_exceeded"}', "error"],
    ['{"type":"error","code":"sign_in_required"}', "error"],
    ['{"type":"error","code":"no_key"}', "error"],
    ['{"type":"error","code":"key_other_endpoint"}', "error"],
    ['{"type":"error","code":"key_refused"}', "error"],
    ['{"type":"error","code":"cap_reached"}', "error"],
    ['{"type":"error","code":"price_unknown"}', "error"],
    [`{"type":"segment","index":1,"segment":{"hopIndex":null,"text":"t","evidenceRelationIds":["${REL}"]}}`, "segment"],
  ])("accepts %s", (raw, type) => {
    expect(parseEvent(raw)?.type).toBe(type);
  });

  it.each([
    '{"type":"segment","index":1,"segment":{"hopIndex":"0","text":"t","evidenceRelationIds":[]}}',
    '{"type":"segment","index":1,"segment":{"hopIndex":0,"text":5,"evidenceRelationIds":[]}}',
    '{"type":"segment","index":1,"segment":{"hopIndex":0,"text":"t","evidenceRelationIds":[1]}}',
    '{"type":"start","narrationId":"n"}',
    '{"type":"start","narrationId":"n","model":"m","promptVersion":"p","dataVersion":"d","cached":false,"personalDataIncluded":"yes"}',
    '{"type":"end","segmentsEmitted":1}',
    // D-57: the installation's budget no longer exists; an unknown code is never shown.
    '{"type":"error","code":"global_cap_reached"}',
    "null",
    "[]",
  ])("refuses %s", (raw) => {
    expect(parseEvent(raw)).toBeNull();
  });
});

describe("admin price rows", () => {
  function form(rows: [string, string, string][]) {
    const f = new FormData();
    for (const [m, i, o] of rows) {
      f.append("priceModel", m);
      f.append("priceInput", i);
      f.append("priceOutput", o);
    }
    return f;
  }

  it("keeps filled rows and drops entirely empty ones", () => {
    expect(
      priceRows(
        form([
          [" claude-haiku-5-5 ", "0,10", "0.50"],
          ["", "", ""],
        ]),
      ),
    ).toEqual([{ model: "claude-haiku-5-5", input: "0,10", output: "0.50" }]);
  });

  it("keeps a half-filled row so the form can flag it", () => {
    expect(priceRows(form([["", "1", ""]]))).toHaveLength(1);
  });

  it.each([
    ["0,10", 0.1],
    ["2", 2],
    ["10.0001", 10.0001],
  ])("reads %s as %d", (raw, n) => {
    expect(decimal(raw)).toBe(n);
  });

  it.each(["", "-1", "1e3", "abc", "1.2.3"])("refuses %s", (raw) => {
    expect(decimal(raw)).toBeNaN();
  });
});

describe("isSameSiteRequest (a paid call starts only from this site)", () => {
  it.each([
    [null, true],
    ["same-origin", true],
    ["none", true],
    ["same-site", false],
    ["cross-site", false],
  ])("Sec-Fetch-Site %s → %s", (site, ok) => {
    const h = new Headers();
    if (site) h.set("sec-fetch-site", site);
    expect(isSameSiteRequest(h)).toBe(ok);
  });
});
