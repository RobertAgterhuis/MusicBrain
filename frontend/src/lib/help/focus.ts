// After a help search result is chosen, focus moves to the topic's heading so a screen-reader user lands on it (D-55, WCAG 2.4.3). The
// navigation is client-side: wait, frame by frame, until the target guide is the one on screen (HelpShell's `<main id="main" data-guide>`),
// so a heading with the same id on the page being left is never focused. Headings carry tabIndex={-1} (GuideBody).

export interface HelpDocument {
  querySelector(selector: string): Element | null;
  getElementById(id: string): HTMLElement | null;
}

/** The heading to focus for an anchor: a section's h2 (`{id}-title`), otherwise the element itself (a subtopic's h3); null when absent. */
export function helpHeadingId(doc: HelpDocument, anchor: string): string | null {
  if (doc.getElementById(`${anchor}-title`)) return `${anchor}-title`;
  return doc.getElementById(anchor) ? anchor : null;
}

/** Focuses the heading of `anchor` once guide `guide` is rendered; resolves false after `maxFrames` frames without it (about 3 s). */
export function focusHelpHeading(
  getDoc: () => HelpDocument,
  guide: string,
  anchor: string,
  {
    raf = (cb: () => void) => void requestAnimationFrame(cb),
    maxFrames = 180,
  }: { raf?: (cb: () => void) => void; maxFrames?: number } = {},
): Promise<boolean> {
  return new Promise((resolve) => {
    let frames = 0;
    const tick = () => {
      const doc = getDoc();
      if (doc.querySelector(`main#main[data-guide="${guide}"]`)) {
        const id = helpHeadingId(doc, anchor);
        if (id) {
          doc.getElementById(id)!.focus({ preventScroll: false });
          resolve(true);
          return;
        }
      }
      if (++frames >= maxFrames) {
        resolve(false);
        return;
      }
      raf(tick);
    };
    raf(tick);
  });
}
