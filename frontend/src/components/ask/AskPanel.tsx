"use client";

// FR-080: ask a question in plain language. The AI turns it into a query (shown as chips, editable), the catalogue answers it. Running an
// edited query never calls the model and costs nothing; its canonical form goes into the URL (?query=) so the result can be shared.
import { useCallback, useEffect, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { isOwnKeyCode, ownKeyHref } from "@/lib/own-ai";
import {
  chipsOf,
  MAX_QUESTION_LENGTH,
  parseValue,
  QUERY_REFUSALS,
  queryFromParam,
  removeAt,
  setValueAt,
  valueText,
  type Chip,
  type InterpretedQuery,
  type QueryRefusal,
} from "@/lib/query";
import { artistHref } from "@/state/url-state";

type Artist = { mbid: string; name: string; kind: string; disambiguation?: string | null; country?: string | null };
type Answer = {
  outcome: "found" | "cannot_express" | "invalid" | "timed_out";
  interpretedQuery: InterpretedQuery | null;
  results: Artist[];
  truncated: boolean;
  errors: string[];
  model: string | null;
  dataVersion: string | null;
  rules: string[];
};
type State = { kind: "idle" } | { kind: "busy" } | { kind: "answer"; answer: Answer } | { kind: "error"; code: QueryRefusal | "failed" };

const EXAMPLES = ["exampleBands", "exampleDrummers", "exampleJazz"] as const;
const ERROR_CODES: readonly string[] = QUERY_REFUSALS;

/** One call to the BFF; never throws. */
async function postQuery(body: object): Promise<Exclude<State, { kind: "idle" | "busy" }>> {
  try {
    const response = await fetch("/api/query", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    const data: unknown = await response.json().catch(() => null);
    if (response.status === 200) return { kind: "answer", answer: data as Answer };
    const code = typeof data === "object" && data !== null && "code" in data ? String((data as { code: unknown }).code) : "failed";
    return { kind: "error", code: (ERROR_CODES.includes(code) ? code : "failed") as never };
  } catch {
    return { kind: "error", code: "failed" };
  }
}

export function AskPanel({ initialQuery }: { initialQuery: string | null }) {
  const t = useTranslations("ask");
  const locale = useLocale();
  const [question, setQuestion] = useState("");
  // A shared link starts busy: the effect below runs its query.
  const [state, setState] = useState<State>(() => (queryFromParam(initialQuery) ? { kind: "busy" } : { kind: "idle" }));
  const [draft, setDraft] = useState<InterpretedQuery | null>(null);
  const [edited, setEdited] = useState(false);
  // Bumped when the chip list is rebuilt (new answer, a chip removed), so value inputs start from the query again.
  const [revision, setRevision] = useState(0);

  const apply = useCallback((result: Exclude<State, { kind: "idle" | "busy" }>) => {
    setState(result);
    if (result.kind !== "answer") return;
    const answer = result.answer;
    setDraft(answer.interpretedQuery);
    setEdited(false);
    setRevision((r) => r + 1);
    const url = new URL(window.location.href);
    if (answer.interpretedQuery) url.searchParams.set("query", JSON.stringify(answer.interpretedQuery));
    else url.searchParams.delete("query");
    window.history.replaceState(window.history.state, "", url);
  }, []);

  const send = (body: object) => {
    setState({ kind: "busy" });
    void postQuery(body).then(apply);
  };

  // A shared link (?query=) runs the query once on arrival: no model call.
  useEffect(() => {
    const query = queryFromParam(initialQuery);
    if (!query) return;
    let live = true;
    void postQuery({ interpretedQuery: query }).then((result) => {
      if (live) apply(result);
    });
    return () => {
      live = false;
    };
  }, [initialQuery, apply]);

  const ask = (event: React.FormEvent) => {
    event.preventDefault();
    const q = question.trim();
    if (q) send({ question: q });
  };

  const change = (next: InterpretedQuery | null, rebuilt: boolean) => {
    setDraft(next);
    setEdited(true);
    if (rebuilt) setRevision((r) => r + 1);
  };

  const answer = state.kind === "answer" ? state.answer : null;
  return (
    <div className="flex w-full max-w-3xl flex-col gap-6">
      <form onSubmit={ask} className="flex flex-col gap-3" role="search" aria-label={t("formLabel")}>
        <label htmlFor="ask-question" className="text-small text-text-secondary">
          {t("label")}
        </label>
        <div className="flex flex-wrap gap-3">
          <input
            id="ask-question"
            name="question"
            type="text"
            value={question}
            maxLength={MAX_QUESTION_LENGTH}
            onChange={(e) => setQuestion(e.target.value)}
            placeholder={t("placeholder")}
            className="min-w-0 flex-1 rounded-pill glass px-5 py-3 text-body text-text-primary placeholder:text-text-muted"
            data-testid="ask-question"
          />
          <button
            type="submit"
            disabled={state.kind === "busy" || question.trim() === ""}
            className="rounded-pill bg-accent-starlight px-6 py-3 text-small font-medium text-sky-950 disabled:opacity-60"
            data-testid="ask-submit"
          >
            {t("ask")}
          </button>
        </div>
        <div className="flex flex-wrap items-center gap-2 text-caption text-text-muted">
          <span>{t("try")}</span>
          {EXAMPLES.map((key) => (
            <button
              key={key}
              type="button"
              onClick={() => setQuestion(t(key))}
              className="rounded-pill glass px-3 py-1 hover:text-text-primary"
            >
              {t(key)}
            </button>
          ))}
        </div>
        <p className="text-caption text-text-muted">{t("costNote")}</p>
      </form>

      <div aria-live="polite" aria-busy={state.kind === "busy"}>
        {state.kind === "busy" && (
          <p className="text-small text-text-secondary" data-testid="ask-busy">
            {t("busy")}
          </p>
        )}
        {state.kind === "error" && (
          <div role="status" className="flex flex-wrap items-center gap-3">
            <p className="text-small text-text-secondary" data-testid="ask-error" data-code={state.code}>
              {t(`error.${state.code}`)}
            </p>
            {/* D-57: nobody else's key is ever used, so the way on is the asker's own key (or signing in). */}
            {isOwnKeyCode(state.code) ? (
              <a
                className="rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-medium text-sky-950"
                href={ownKeyHref(state.code, locale, `/${locale}/ask`)}
                data-testid="ask-own-key"
              >
                {t(`ownKey.${state.code}`)}
              </a>
            ) : null}
          </div>
        )}
        {answer && (
          <section
            aria-labelledby="ask-answer-title"
            className="flex flex-col gap-5"
            data-testid="ask-answer"
            data-outcome={answer.outcome}
          >
            <h2 id="ask-answer-title" className="eyebrow text-text-muted">
              {t(`outcome.${answer.outcome}`)}
            </h2>
            {answer.errors.length > 0 && (
              <ul className="list-disc pl-5 text-caption text-text-secondary" data-testid="ask-errors">
                {answer.errors.map((e) => (
                  <li key={e}>{e}</li>
                ))}
              </ul>
            )}
            {draft && <QueryChips query={draft} revision={revision} onChange={change} />}
            {draft && (
              <div className="flex flex-wrap items-center gap-3">
                <button
                  type="button"
                  disabled={!edited}
                  onClick={() => send({ interpretedQuery: draft })}
                  className="rounded-pill glass px-4 py-2 text-small text-text-primary disabled:opacity-50"
                  data-testid="ask-run"
                >
                  {t("runAgain")}
                </button>
                <span className="text-caption text-text-muted">{t("runAgainNote")}</span>
              </div>
            )}
            {answer.outcome === "found" && <Results answer={answer} />}
            <p className="text-caption text-text-muted" data-testid="ask-provenance">
              {answer.model ? t("interpretedBy", { model: answer.model }) : t("editedQuery")}{" "}
              {t("rules", { rules: answer.rules.join(", ") })}
              {answer.dataVersion ? ` · ${t("dataVersion", { version: answer.dataVersion })}` : ""}
            </p>
          </section>
        )}
      </div>
    </div>
  );
}

function Results({ answer }: { answer: Answer }) {
  const t = useTranslations("ask");
  if (answer.results.length === 0) return <p className="text-body text-text-secondary">{t("noResults")}</p>;
  return (
    <div>
      <ol className="flex flex-col gap-2" data-testid="ask-results">
        {answer.results.map((a) => (
          <li key={a.mbid} className="text-body">
            <Link href={artistHref(a.mbid)} className="text-text-primary underline-offset-2 hover:underline">
              {a.name}
            </Link>
            <span className="ml-2 text-caption text-text-muted">{[a.disambiguation, a.country].filter((x) => x).join(" · ")}</span>
          </li>
        ))}
      </ol>
      {answer.truncated && <p className="mt-2 text-caption text-text-muted">{t("truncated", { count: answer.results.length })}</p>}
    </div>
  );
}

function QueryChips({
  query,
  revision,
  onChange,
}: {
  query: InterpretedQuery;
  revision: number;
  onChange: (q: InterpretedQuery | null, rebuilt: boolean) => void;
}) {
  const t = useTranslations("ask");
  const label = useLabel();
  const chips = chipsOf(query.where);
  return (
    <ul className="flex flex-col gap-2" aria-label={t("chipsLabel")} data-testid="ask-chips">
      {chips.map((chip) => (
        <li
          key={`${revision}:${JSON.stringify(chip.path)}`}
          style={{ marginLeft: `${chip.depth * 1.5}rem` }}
          className="flex flex-wrap items-center gap-2"
          data-kind={chip.kind}
        >
          <span className="rounded-chip border border-glass-border px-2 py-1 text-small text-text-primary">
            {chip.negated && <span className="mr-1 text-accent-starlight">{t("not")}</span>}
            <ChipLabel chip={chip} />
          </span>
          {chip.kind === "field" && <ValueInput chip={chip} onValue={(value) => onChange(setValueAt(query, chip.path, value), false)} />}
          <button
            type="button"
            onClick={() => onChange(removeAt(query, chip.path), true)}
            aria-label={t("remove")}
            disabled={chips.length === 1}
            className="rounded-pill glass px-2 py-1 text-caption text-text-secondary hover:text-text-primary disabled:opacity-40"
          >
            ×
          </button>
        </li>
      ))}
      {query.orderBy && query.orderBy.length > 0 && (
        <li className="text-caption text-text-muted">
          {t("orderBy", {
            fields: query.orderBy.map((o) => `${label(`order.${o.field}`, o.field)} ${t(`direction.${o.direction}`)}`).join(", "),
          })}
        </li>
      )}
    </ul>
  );
}

/** A label for a value from the API's enums; an unknown one (a newer API) shows as is. */
function useLabel() {
  const t = useTranslations("ask");
  return (key: string, raw: string) => (t.has(key as never) ? t(key as never) : raw);
}

function ChipLabel({ chip }: { chip: Chip }) {
  const t = useTranslations("ask");
  const label = useLabel();
  if (chip.kind === "group") return <>{t(`group.${chip.join}`)}</>;
  if (chip.kind === "relation") {
    const role = chip.role ? ` (${chip.role})` : "";
    return (
      <>
        {label(`relation.${chip.type}.${chip.direction}`, chip.type)} {label(`target.${chip.targetKind}`, chip.targetKind)}
        {role}
      </>
    );
  }
  return (
    <>
      {label(`field.${chip.field}`, chip.field)} {label(`op.${chip.op}`, chip.op)}
    </>
  );
}

function ValueInput({
  chip,
  onValue,
}: {
  chip: Extract<Chip, { kind: "field" }>;
  onValue: (v: NonNullable<ReturnType<typeof parseValue>>) => void;
}) {
  const t = useTranslations("ask");
  const label = useLabel();
  const [text, setText] = useState(valueText(chip.value));
  const [invalid, setInvalid] = useState(false);
  return (
    <input
      type="text"
      value={text}
      aria-label={t("valueOf", { field: label(`field.${chip.field}`, chip.field) })}
      aria-invalid={invalid || undefined}
      onChange={(e) => {
        setText(e.target.value);
        const value = parseValue(chip.value, e.target.value);
        setInvalid(value === null);
        if (value !== null) onValue(value);
      }}
      className="w-40 rounded-chip glass px-2 py-1 text-small text-text-primary aria-[invalid]:border-red-400"
      data-testid={`ask-value-${chip.field}`}
    />
  );
}
