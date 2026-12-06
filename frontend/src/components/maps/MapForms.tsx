"use client";
// FR-091 / D-41: the owner's controls on a map — rename, remove an artist, share link on/off, delete — and "keep as map" on a trail.
// Native forms with server actions (work without JavaScript too); each result is announced politely.
import { useActionState } from "react";
import { useTranslations } from "next-intl";
import { deleteMap, keepTrail, saveMap, shareMap, type MapActionState } from "@/app/[locale]/map/actions";
import { MAX_MAP_DESCRIPTION, MAX_MAP_NAME } from "@/lib/maps";

const IDLE: MapActionState = { status: "idle" };
const button =
  "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight disabled:opacity-60";
const input = "rounded-chip border border-glass-border bg-sky-900 px-2 py-1 text-small text-text-primary";

function Status({ state, testId }: { state: MapActionState; testId: string }) {
  const t = useTranslations("maps.status");
  return (
    <p role="status" className="text-caption text-text-secondary" data-testid={testId} data-status={state.status}>
      {state.status === "idle" ? null : t(state.status as Exclude<MapActionState["status"], "idle">)}
    </p>
  );
}

function Hidden({ mapId, locale, version }: { mapId: string; locale: string; version?: number }) {
  return (
    <>
      <input type="hidden" name="mapId" value={mapId} />
      <input type="hidden" name="locale" value={locale} />
      {version !== undefined ? <input type="hidden" name="version" value={version} /> : null}
    </>
  );
}

export function RenameForm(props: { mapId: string; locale: string; version: number; name: string; description: string | null }) {
  const t = useTranslations("maps");
  const [state, action, pending] = useActionState(saveMap, IDLE);
  return (
    <form action={action} className="flex flex-col gap-2" data-testid="rename-map">
      <Hidden mapId={props.mapId} locale={props.locale} version={props.version} />
      <label className="flex flex-col gap-1 text-small text-text-secondary">
        {t("name")}
        <input name="name" required maxLength={MAX_MAP_NAME} defaultValue={props.name} className={input} />
      </label>
      <label className="flex flex-col gap-1 text-small text-text-secondary">
        {t("description")}
        <textarea name="description" rows={3} maxLength={MAX_MAP_DESCRIPTION} defaultValue={props.description ?? ""} className={input} />
      </label>
      <button type="submit" disabled={pending} className={`${button} self-start`}>
        {t("save")}
      </button>
      <Status state={state} testId="rename-status" />
    </form>
  );
}

export function RemoveArtist(props: { mapId: string; locale: string; version: number; artist: string; artistName: string }) {
  const t = useTranslations("maps");
  const [state, action, pending] = useActionState(saveMap, IDLE);
  return (
    <form action={action} className="flex items-center gap-2">
      <Hidden mapId={props.mapId} locale={props.locale} version={props.version} />
      <input type="hidden" name="remove" value={props.artist} />
      <button
        type="submit"
        disabled={pending}
        className="text-caption text-text-muted hover:text-text-primary"
        aria-label={t("removeArtist", { name: props.artistName })}
      >
        {t("remove")}
      </button>
      {state.status !== "idle" && state.status !== "saved" ? <Status state={state} testId="remove-status" /> : null}
    </form>
  );
}

export function ShareControls(props: { mapId: string; locale: string; shareUrl: string | null }) {
  const t = useTranslations("maps");
  const [state, action, pending] = useActionState(shareMap, IDLE);
  return (
    <form action={action} className="flex flex-col gap-2" data-testid="share-map" data-shared={props.shareUrl ? "true" : "false"}>
      <Hidden mapId={props.mapId} locale={props.locale} />
      {props.shareUrl ? (
        <>
          <label className="flex flex-col gap-1 text-small text-text-secondary">
            {t("shareLink")}
            <input readOnly value={props.shareUrl} className={input} data-testid="share-url" onFocus={(e) => e.currentTarget.select()} />
          </label>
          <p className="text-caption text-text-muted">{t("shareHint")}</p>
          <input type="hidden" name="share" value="off" />
          <button type="submit" disabled={pending} className={`${button} self-start`}>
            {t("revoke")}
          </button>
        </>
      ) : (
        <>
          <p className="text-small text-text-secondary">{t("privateHint")}</p>
          <input type="hidden" name="share" value="on" />
          <button type="submit" disabled={pending} className={`${button} self-start`}>
            {t("share")}
          </button>
        </>
      )}
      <Status state={state} testId="share-status" />
    </form>
  );
}

export function DeleteMap(props: { mapId: string; locale: string }) {
  const t = useTranslations("maps");
  const [state, action, pending] = useActionState(deleteMap, IDLE);
  // A second, deliberate click inside the disclosure instead of a browser confirm dialog.
  return (
    <details className="text-small text-text-secondary" data-testid="delete-map">
      <summary className="cursor-pointer hover:text-text-primary">{t("delete")}</summary>
      <form action={action} className="mt-2 flex flex-col gap-2">
        <Hidden mapId={props.mapId} locale={props.locale} />
        <p>{t("deleteHint")}</p>
        <button type="submit" disabled={pending} className={`${button} self-start`}>
          {t("deleteConfirm")}
        </button>
        <Status state={state} testId="delete-status" />
      </form>
    </details>
  );
}

export function KeepTrail(props: { trailId: string; locale: string; defaultName: string }) {
  const t = useTranslations("maps");
  const [state, action, pending] = useActionState(keepTrail, IDLE);
  return (
    <form action={action} className="flex flex-wrap items-end gap-2" data-testid="keep-trail">
      <input type="hidden" name="trailId" value={props.trailId} />
      <input type="hidden" name="locale" value={props.locale} />
      <label className="flex flex-col gap-1 text-caption text-text-secondary">
        {t("mapName")}
        <input name="name" required maxLength={MAX_MAP_NAME} defaultValue={props.defaultName} className={input} />
      </label>
      <button type="submit" disabled={pending} className={button}>
        {t("keep")}
      </button>
      <Status state={state} testId="keep-status" />
    </form>
  );
}
