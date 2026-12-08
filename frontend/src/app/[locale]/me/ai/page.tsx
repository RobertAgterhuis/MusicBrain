// D-57 "AI and your key" + FR-111 / ADR 0011 §5: the visitor's own AI key (write-only: set, replace, remove), this month's usage and
// estimated cost, their own monthly cap, and per scope whether the AI may use their own notes and links. Every story and question the
// visitor asks for runs on their own key and on nobody else's; the installation has none. Plain form posts (works without JavaScript).
// Server-rendered with the visitor's token; not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { ExternalLink } from "@/components/ExternalLink";
import { SiteHeader } from "@/components/SiteHeader";
import { routing } from "@/i18n/routing";
import { consentOutcome, isConsentScope } from "@/lib/consent";
import { localeTag } from "@/lib/format";
import { meApi, pageToken } from "@/lib/me-server";
import { capUsedPercent, MAX_CAP_EUR, MAX_KEY_LENGTH, ownAiOutcome } from "@/lib/own-ai";

type Params = Promise<{ locale: string }>;
type Search = Promise<{ consent?: string | string[]; ai?: string | string[] }>;

const one = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v);
const button = "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight";
const primary = "rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-medium text-sky-950";
const input =
  "mt-1 w-full max-w-[32rem] rounded-card border border-glass-border bg-sky-800/80 px-3 py-2 text-small text-text-primary aria-[invalid=true]:border-state-danger";
