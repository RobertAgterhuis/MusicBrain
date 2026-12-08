"use client";
// FR-092: the signed-in visitor's note on an artist, release group or relation — a disclosure that loads the note when opened, a Markdown
// editor with a sanitised preview, save with the loaded version (a stale one is reported, nothing is overwritten), delete with a second
// deliberate click, and the saved versions. Signed out (or until the account status is known) it renders nothing. Native controls; results announced politely.
import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useAccount } from "@/lib/use-account";
import { NoteMarkdown } from "@/components/notes/NoteMarkdown";
import { localeTag } from "@/lib/format";
import { MAX_NOTE, type NoteKind } from "@/lib/notes";

type Note = { body: string; version: number; updatedAt: string };
type Version = { version: number; body: string; changedAt: string };
type Phase = "closed" | "loading" | "ready" | "signedOut" | "error";
type Status = "idle" | "saved" | "deleted" | "conflict" | "invalid" | "error";

export function NoteEditor({ kind, target, label, compact = false }: { kind: NoteKind; target: string; label: string; compact?: boolean }) {
  const t = useTranslations("notes");
  const tc = useTranslations("common");
  const locale = useLocale();
  const url = `/api/me/notes/${kind}/${target}`;
  const [phase, setPhase] = useState<Phase>("closed");
  const [note, setNote] = useState<Note | null>(null);
  const [text, setText] = useState("");
  const [tab, setTab] = useState<"write" | "preview">("write");
  const [status, setStatus] = useState<Status>("idle");
  const [busy, setBusy] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [history, setHistory] = useState<Version[] | null>(null);
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short" });

  const load = async () => {
    setPhase("loading");
    try {
      const r = await fetch(url, { cache: "no-store" });
      if (r.status === 401) return setPhase("signedOut");
      if (r.status === 404) {
        setNote(null);
        setText("");
        return setPhase("ready");
      }
      if (!r.ok) return setPhase("error");
      const n = (await r.json()) as Note;
      setNote(n);
      setText(n.body);
      setPhase("ready");
    } catch {
      setPhase("error");
    }
  };

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setStatus("idle");
    try {
      const r = await fetch(url, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ body: text, version: note?.version ?? null }),
      });
      if (r.ok) {
        const n = (await r.json()) as Note;
        setNote(n);
        setHistory(null);
        setStatus("saved");
      } else setStatus(r.status === 409 ? "conflict" : r.status === 400 ? "invalid" : "error");
    } catch {
      setStatus("error");
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    if (!note) return;
    setBusy(true);
    try {
      const r = await fetch(`${url}?version=${note.version}`, { method: "DELETE" });
      if (r.status === 204) {
        setNote(null);
        setText("");
        setHistory(null);
        setStatus("deleted");
      } else setStatus(r.status === 409 ? "conflict" : "error");
    } catch {
      setStatus("error");
    } finally {
      setBusy(false);
      setConfirmDelete(false);
    }
  };

  const loadHistory = async () => {
    if (history) return;
    try {
      const r = await fetch(`${url}?history=1`, { cache: "no-store" });
      setHistory(r.ok ? ((await r.json()) as Version[]) : []);
    } catch {
      setHistory([]);
    }
  };

  const account = useAccount();
  if (!account?.signedIn || phase === "signedOut") return null;
  const button =
    "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight disabled:opacity-60";

  return (
    <details
      className={compact ? "text-caption text-text-secondary" : "rounded-panel glass p-4 text-small text-text-secondary"}
      data-testid="note-editor"
      data-kind={kind}
      data-has-note={note ? "true" : "false"}
      onToggle={(e) => (e.currentTarget.open && phase === "closed" ? void load() : undefined)}
    >
      <summary className="cursor-pointer hover:text-text-primary">
        {note ? t("summaryEdit", { label }) : t("summaryAdd", { label })}
      </summary>
      {phase === "loading" ? <p className="py-2">{t("loading")}</p> : null}
      {phase === "error" ? <p className="py-2">{t("unavailable")}</p> : null}
      {phase === "ready" ? (
        <form onSubmit={save} className="mt-2 flex flex-col gap-2">
          <div role="group" aria-label={t("mode")} className="flex gap-2">
            {(["write", "preview"] as const).map((m) => (
              <button
                key={m}
                type="button"
                aria-pressed={tab === m}
                onClick={() => setTab(m)}
                className={`rounded-pill px-3 py-0.5 ${tab === m ? "bg-sky-800 text-text-primary" : "text-text-secondary hover:text-text-primary"}`}
              >
                {t(m)}
              </button>
            ))}
          </div>
          {tab === "write" ? (
            <label className="flex flex-col gap-1">
              <span>{t("textLabel", { label })}</span>
              <textarea
                value={text}
                onChange={(e) => setText(e.target.value)}
                maxLength={MAX_NOTE}
                rows={compact ? 4 : 6}
                className="rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-small text-text-primary"
              />
              <span className="text-caption text-text-muted">{t("hint")}</span>
            </label>
          ) : (
            <div className="rounded-chip border border-glass-border px-3 py-2" data-testid="note-preview">
              {text.trim() ? <NoteMarkdown body={text} newTabLabel={tc("newTab")} /> : <p className="text-text-muted">{t("empty")}</p>}
            </div>
          )}
          <div className="flex flex-wrap items-center gap-2">
            <button type="submit" disabled={busy || !text.trim()} className={button}>
              {t("save")}
            </button>
            {note ? (
              confirmDelete ? (
                <button type="button" disabled={busy} onClick={() => void remove()} className={button}>
                  {t("deleteConfirm")}
                </button>
              ) : (
                <button type="button" onClick={() => setConfirmDelete(true)} className="text-text-muted hover:text-text-primary">
                  {t("delete")}
                </button>
              )
            ) : null}
            {note ? (
              <span className="text-caption text-text-muted tabular">{t("savedAt", { when: when.format(new Date(note.updatedAt)) })}</span>
            ) : null}
          </div>
          <p role="status" className="text-caption" data-testid="note-status" data-status={status}>
            {status === "idle" ? null : t(`status.${status}`)}
          </p>
          {note ? (
            <details onToggle={(e) => (e.currentTarget.open ? void loadHistory() : undefined)} data-testid="note-history">
              <summary className="cursor-pointer text-caption hover:text-text-primary">{t("history", { count: note.version })}</summary>
              <ol className="mt-1 flex flex-col gap-2">
                {(history ?? []).map((v) => (
                  <li key={v.version} className="border-l border-glass-border pl-2">
                    <p className="text-caption text-text-muted tabular">
                      {t("version", { version: v.version, when: when.format(new Date(v.changedAt)) })}
                    </p>
                    <p className="whitespace-pre-wrap text-caption">{v.body}</p>
                  </li>
                ))}
              </ol>
            </details>
          ) : null}
        </form>
      ) : null}
    </details>
  );
}
