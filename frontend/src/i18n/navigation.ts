import { createNavigation } from "next-intl/navigation";
import { routing } from "./routing";

// Locale-aware Link/redirect (ADR 0012); use these instead of next/link in app code.
export const { Link, redirect, usePathname, useRouter, getPathname } = createNavigation(routing);
