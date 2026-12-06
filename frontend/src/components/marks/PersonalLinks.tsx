"use client";
// FR-093: the signed-in visitor's own links from this artist ("Your links"): listed apart from the sourced relations, in the personal accent,
// with rename and delete; a form links this artist to another one picked with the site typeahead. Signed out it renders nothing.
import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { SearchBox } from "@/components/SearchBox";
import { Link } from "@/i18n/navigation";
import { MAX_LABEL } from "@/lib/marks";
import { useAccount } from "@/lib/use-account";
import { artistHref } from "@/state/url-state";

/** Fired on window after a link is added, renamed or deleted, so the sky redraws its personal edges. */
export const PERSONAL_LINKS_CHANGED = "sonstellation:personal-links";

type Listed = { id: string; other: { mbid: string; name: string }; label: string };
type Status = "idle" | "added" | "renamed" | "deleted" | "duplicate" | "invalid" | "error";

export function PersonalLinks({ mbid, name }: { mbid: string; name: string }) {
  const t = useTranslations("personalLinks");
  const account = useAccount();
  const [links, setLinks] = useState<Listed[] | null>(null);
  const [other, setOther] = useState<{ mbid: string; name: string } | null>(null);
  const [label, setLabel] = useState("");
  const [status, setStatus] = useState<Status>("idle");
  const [editing, setEditing] = useState<string | null>(null);
  const [editLabel, setEditLabel] = useState("");
  const [confirm, setConfirm] = useState<string | null>(null);
  const [pickerKey, setPickerKey] = useState(0);
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    if (!account?.signedIn) return;
    let live = true;
    fetch(`/api/me/links?artist=${mbid}`, { cache: "no-store" })
      .then((r) => (r.ok ? (r.json() as Promise<Listed[]>) : []))
      .catch(() => [])
      .then((list) => {
        if (live) setLinks(list);
      });
    return () => {
      live = false;
    };
  }, [account, mbid, revision]);

  if (!account?.signedIn || !links) return null;

  const changed = (next: Status) => {
    setStatus(next);
    setRevision((r) => r + 1);
    window.dispatchEvent(new Event(PERSONAL_LINKS_CHANGED));
  };
  const fail = (r: Response | null) => setStatus(r?.status === 409 ? "duplicate" : r?.status === 400 ? "invalid" : "error");

  const add = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!other) return;
    const r = await fetch("/api/me/links", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ from: mbid, to: other.mbid, label }),
    }).catch(() => null);
    if (r?.status === 201) {
      setOther(null);
      setLabel("");
      setPickerKey((k) => k + 1);
      changed("added");
    } else fail(r);
  };

  const rename = async (id: string) => {
    const r = await fetch(`/api/me/links/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ label: editLabel }),
    }).catch(() => null);
    if (r?.status === 204) {
      setEditing(null);
      changed("renamed");
    } else fail(r);
  };

  const remove = async (id: string) => {
    const r = await fetch(`/api/me/links/${id}`, { method: "DELETE" }).catch(() => null);
    setConfirm(null);
    if (r?.status === 204) changed("deleted");
    else fail(r);
  };

  const small = "rounded-pill border border-glass-border px-2 py-0.5 text-caption text-text-primary hover:border-personal-aurora";

  return (
    <section
      aria-labelledby="personal-links-title"
      className="rounded-panel glass p-4 text-small text-text-secondary"
      data-testid="personal-links"
    >
      <h2 id="personal-links-title" className="eyebrow text-personal-aurora">
        {t("title")}
      </h2>
      <p className="mt-1 text-caption text-text-muted">{t("hint")}</p>
      {links.length === 0 ? (
        <p className="mt-2">{t("none", { name })}</p>
      ) : (
        <ul className="mt-2 flex flex-col gap-2" data-testid="personal-link-list">
          {links.map((l) => (
            <li
              key={l.id}
              className="flex flex-wrap items-center gap-2 border-l-2 border-dotted border-personal-aurora pl-3"
              data-testid="personal-link"
            >
              {editing === l.id ? (
                <form
                  className="flex flex-wrap items-center gap-2"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void rename(l.id);
                  }}
                >
                  <label className="flex items-center gap-2">
                    <span className="sr-only">{t("labelFor", { other: l.other.name })}</span>
                    <input
                      value={editLabel}
                      onChange={(e) => setEditLabel(e.target.value)}
                      maxLength={MAX_LABEL}
                      className="rounded-chip border border-glass-border bg-sky-900 px-2 py-0.5 text-text-primary"
                    />
                  </label>
                  <button type="submit" className={small}>
                    {t("save")}
                  </button>
                  <button type="button" onClick={() => setEditing(null)} className="text-caption text-text-muted hover:text-text-primary">
                    {t("cancel")}
                  </button>
                </form>
              ) : (
                <>
                  <span className="text-text-primary">“{l.label}”</span>
                  <span aria-hidden="true">—</span>
                  <Link href={artistHref(l.other.mbid.toLowerCase())} className="text-text-primary underline-offset-2 hover:underline">
                    {l.other.name}
                  </Link>
                  <button
                    type="button"
                    onClick={() => {
                      setEditing(l.id);
                      setEditLabel(l.label);
                    }}
                    className={small}
                    aria-label={t("renameFor", { other: l.other.name })}
                  >
                    {t("rename")}
                  </button>
                  {confirm === l.id ? (
                    <button type="button" onClick={() => void remove(l.id)} className={small}>
                      {t("deleteConfirm")}
                    </button>
                  ) : (
                    <button
                      type="button"
                      onClick={() => setConfirm(l.id)}
                      className="text-caption text-text-muted hover:text-text-primary"
                      aria-label={t("deleteFor", { other: l.other.name })}
                    >
                      {t("delete")}
                    </button>
                  )}
                </>
              )}
            </li>
          ))}
        </ul>
      )}
      <form onSubmit={add} className="mt-4 flex flex-col gap-2" data-testid="personal-link-form">
        <p className="font-semibold text-text-primary">{t("addTitle", { name })}</p>
        <SearchBox key={pickerKey} variant="picker" label={t("otherArtist")} placeholder={t("otherPlaceholder")} onChoose={setOther} />
        <label className="flex flex-col gap-1">
          <span>{t("label")}</span>
          <input
            value={label}
            onChange={(e) => setLabel(e.target.value)}
            maxLength={MAX_LABEL}
            placeholder={t("labelPlaceholder")}
            className="rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-text-primary"
          />
        </label>
        <button
          type="submit"
          disabled={!other || !label.trim() || other.mbid === mbid}
          className="self-start rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-personal-aurora disabled:opacity-60"
        >
          {other ? t("addWith", { other: other.name }) : t("add")}
        </button>
      </form>
      <p role="status" className="mt-2 text-caption" data-testid="personal-links-status" data-status={status}>
        {status === "idle" ? null : t(`status.${status}`)}
      </p>
    </section>
  );
}