const USAGE_KINDS = ["path", "query"] as const;

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "ownAi" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function OwnAiPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("ownAi");
  const tc = await getTranslations("consent");
  const search = await searchParams;
  const consentResult = consentOutcome(one(search.consent));
  const aiResult = ownAiOutcome(one(search.ai));
  const token = await pageToken();
  const api = token ? await meApi(token) : null;
  const [own, consents] = api
    ? await Promise.all([
        api
          .GET("/api/v1/me/ai", {})
          .then((r) => r.data ?? null)
          .catch(() => null),
        api
          .GET("/api/v1/me/consents", {})
          .then((r) => r.data ?? null)
          .catch(() => null),
      ])
    : [null, null];

  const tag = localeTag(locale);
  const date = (iso: string) =>
    new Intl.DateTimeFormat(tag, { dateStyle: "long", timeStyle: "short", timeZone: "UTC" }).format(new Date(iso));
  const euro = (amount: number) =>
    new Intl.NumberFormat(tag, { style: "currency", currency: "EUR", minimumFractionDigits: 2, maximumFractionDigits: 4 }).format(amount);
  const count = (n: number | string) => new Intl.NumberFormat(tag).format(Number(n));
  const providerOf = (p: string | undefined) => (p === "openai-compatible" ? "openai-compatible" : "anthropic");
  const keyFailed = aiResult === "keyInvalid";
  const capFailed = aiResult === "capInvalid";

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/me/ai" locale={locale} />
      <main id="main" className="mx-auto max-w-[900px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <h1 className="font-display text-h1 text-text-primary">{t("title")}</h1>
        <p className="mt-3 max-w-[70ch] text-body text-text-secondary">{t("intro")}</p>
        {aiResult ? (
          <p role="status" className="mt-4 text-small text-text-primary" data-testid="own-ai-outcome" data-outcome={aiResult}>
            {t(`outcome.${aiResult}`)}
          </p>
        ) : null}
        {consentResult ? (
          <p role="status" className="mt-4 text-small text-text-primary" data-testid="consent-outcome" data-outcome={consentResult}>
            {tc(`outcome.${consentResult}`)}
          </p>
        ) : null}
        {!token ? (
          <p className="mt-6 text-body text-text-secondary" data-testid="consent-signed-out">
            {t("signInFirst")}{" "}
            <a className="underline" href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/me/ai`)}`}>
              {tc("signIn")}
            </a>
          </p>
        ) : !own || !consents ? (
          <p className="mt-6 text-body text-text-secondary" role="alert">
            {t("unavailable")}
          </p>
        ) : (
          <>
            <section
              id="key"
              aria-labelledby="own-ai-key-title"
              className="mt-8 scroll-mt-24 rounded-card glass p-4"
              data-testid="own-ai-key"
            >
              <h2 id="own-ai-key-title" className="font-display text-h3 text-text-primary">
                {t("key.title")}
              </h2>
              <p className="mt-2 max-w-[70ch] text-small text-text-secondary" data-testid="own-ai-provider">
                {t(`key.provider.${providerOf(own.provider)}`, {
                  address: own.baseUrl ?? "",
                  narrationModel: own.narrationModel,
                  queryModel: own.queryModel,
                })}
              </p>
              <p
                className="mt-3 text-small text-text-primary"
                data-testid="own-ai-key-state"
                data-state={own.key.state}
                id="own-ai-key-state"
              >
                {own.key.state === "usable"
                  ? t("key.usable", { date: own.key.setAt ? date(own.key.setAt) : "" })
                  : own.key.state === "other_endpoint"
                    ? t("key.otherEndpoint")
                    : t("key.notSet")}
                {own.key.state !== "not_set" && own.key.hint ? (
                  <>
                    {" "}
                    <span data-testid="own-ai-key-hint">{t("key.hint", { hint: own.key.hint })}</span>
                  </>
                ) : null}
              </p>
              <form method="post" action="/api/me/ai" className="mt-4" data-testid="own-ai-key-form">
                <input type="hidden" name="locale" value={locale} />
                <input type="hidden" name="action" value="setKey" />
                <label className="block text-small text-text-secondary" htmlFor="own-ai-key-input">
                  {own.key.state === "not_set" ? t("key.label") : t("key.labelReplace")}
                </label>
                <input
                  id="own-ai-key-input"
                  name="key"
                  type="password"
                  required
                  maxLength={MAX_KEY_LENGTH + 100}
                  autoComplete="off"
                  autoCapitalize="none"
                  autoCorrect="off"
                  spellCheck={false}
                  className={input}
                  aria-invalid={keyFailed}
                  aria-describedby={keyFailed ? "own-ai-key-error own-ai-key-hint" : "own-ai-key-hint"}
                  data-testid="own-ai-key-input"
                />
                {keyFailed ? (
                  <p id="own-ai-key-error" className="mt-1 text-caption text-state-danger">
                    {t("key.invalid")}
                  </p>
                ) : null}
                <p id="own-ai-key-hint" className="mt-1 max-w-[70ch] text-caption text-text-muted">
                  {t("key.writeOnly")}
                </p>
                <button type="submit" className={`${primary} mt-3`} data-testid="own-ai-key-save">
                  {own.key.state === "not_set" ? t("key.save") : t("key.replace")}
                </button>
              </form>
              {own.key.state !== "not_set" ? (
                <form method="post" action="/api/me/ai" className="mt-3" data-testid="own-ai-key-remove-form">
                  <input type="hidden" name="locale" value={locale} />
                  <input type="hidden" name="action" value="removeKey" />
                  <button type="submit" className={button} aria-describedby="own-ai-key-state" data-testid="own-ai-key-remove">
                    {t("key.remove")}
                  </button>
                </form>
              ) : null}
              <ul className="mt-4 max-w-[70ch] list-disc space-y-1 pl-5 text-small text-text-secondary">
                <li>{t("key.onlyYours")}</li>
                <li>{t("key.youPay")}</li>
                <li>
                  {providerOf(own.provider) === "anthropic" ? (
                    <>
                      {t("key.whereAnthropic")}{" "}
                      <ExternalLink className="underline" href="https://console.anthropic.com/" icon>
                        console.anthropic.com
                      </ExternalLink>
                    </>
                  ) : (
                    t("key.whereOther")
                  )}
                </li>
                <li>{t("key.without")}</li>
              </ul>
            </section>

            <section
              id="usage"
              aria-labelledby="own-ai-usage-title"
              className="mt-6 scroll-mt-24 rounded-card glass p-4"
              data-testid="own-ai-usage"
            >
              <h2 id="own-ai-usage-title" className="font-display text-h3 text-text-primary">
                {t("usage.title", {
                  month: new Intl.DateTimeFormat(tag, { month: "long", year: "numeric", timeZone: "UTC" }).format(
                    new Date(`${own.month}-01T00:00:00Z`),
                  ),
                })}
              </h2>
              <p className="mt-2 text-small text-text-primary" data-testid="own-ai-spent">
                {t("usage.spent", { spent: euro(Number(own.spentEur)), cap: euro(Number(own.monthlyCapEur)) })}
              </p>
              <meter
                className="mt-2 h-2 w-full max-w-[32rem]"
                min={0}
                max={100}
                value={capUsedPercent(Number(own.spentEur), Number(own.monthlyCapEur))}
                aria-label={t("usage.meter")}
                data-testid="own-ai-meter"
              />
              <div className="relative mt-4 overflow-x-auto">
                <table className="w-full max-w-[44rem] text-left text-small" data-testid="own-ai-usage-table">
                  <caption className="sr-only">{t("usage.caption")}</caption>
                  <thead>
                    <tr className="text-caption text-text-muted">
                      <th scope="col" className="py-1 pr-4 font-normal">
                        {t("usage.kind")}
                      </th>
                      <th scope="col" className="py-1 pr-4 font-normal">
                        {t("usage.today")}
                      </th>
                      <th scope="col" className="py-1 pr-4 font-normal">
                        {t("usage.thisMonth")}
                      </th>
                      <th scope="col" className="py-1 pr-4 font-normal">
                        {t("usage.tokens")}
                      </th>
                      <th scope="col" className="py-1 font-normal">
                        {t("usage.cost")}
                      </th>
                    </tr>
                  </thead>
                  <tbody className="tabular text-text-primary">
                    {USAGE_KINDS.map((kind) => {
                      const line = own.usage.find((u) => u.kind === kind);
                      const limit = kind === "path" ? own.narrationsPerDay : own.queriesPerDay;
                      return (
                        <tr key={kind} className="border-t border-glass-border" data-testid={`own-ai-usage-${kind}`}>
                          <th scope="row" className="py-1.5 pr-4 font-normal text-text-secondary">
                            {t(`usage.kinds.${kind}`)}
                          </th>
                          <td className="py-1.5 pr-4">{t("usage.ofLimit", { used: count(line?.callsToday ?? 0), limit: count(limit) })}</td>
                          <td className="py-1.5 pr-4">{count(line?.callsThisMonth ?? 0)}</td>
                          <td className="py-1.5 pr-4">
                            {t("usage.inOut", { input: count(line?.inputTokens ?? 0), output: count(line?.outputTokens ?? 0) })}
                          </td>
                          <td className="py-1.5">{euro(Number(line?.costEur ?? 0))}</td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
              <p className="mt-3 max-w-[70ch] text-caption text-text-muted">{t("usage.estimate")}</p>
            </section>

            <section
              id="cap"
              aria-labelledby="own-ai-cap-title"
              className="mt-6 scroll-mt-24 rounded-card glass p-4"
              data-testid="own-ai-cap"
            >
              <h2 id="own-ai-cap-title" className="font-display text-h3 text-text-primary">
                {t("cap.title")}
              </h2>
              <p className="mt-2 max-w-[70ch] text-small text-text-secondary">{t("cap.what")}</p>
              <form method="post" action="/api/me/ai" className="mt-3" data-testid="own-ai-cap-form">
                <input type="hidden" name="locale" value={locale} />
                <input type="hidden" name="action" value="setCap" />
                <label className="block text-small text-text-secondary" htmlFor="own-ai-cap-input">
                  {t("cap.label")}
                </label>
                <input
                  id="own-ai-cap-input"
                  name="cap"
                  type="text"
                  inputMode="decimal"
                  required
                  maxLength={10}
                  defaultValue={new Intl.NumberFormat(tag, {
                    minimumFractionDigits: 2,
                    maximumFractionDigits: 2,
                    useGrouping: false,
                  }).format(Number(own.monthlyCapEur))}
                  autoComplete="off"
                  className={`${input} max-w-[10rem]`}
                  aria-invalid={capFailed}
                  aria-describedby={capFailed ? "own-ai-cap-error own-ai-cap-hint" : "own-ai-cap-hint"}
                  data-testid="own-ai-cap-input"
                />
                {capFailed ? (
                  <p id="own-ai-cap-error" className="mt-1 text-caption text-state-danger">
                    {t("cap.invalid", { max: count(MAX_CAP_EUR) })}
                  </p>
                ) : null}
                <p id="own-ai-cap-hint" className="mt-1 text-caption text-text-muted" data-testid="own-ai-cap-default">
                  {own.capIsDefault ? t("cap.isDefault") : t("cap.isChosen")}
                </p>
                <button type="submit" className={`${button} mt-3`} data-testid="own-ai-cap-save">
                  {t("cap.save")}
                </button>
              </form>
            </section>

            <section id="notes" aria-labelledby="own-ai-consent-title" className="mt-6 scroll-mt-24">
              <h2 id="own-ai-consent-title" className="font-display text-h2 text-text-primary">
                {tc("title")}
              </h2>
              <p className="mt-2 max-w-[70ch] text-small text-text-secondary">{tc("intro")}</p>
              <p className="mt-3 text-small text-text-secondary" data-testid="consent-provider">
                {tc("provider", { provider: tc(`providerName.${providerOf(consents.provider)}`) })}
              </p>
              {!consents.ownKeyUsable ? (
                <p className="mt-3 rounded-card border border-glass-border p-3 text-small text-text-primary" data-testid="consent-inactive">
                  {tc("inactive")}
                </p>
              ) : null}
              <ul className="mt-4 space-y-4" data-testid="consent-scopes">
                {consents.scopes
                  .filter((s) => isConsentScope(s.scope))
                  .map((s) => {
                    const scope = s.scope as "notes" | "personalLinks";
                    const state =
                      s.active && s.grantedAt
                        ? tc("on", { date: date(s.grantedAt) })
                        : s.revokedAt
                          ? tc("offSince", { date: date(s.revokedAt) })
                          : tc("off");
                    return (
                      <li
                        key={scope}
                        className="rounded-card glass p-4"
                        data-testid={`consent-${scope}`}
                        data-active={s.active ? "true" : "false"}
                      >
                        <h3 id={`consent-${scope}-title`} className="font-display text-h3 text-text-primary">
                          {tc(`scope.${scope}.title`)}
                        </h3>
                        <p className="mt-2 text-small text-text-secondary">{tc(`scope.${scope}.what`)}</p>
                        <p className="mt-2 text-small text-text-primary" data-testid={`consent-${scope}-state`}>
                          {state}
                        </p>
                        <form method="post" action="/api/me/consents" className="mt-3">
                          <input type="hidden" name="locale" value={locale} />
                          <input type="hidden" name="scope" value={scope} />
                          <input type="hidden" name="action" value={s.active ? "revoke" : "grant"} />
                          <button
                            type="submit"
                            className={button}
                            aria-describedby={`consent-${scope}-title`}
                            data-testid={`consent-${scope}-toggle`}
                          >
                            {s.active ? tc("revoke") : tc("grant")}
                          </button>
                        </form>
                      </li>
                    );
                  })}
              </ul>
              <p className="mt-6 max-w-[70ch] text-small text-text-secondary">{tc("how")}</p>
              <p className="mt-2 max-w-[70ch] text-small text-text-secondary">{tc("thirdParties")}</p>
            </section>
          </>
        )}
        <p className="mt-8 text-small">
          <a className="underline text-text-secondary hover:text-text-primary" href={`/${locale}/me/account`}>
            {tc("back")}
          </a>
        </p>
      </main>
    </div>
  );
}
