// AGPL-3.0 section 13: everyone who uses the program over a network must be offered its source. The app links to it from the pages a
// visitor can reach without an account (sign-in screen, help) and from the landing page. Whoever runs a modified version points the link
// at their own source with SONSTELLATION_SOURCE_URL; anything that is not a plain https address falls back to the project's repository,
// so a broken setting never removes the link or turns it into something else.

export const DEFAULT_SOURCE_URL = "https://github.com/RobertAgterhuis/sonstellation";

export function sourceCodeUrl(configured: string | undefined = process.env.SONSTELLATION_SOURCE_URL): string {
  const value = configured?.trim();
  if (!value) return DEFAULT_SOURCE_URL;
  let url: URL;
  try {
    url = new URL(value);
  } catch {
    return DEFAULT_SOURCE_URL;
  }
  if (url.protocol !== "https:" || !url.hostname || url.username || url.password) return DEFAULT_SOURCE_URL;
  return value;
}
