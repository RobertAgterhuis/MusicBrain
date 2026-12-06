// FR-093 / FR-094: shapes the browser may send for personal links, tags and favourites. The API validates (rules personal-link-v1, tag-v1);
// the web tier only checks shape and size so nothing odd is forwarded.
export const MAX_LABEL = 60;
export const MAX_TAG = 40;
export const MAX_TAGS = 20;

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export function uuid(value: unknown): string | null {
  if (typeof value !== "string") return null;
  const v = value.toLowerCase();
  return UUID.test(v) ? v : null;
}

export function linkBody(body: unknown): { from: string; to: string; label: string } | null {
  if (typeof body !== "object" || body === null) return null;
  const b = body as Record<string, unknown>;
  const from = uuid(b.from);
  const to = uuid(b.to);
  return from && to && typeof b.label === "string" && b.label.length <= MAX_LABEL * 2 ? { from, to, label: b.label } : null;
}

export function labelBody(body: unknown): { label: string } | null {
  if (typeof body !== "object" || body === null) return null;
  const label = (body as Record<string, unknown>).label;
  return typeof label === "string" && label.length <= MAX_LABEL * 2 ? { label } : null;
}

export function marksBody(body: unknown): { favourite: boolean; tags: string[] } | null {
  if (typeof body !== "object" || body === null) return null;
  const b = body as Record<string, unknown>;
  if (typeof b.favourite !== "boolean" || !Array.isArray(b.tags) || b.tags.length > MAX_TAGS * 2) return null;
  if (!b.tags.every((t): t is string => typeof t === "string" && t.length <= MAX_TAG * 2)) return null;
  return { favourite: b.favourite, tags: b.tags };
}

/** The map page's filter (FR-094): only favourites, or one tag (compared case-insensitively, as tag-v1 does). */
export type MarkFilter = { only: "favourites" } | { tag: string } | null;

export function markFilter(only: string | undefined, tag: string | undefined): MarkFilter {
  if (only === "favourites") return { only: "favourites" };
  const t = tag?.trim();
  return t && t.length <= MAX_TAG ? { tag: t } : null;
}

export function keeps(filter: MarkFilter, favourite: boolean, tags: readonly string[]): boolean {
  if (!filter) return true;
  if ("only" in filter) return favourite;
  const key = filter.tag.toLowerCase();
  return tags.some((t) => t.toLowerCase() === key);
}
