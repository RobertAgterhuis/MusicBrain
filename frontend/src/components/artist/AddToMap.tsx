"use client";
// FR-091 "Add to map": for a signed-in visitor, a small disclosure on the artist page to put this artist on one of their maps or on a new
// one. Signed out (or until the account status is known) it renders nothing. Native controls only (WCAG 2.1 AA); the result is announced politely.
import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useAccount } from "@/lib/use-account";
import { MAX_MAP_NAME } from "@/lib/maps";

type MapChoice = { id: string; name: string; nodeCount: number };
type State = "closed" | "loading" | "ready" | "signedOut" | "error";
const NEW = "new";

export function AddToMap({ artist, artistName }: { artist: string; artistName: string }) {
  const t = useTranslations("maps");
  const locale = useLocale();
  const [state, setState] = useState<State>("closed");
  const [maps, setMaps] = useState<MapChoice[]>([]);
  const [choice, setChoice] = useState<string>(NEW);
  const [name, setName] = useState("");
  const [result, setResult] = useState<{ ok: boolean; mapId?: string; mapName?: string } | null>(null);
  const [busy, setBusy] = useState(false);

  const open = async () => {
    if (state !== "closed" && state !== "error") return;
    setState("loading");
    try {
      const r = await fetch("/api/me/maps", { cache: "no-store" });
      if (r.status === 401) return setState("signedOut");
      if (!r.ok) return setState("error");
      const list = (await r.json()) as MapChoice[];
      setMaps(list);
      setChoice(list[0]?.id ?? NEW);
      setState("ready");
    } catch {
      setState("error");
    }
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setResult(null);
    const newName = name.trim() || t("defaultName", { name: artistName }).slice(0, MAX_MAP_NAME);
    const body = choice === NEW ? { artist, name: newName } : { artist, mapId: choice };
    try {
      const r = await fetch("/api/me/maps", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(body),
      });
      const data = r.ok ? ((await r.json()) as { mapId: string }) : null;
      setResult(
        data ? { ok: true, mapId: data.mapId, mapName: choice === NEW ? newName : maps.find((m) => m.id === choice)?.name } : { ok: false },
      );
    } catch {
      setResult({ ok: false });
    } finally {
      setBusy(false);
    }
  };

  const account = useAccount();
  if (!account?.signedIn || state === "signedOut") return null;

  return (
    <details
      className="pointer-events-auto mt-3 inline-block rounded-card glass px-3 py-1 text-caption text-text-secondary"
      data-testid="add-to-map"
      onToggle={(e) => (e.currentTarget.open ? void open() : undefined)}
    >
      <summary className="cursor-pointer hover:text-text-primary">{t("addToMap")}</summary>
      {state === "loading" ? <p className="py-2">{t("loading")}</p> : null}
      {state === "error" ? <p className="py-2">{t("unavailable")}</p> : null}
      {state === "ready" ? (
        <form onSubmit={submit} className="flex flex-col gap-2 py-2">
          <label className="flex flex-col gap-1">
            <span>{t("chooseMap")}</span>
            <select
              value={choice}
              onChange={(e) => setChoice(e.target.value)}
              className="rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-text-primary"
            >
              {maps.map((m) => (
                <option key={m.id} value={m.id}>
                  {t("mapOption", { name: m.name, count: m.nodeCount })}
                </option>
              ))}
              <option value={NEW}>{t("newMap")}</option>
            </select>
          </label>
          {choice === NEW ? (
            <label className="flex flex-col gap-1">
              <span>{t("newMapName")}</span>
              <input
                value={name}
                maxLength={MAX_MAP_NAME}
                onChange={(e) => setName(e.target.value)}
                placeholder={t("defaultName", { name: artistName })}
                className="rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-text-primary"
              />
            </label>
          ) : null}
          <button
            type="submit"
            disabled={busy}
            className="self-start rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-accent-starlight disabled:opacity-60"
          >
            {t("add")}
          </button>
        </form>
      ) : null}
      <p role="status" className="text-caption" data-testid="add-to-map-status">
        {result?.ok && result.mapId ? (
          <a className="underline" href={`/${locale}/map/${result.mapId}`}>
            {t("added", { name: result.mapName ?? "" })}
          </a>
        ) : result ? (
          t("notAdded")
        ) : null}
      </p>
    </details>
  );
}
