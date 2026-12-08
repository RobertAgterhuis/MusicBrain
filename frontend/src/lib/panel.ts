// Design 03 (D-47): shared between the artist side panel and the sky, which draws its centre left of the panel.

/** Fired on window when the side panel opens or closes; `detail.open` says which. */
export const PANEL_TOGGLED = "sonstellation:panel-toggled";
/** Panel width (480) plus its margins at `lg` (24 each side). */
export const PANEL_INSET_PX = 480 + 24 + 24;

export const PANEL_TABS = ["listen", "about", "facts", "lineup", "discography", "links"] as const;
export type PanelTab = (typeof PANEL_TABS)[number];

/** `?tab=` from the URL; anything else is null (the page then opens its default tab). */
export function parsePanelTab(value: string | string[] | undefined): PanelTab | null {
  const v = Array.isArray(value) ? value[0] : value;
  return PANEL_TABS.includes(v as PanelTab) ? (v as PanelTab) : null;
}

/** Window event (detail `{ id }`): the mobile focus card shows this artist, so the sky puts its focus ring there (design 07). */
export const SKY_FOCUS = "sonstellation:sky-focus";
