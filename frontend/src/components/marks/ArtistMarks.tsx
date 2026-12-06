"use client";
// FR-094: the signed-in visitor's favourite flag and tags on this artist. Each change saves at once (the API replaces both); tags are
// suggested from the visitor's own tags. Signed out (or until the account is known) it renders nothing. Results announced politely.
import { useEffect, useId, useState } from "react";
import { useTranslations } from "next-intl";
import { MAX_TAG, MAX_TAGS } from "@/lib/marks";
import { useAccount } from "@/lib/use-account";

type Marks = { favourite: boolean; tags: string[] };
type Status = "idle" | "saved" | "invalid" | "limit" | "error";

export function ArtistMarks({ mbid, name }: { mbid: string; name: string }) {
  const t = useTranslations("marks");
  const account = useAccount();
  const listId = useId();
  const [marks, setMarks] = useState<Marks | null>(null);
  const [known, setKnown] = useState<string[]>([]);
  const [draft, setDraft] = useState("");
  const [status, setStatus] = useState<Status>("idle");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!account?.signedIn) return;
    let live = true;
    void Promise.all([
      fetch(`/api/me/artists/${mbid}/marks`, { cache: "no-store" }).then((r) => (r.ok ? (r.json() as Promise<Marks>) : null)),
      fetch("/api/me/tags", { cache: "no-store" }).then((r) => (r.ok ? (r.json() as Promise<{ name: string }[]>) : [])),
    ])
      .then(([m, tags]) => {
        if (!live) return;
        setMarks(m ?? { favourite: false, tags: [] });
        setKnown(tags.map((x) => x.name));
      })
      .catch(() => live && setMarks({ favourite: false, tags: [] }));
    return () => {
      live = false;
    };
  }, [account, mbid]);

  if (!account?.signedIn || !marks) return null;

  const save = async (next: Marks) => {
    setBusy(true);
    setStatus("idle");
    try {
      const r = await fetch(`/api/me/artists/${mbid}/marks`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(next),
      });
      if (r.ok) {
        const saved = (await r.json()) as Marks;
        setMarks(saved);
        setKnown((k) => [...new Set([...k, ...saved.tags])]);
        setStatus("saved");
        return true;
      }
      if (r.status === 400) {
        const body = (await r.json().catch(() => null)) as { errors?: Record<string, string[]> } | null;
        // The per-user bound (tag-v1) names favourites; every other refusal is about the tags themselves.
        setStatus(body?.errors?.tags?.some((m) => m.includes("favourites")) ? "limit" : "invalid");
      } else setStatus("error");
    } catch {
      setStatus("error");
    } finally {
      setBusy(false);
    }
    return false;
  };

  const addTag = async (event: React.FormEvent) => {
    event.preventDefault();
    const tag = draft.trim();
    if (!tag) return;
    if (await save({ ...marks, tags: [...marks.tags, tag] })) setDraft("");
  };

  return (
    <section aria-labelledby="marks-title" className="rounded-panel glass p-4 text-small text-text-secondary" data-testid="artist-marks">
      <div className="flex items-center justify-between gap-3">
        <h2 id="marks-title" className="eyebrow text-personal-aurora">
          {t("title")}
        </h2>
        <button
          type="button"
          aria-pressed={marks.favourite}
          disabled={busy}
          onClick={() => void save({ ...marks, favourite: !marks.favourite })}
          className="rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-personal-aurora disabled:opacity-60"
          data-testid="favourite"
        >
          <span aria-hidden="true" className={marks.favourite ? "text-personal-aurora" : "text-text-muted"}>
            {marks.favourite ? "★" : "☆"}
          </span>{" "}
          {t("favourite", { name })}
        </button>
      </div>
      <ul className="mt-3 flex flex-wrap gap-2" aria-label={t("tagsOf", { name })} data-testid="artist-tags">
        {marks.tags.map((tag) => (
          <li key={tag} className="flex items-center gap-1 rounded-chip border border-personal-aurora/50 px-2 py-0.5 text-text-primary">
            #{tag}
            <button
              type="button"
              disabled={busy}
              onClick={() => void save({ ...marks, tags: marks.tags.filter((x) => x !== tag) })}
              aria-label={t("removeTag", { tag })}
              className="text-text-muted hover:text-text-primary"
            >
              ×
            </button>
          </li>
        ))}
        {marks.tags.length === 0 ? <li className="text-text-muted">{t("noTags")}</li> : null}
      </ul>
      {marks.tags.length < MAX_TAGS ? (
        <form onSubmit={addTag} className="mt-3 flex flex-wrap items-end gap-2">
          <label className="flex flex-col gap-1">
            <span>{t("addTag")}</span>
            <input
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
              maxLength={MAX_TAG}
              list={listId}
              className="rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-text-primary"
            />
          </label>
          <datalist id={listId}>
            {known
              .filter((k) => !marks.tags.some((x) => x.toLowerCase() === k.toLowerCase()))
              .map((k) => (
                <option key={k} value={k} />
              ))}
          </datalist>
          <button
            type="submit"
            disabled={busy || !draft.trim()}
            className="rounded-pill border border-glass-border px-3 py-1 text-text-primary disabled:opacity-60"
          >
            {t("add")}
          </button>
        </form>
      ) : null}
      <p role="status" className="mt-2 text-caption" data-testid="marks-status" data-status={status}>
        {status === "idle" ? null : t(`status.${status}`)}
      </p>
    </section>
  );
}
