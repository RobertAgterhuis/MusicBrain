// BFF boundary validation (search / neighbourhood routes).
import { describe, expect, it } from "vitest";
import { forwardHeaders, intParam, mapUpstreamStatus, readBodyCapped, searchText } from "@/lib/bff";
import { confidenceDisplay, formatPartialDate, formatPeriodYears, licence } from "@/lib/format";

describe("bff validation", () => {
  it("accepts and trims search text, rejects empty and over-long input", () => {
    expect(searchText("  King’s X ")).toBe("King’s X");
    expect(searchText("a\u0000b")).toBe("a b");
    expect(searchText("   ")).toBeNull();
    expect(searchText(null)).toBeNull();
    expect(searchText("x".repeat(101))).toBeNull();
  });

  it("parses bounded integers", () => {
    expect(intParam(null, 1, 20, 8)).toBe(8);
    expect(intParam("20", 1, 20, 8)).toBe(20);
    expect(intParam("21", 1, 20, 8)).toBeNull();
    expect(intParam("1.5", 1, 20, 8)).toBeNull();
    expect(intParam("-1", 1, 20, 8)).toBeNull();
  });

  it("never leaks upstream server errors", () => {
    expect(mapUpstreamStatus(404)).toBe(404);
    expect(mapUpstreamStatus(304)).toBe(304);
    expect(mapUpstreamStatus(500)).toBe(502);
    expect(mapUpstreamStatus(501)).toBe(502);
  });

  it("passes the API's own refusal of the caller on (D-60): not signed in, or nothing on the user list", () => {
    expect(mapUpstreamStatus(401)).toBe(401);
    expect(mapUpstreamStatus(403)).toBe(403);
  });

  it("forwards conditional and forwarding headers only", () => {
    const req = new Request("https://x.test", { headers: { "If-None-Match": '"abc"', Cookie: "secret=1", "X-Forwarded-For": "1.2.3.4" } });
    // Without a trusted proxy (default) the caller's X-Forwarded-For is never passed on; cookies never are.
    expect(forwardHeaders(req)).toEqual({ "If-None-Match": '"abc"' });
  });
});

describe("locale formatting (D-06)", () => {
  it("formats partial dates per locale", () => {
    expect(formatPartialDate("en", "1979")).toBe("1979");
    expect(formatPartialDate("en", "1950-09-03")).toBe("3 Sept 1950");
    expect(formatPartialDate("nl", "1950-09-03")).toBe("3 sep 1950");
  });

  it("formats periods as years", () => {
    const words = { present: "present", unknown: "?" };
    expect(formatPeriodYears({ begin: "1985", end: null, ended: false }, words)).toBe("1985 – present");
    expect(formatPeriodYears({ begin: "1997-01", end: "2000", ended: true }, words)).toBe("1997 – 2000");
    expect(formatPeriodYears({ begin: null, end: null, ended: false }, words)).toBe("");
  });

  it("maps confidence and licences for display", () => {
    expect(confidenceDisplay(1)).toEqual({ dots: 5, level: "high" });
    expect(confidenceDisplay("0.5")).toEqual({ dots: 3, level: "low" });
    expect(licence("CC0-1.0")?.label).toBe("CC0");
    expect(licence("proprietary-terms")).toBeNull();
  });
});

describe("readBodyCapped (security review 3.7)", () => {
  const stream = (parts: string[]) =>
    new ReadableStream<Uint8Array>({
      start(c) {
        for (const p of parts) c.enqueue(new TextEncoder().encode(p));
        c.close();
      },
    });
  const req = (body: ReadableStream<Uint8Array> | string | null, headers: Record<string, string> = {}) =>
    new Request("http://x/", { method: "POST", body, headers, duplex: "half" } as RequestInit);

  it("reads a body within the cap", async () => {
    expect(await readBodyCapped(req('{"a":"é"}'), 16)).toBe('{"a":"é"}');
    expect(await readBodyCapped(req(null), 16)).toBe("");
  });

  it("gives up on a streamed body without Content-Length as soon as it passes the cap", async () => {
    let pulled = 0;
    const endless = new ReadableStream<Uint8Array>({
      pull(c) {
        pulled++;
        c.enqueue(new Uint8Array(1024));
      },
    });
    expect(await readBodyCapped(req(endless), 4096)).toBeNull();
    expect(pulled).toBeLessThan(10);
    expect(await readBodyCapped(req(stream(["ab", "cd"])), 3)).toBeNull();
  });

  it("refuses a declared length over the cap or not a number, and invalid UTF-8", async () => {
    expect(await readBodyCapped(req("x", { "content-length": "999" }), 16)).toBeNull();
    expect(await readBodyCapped(req("x", { "content-length": "abc" }), 16)).toBeNull();
    const bad = new ReadableStream<Uint8Array>({
      start(c) {
        c.enqueue(new Uint8Array([0xff, 0xfe]));
        c.close();
      },
    });
    expect(await readBodyCapped(req(bad), 16)).toBeNull();
  });
});
