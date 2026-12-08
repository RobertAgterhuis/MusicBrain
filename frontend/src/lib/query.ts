// FR-080: natural-language questions in the web tier — the BFF's request check and the chip model of an interpreted query
// (contracts/query-schema.json). Pure functions, no React. The API is the authority: it reads and validates every query again
// (query-schema-v1, query-validate-v1); these helpers only shape what the browser sends and shows.

export const MAX_QUESTION_LENGTH = 300;
export const MAX_QUERY_BYTES = 8_192;

export type QueryValue = string | number | string[] | number[];
export type FieldCondition = { field: string; op: string; value: QueryValue };
export type RelationCondition = {
  relation: { type: string; direction: string; role?: string; timing?: string };
  target: { kind: string; where?: Condition };
};
export type Condition = { all: Condition[] } | { any: Condition[] } | { not: Condition } | FieldCondition | RelationCondition;
export type InterpretedQuery = {
  schemaVersion: "1.0";
  find: "artist";
  where: Condition;
  orderBy?: { field: string; direction: "asc" | "desc" }[];
  limit?: number;
};

export type QueryBody = { question: string } | { interpretedQuery: InterpretedQuery };

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

/** The question as the API should see it: control characters replaced, trimmed, 1..300 characters. Null when invalid. */
export function questionText(raw: unknown): string | null {
  if (typeof raw !== "string") return null;
  const q = raw.replace(/[\u0000-\u001f\u007f]/g, " ").trim();
  return q.length >= 1 && q.length <= MAX_QUESTION_LENGTH ? q : null;
}

/**
 * The BFF's check of a request body: exactly one of a question and an interpreted query (an object with schemaVersion "1.0" and
 * find "artist"); a string is the reason it was refused. The query's inside is left to the API.
 */
export function queryBody(raw: unknown): QueryBody | string {
  if (!isObject(raw)) return "Send a JSON object.";
  const keys = Object.keys(raw);
  if (keys.some((k) => k !== "question" && k !== "interpretedQuery")) return "Only question or interpretedQuery.";
  const hasQuestion = raw.question !== undefined && raw.question !== null;
  const hasQuery = raw.interpretedQuery !== undefined && raw.interpretedQuery !== null;
  if (hasQuestion === hasQuery) return "Ask a question or send an interpreted query, not both.";
  if (hasQuestion) {
    const question = questionText(raw.question);
    return question ? { question } : `A question has 1 to ${MAX_QUESTION_LENGTH} characters.`;
  }

  const query = raw.interpretedQuery;
  if (!isObject(query) || query.schemaVersion !== "1.0" || query.find !== "artist" || !isObject(query.where)) {
    return "interpretedQuery must be a query (schemaVersion 1.0, find artist, where).";
  }
  return { interpretedQuery: query as InterpretedQuery };
}

/** Reads `?query=` (the canonical JSON of an earlier answer, shareable): a query object or null. */
export function queryFromParam(raw: string | null): InterpretedQuery | null {
  if (!raw || raw.length > MAX_QUERY_BYTES) return null;
  try {
    const parsed: unknown = JSON.parse(raw);
    const body = queryBody({ interpretedQuery: parsed });
    return typeof body === "string" || !("interpretedQuery" in body) ? null : body.interpretedQuery;
  } catch {
    return null;
  }
}

/** The refusals of a question the page can explain. D-57: a question runs on the asker's own AI key and cap, never on another's. */
export const QUERY_REFUSALS = [
  "sign_in_required",
  "no_key",
  "key_other_endpoint",
  "key_refused",
  "quota_exceeded",
  "cap_reached",
  "price_unknown",
  "provider_unavailable",
  "rate_limited",
  "busy",
] as const;
export type QueryRefusal = (typeof QUERY_REFUSALS)[number];

const REFUSALS_BY_STATUS: Record<number, { known: readonly QueryRefusal[]; fallback: QueryRefusal | null }> = {
  401: { known: [], fallback: "sign_in_required" },
  409: { known: ["no_key", "key_other_endpoint", "key_refused"], fallback: null },
  429: { known: ["quota_exceeded", "cap_reached"], fallback: "rate_limited" },
  503: { known: ["price_unknown", "provider_unavailable", "busy"], fallback: "provider_unavailable" },
};

/** The code the BFF passes on for an upstream refusal: only a code that belongs to that status; null when the status is not a refusal. */
export function queryRefusal(status: number, code: unknown): QueryRefusal | null {
  const row = REFUSALS_BY_STATUS[status];
  if (!row) return null;
  return row.known.find((k) => k === code) ?? row.fallback;
}

