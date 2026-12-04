import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";

// 404 inside a locale (unknown or malformed artist id, FR-003).
export default async function NotFound() {
  const t = await getTranslations("notFound");
  return (
    <main id="main" className="night-sky grid min-h-screen place-items-center px-6 text-center">
      <div className="max-w-lg">
        <h1 className="font-display text-display text-text-primary">{t("title")}</h1>
        <p className="mt-4 text-body text-text-secondary">{t("body")}</p>
        <Link href="/" className="mt-8 inline-block rounded-pill bg-accent-starlight px-5 py-2 font-medium text-sky-950">
          {t("back")}
        </Link>
      </div>
    </main>
  );
}
