// Design 01 / D-48: the landing footer counts follow the language (D-06): grouped artists, compact connections with one decimal at most.
import { createTranslator } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getCatalogStats } from "@/lib/api-server";
import en from "../messages/en.json";
import nl from "../messages/nl.json";

const counts = (locale: "en" | "nl") => createTranslator({ locale, messages: locale === "en" ? en : nl, namespace: "landing.counts" });

describe("landing footer counts", () => {
  it("are grouped and compact in English", () => {
    const t = counts("en");
    expect(t("artists", { count: 2_412_908 })).toBe("2,412,908 artists");
    expect(t("artists", { count: 1 })).toBe("1 artist");
    expect(t("connections", { count: 9_812_345 })).toBe("9.8M connections");
    expect(t("connections", { count: 13_507_047 })).toBe("13.5M connections");
  });

  it("use Dutch separators and the Dutch compact unit (Intl puts a no-break space before it)", () => {
    const t = counts("nl");
    expect(t("artists", { count: 2_412_908 })).toBe("2.412.908 artiesten");
    expect(t("artists", { count: 1 })).toBe("1 artiest");
    expect(t("connections", { count: 9_812_345 })).toBe("9,8 mln. verbindingen");
    expect(t("connections", { count: 13_507_047 })).toBe("13,5 mln. verbindingen");
  });

  it("show small numbers whole", () => {
    expect(counts("en")("connections", { count: 950 })).toBe("950 connections");
  });
});

describe("getCatalogStats", () => {
  const original = process.env.SONSTELLATION_API_URL;
  beforeEach(() => {
    process.env.SONSTELLATION_API_URL = "http://api.test";
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    process.env.SONSTELLATION_API_URL = original;
  });
  const answer = (status: number, body: unknown) =>
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } })),
    );

  it("reads the counts, int64 strings included", async () => {
    answer(200, { artists: "3058617", connections: 13507047, dataVersion: "mb-1" });
    await expect(getCatalogStats()).resolves.toEqual({ artists: 3_058_617, connections: 13_507_047, dataVersion: "mb-1" });
  });

  it("leaves the counts out when the API is unset, down, failing or answers nonsense", async () => {
    delete process.env.SONSTELLATION_API_URL;
    await expect(getCatalogStats()).resolves.toBeNull();
    process.env.SONSTELLATION_API_URL = "http://api.test";
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => Promise.reject(new TypeError("fetch failed"))),
    );
    await expect(getCatalogStats()).resolves.toBeNull();
    answer(503, { title: "Unavailable" });
    await expect(getCatalogStats()).resolves.toBeNull();
    answer(200, { artists: -1, connections: "many", dataVersion: "mb-1" });
    await expect(getCatalogStats()).resolves.toBeNull();
  });
});