/** A position in the condition tree: indexes into all/any lists, "not" into a negation, "target" into a relation's target. */
export type ConditionPath = (number | "not" | "target")[];

export type Chip =
  | { kind: "field"; path: ConditionPath; depth: number; negated: boolean; field: string; op: string; value: QueryValue }
  | {
      kind: "relation";
      path: ConditionPath;
      depth: number;
      negated: boolean;
      type: string;
      direction: string;
      role?: string;
      timing?: string;
      targetKind: string;
    }
  | { kind: "group"; path: ConditionPath; depth: number; negated: boolean; join: "all" | "any" };

/**
 * The query as a flat list of chips in reading order. A top-level "all" is implicit (its items are the chips); nested groups get a
 * group chip; a relation's target conditions follow it one level deeper. Removing a chip removes that condition.
 */
export function chipsOf(where: Condition): Chip[] {
  const chips: Chip[] = [];
  const walk = (c: Condition, path: ConditionPath, depth: number, negated: boolean, top: boolean) => {
    if ("all" in c || "any" in c) {
      const join = "all" in c ? "all" : "any";
      const items = "all" in c ? c.all : c.any;
      const implicit = top && join === "all" && !negated;
      if (!implicit) chips.push({ kind: "group", path, depth, negated, join });
      items.forEach((item, i) => walk(item, [...path, i], implicit ? depth : depth + 1, false, false));
    } else if ("not" in c) {
      walk(c.not, [...path, "not"], depth, !negated, false);
    } else if ("relation" in c) {
      chips.push({
        kind: "relation",
        path,
        depth,
        negated,
        type: c.relation.type,
        direction: c.relation.direction,
        role: c.relation.role,
        timing: c.relation.timing,
        targetKind: c.target.kind,
      });
      if (c.target.where) walk(c.target.where, [...path, "target"], depth + 1, false, true);
    } else {
      chips.push({ kind: "field", path, depth, negated, field: c.field, op: c.op, value: c.value });
    }
  };
  walk(where, [], 0, false, true);
  return chips;
}

function children(c: Condition): Condition[] | null {
  return "all" in c ? c.all : "any" in c ? c.any : null;
}

/** Rebuilds the tree with `change` applied at `path`; `change` returns null to remove that condition. Groups left empty disappear. */
function rewrite(c: Condition, path: ConditionPath, change: (c: Condition) => Condition | null): Condition | null {
  if (path.length === 0) return change(c);
  const [step, ...rest] = path;
  if (step === "not" && "not" in c) {
    const inner = rewrite(c.not, rest, change);
    return inner ? { not: inner } : null;
  }
  if (step === "target" && "relation" in c && c.target.where) {
    const where = rewrite(c.target.where, rest, change);
    const target = where ? { ...c.target, where } : { kind: c.target.kind };
    return { relation: c.relation, target };
  }
  const items = children(c);
  if (typeof step === "number" && items && step < items.length) {
    const next = items.flatMap((item, i) => {
      if (i !== step) return [item];
      const r = rewrite(item, rest, change);
      return r ? [r] : [];
    });
    if (next.length === 0) return null;
    return "all" in c ? { all: next } : { any: next };
  }
  return c;
}

/** The query without the condition at `path`; null when nothing would be left to ask. */
export function removeAt(query: InterpretedQuery, path: ConditionPath): InterpretedQuery | null {
  const where = rewrite(query.where, path, () => null);
  return where ? { ...query, where } : null;
}

/** The query with the field condition at `path` given a new value (the API checks it). */
export function setValueAt(query: InterpretedQuery, path: ConditionPath, value: QueryValue): InterpretedQuery {
  const where = rewrite(query.where, path, (c) => ("field" in c ? { ...c, value } : c));
  return where ? { ...query, where } : query;
}

/** Parses what the visitor typed into a chip back into a value of the same shape as before. Null when it does not fit. */
export function parseValue(previous: QueryValue, text: string): QueryValue | null {
  const t = text.trim();
  if (t === "") return null;
  const parts = t
    .split(",")
    .map((p) => p.trim())
    .filter((p) => p !== "");
  const isYear = (p: string) => /^\d{4}$/.test(p);
  if (typeof previous === "number") return isYear(t) ? Number(t) : null;
  if (Array.isArray(previous) && previous.every((v) => typeof v === "number")) {
    return parts.length === 2 && parts.every(isYear) ? parts.map(Number) : null;
  }
  if (Array.isArray(previous)) return parts.length >= 1 ? parts : null;
  return t;
}

export function valueText(value: QueryValue): string {
  return Array.isArray(value) ? value.join(", ") : String(value);
}
