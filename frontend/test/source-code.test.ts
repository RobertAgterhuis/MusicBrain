import { describe, expect, it } from "vitest";
import { DEFAULT_SOURCE_URL, sourceCodeUrl } from "@/lib/source-code";

describe("sourceCodeUrl (AGPL section 13)", () => {
  it("is the project's repository when nothing is configured", () => {
    expect(sourceCodeUrl(undefined)).toBe(DEFAULT_SOURCE_URL);
    expect(sourceCodeUrl("")).toBe(DEFAULT_SOURCE_URL);
    expect(sourceCodeUrl("   ")).toBe(DEFAULT_SOURCE_URL);
    expect(DEFAULT_SOURCE_URL).toBe("https://github.com/RobertAgterhuis/sonstellation");
  });

  it("is the configured address of a modified version", () => {
    expect(sourceCodeUrl("https://git.example.org/fork/sonstellation")).toBe("https://git.example.org/fork/sonstellation");
    expect(sourceCodeUrl("  https://git.example.org/fork  ")).toBe("https://git.example.org/fork");
  });

  it("never becomes a link that is not plain https: a broken setting falls back to the project's repository", () => {
    for (const bad of [
      "javascript:alert(1)",
      "data:text/html,x",
      "http://git.example.org/fork",
      "//git.example.org/fork",
      "git.example.org/fork",
      "https://user:secret@git.example.org/fork",
      "https://",
      "not a url",
    ]) {
      expect(sourceCodeUrl(bad), bad).toBe(DEFAULT_SOURCE_URL);
    }
  });
});
