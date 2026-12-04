import { defineRouting } from "next-intl/routing";

// ADR 0012: English (British) is the default, Dutch the second language; locale prefix in the URL.
export const routing = defineRouting({
  locales: ["en", "nl"],
  defaultLocale: "en",
  localePrefix: "always",
});

export type Locale = (typeof routing.locales)[number];
