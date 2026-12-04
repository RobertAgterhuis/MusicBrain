import type { routing } from "./i18n/routing";
import type messages from "../messages/en.json";

// Type-safe message ids (ADR 0012).
declare module "next-intl" {
  interface AppConfig {
    Locale: (typeof routing.locales)[number];
    Messages: typeof messages;
  }
}
