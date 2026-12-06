// D-41: share tokens never reach telemetry.
import { describe, expect, it } from "vitest";
import { redactShareTokens, redactSpan } from "@/lib/telemetry-redaction";

const TOKEN = "ab_-".repeat(5) + "cd"; // 22 characters of the base64url alphabet

describe("redactShareTokens", () => {
  it.each([
    [`/en/shared/${TOKEN}`, "/en/shared/{token}"],
    [`http://api:8080/api/v1/shared/maps/${TOKEN}`, "http://api:8080/api/v1/shared/maps/{token}"],
    [`/nl/shared/${TOKEN}?x=1`, "/nl/shared/{token}?x=1"],
    ["GET /[locale]/shared/[token]", "GET /[locale]/shared/[token]"],
    ["/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46", "/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46"],
  ])("%s → %s", (input, expected) => expect(redactShareTokens(input)).toBe(expected));
});

describe("redactSpan", () => {
  it("rewrites the name and every string attribute, nothing else", () => {
    const span = {
      name: `GET /en/shared/${TOKEN}`,
      attributes: { "http.target": `/en/shared/${TOKEN}`, "http.status_code": 200, "next.route": "/[locale]/shared/[token]" },
    };
    redactSpan(span);
    expect(span).toEqual({
      name: "GET /en/shared/{token}",
      attributes: { "http.target": "/en/shared/{token}", "http.status_code": 200, "next.route": "/[locale]/shared/[token]" },
    });
  });
});
