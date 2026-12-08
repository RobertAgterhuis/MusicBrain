// The site's only script: search. Everything else works without JavaScript. The index is one static file per language, fetched the
// first time the search box is used; the scorer is the app's own help search (frontend/src/lib/help/search.ts, built into ./help/).
import { MAX_QUERY_LENGTH, prepare, search } from "./help/search.js";

const form = document.querySelector("form.search");
const input = document.getElementById("site-search");
const panel = document.getElementById("search-results");

if (form && input && panel) {
  const status = panel.querySelector(".status");
  const list = panel.querySelector("ol");
  const close = panel.querySelector(".close");
  const base = document.body.dataset.base;
  let index = null;
  let loading = null;

  const load = () =>
    (loading ??= fetch(document.body.dataset.index)
      .then((response) => {
        if (!response.ok) throw new Error(String(response.status));
        return response.json();
      })
      .then((entries) => {
        index = prepare(entries);
      }));

  const hide = () => {
    panel.hidden = true;
  };

  function show(query) {
    list.replaceChildren();
    const hits = search(index, query.slice(0, MAX_QUERY_LENGTH), 12);
    for (const hit of hits) {
      const { entry } = hit;
      const item = document.createElement("li");
      const link = document.createElement("a");
      link.href = `${base}${entry.guide}${entry.anchor ? `#${entry.anchor}` : ""}`;
      const title = document.createElement("span");
      title.className = "hit-title";
      title.textContent = [entry.topic, entry.subtopic].filter(Boolean).join(" › ");
      const where = document.createElement("span");
      where.className = "hit-where";
      where.textContent = entry.guideTitle;
      link.append(title, where);
      item.append(link);
      if (hit.snippet) {
        const snippet = document.createElement("p");
        snippet.textContent = hit.snippet;
        item.append(snippet);
      }
      list.append(item);
    }
    status.textContent =
      hits.length === 0
        ? input.dataset.none
        : hits.length === 1
          ? input.dataset.one
          : input.dataset.count.replace("{n}", String(hits.length));
    panel.hidden = false;
  }

  async function run() {
    const query = input.value.trim();
    if (!query) return hide();
    if (!index) {
      status.textContent = input.dataset.loading;
      list.replaceChildren();
      panel.hidden = false;
      try {
        await load();
      } catch {
        loading = null;
        status.textContent = input.dataset.failed;
        return;
      }
    }
    // The answer to an older keystroke must not replace a newer one.
    if (input.value.trim() === query) show(query);
  }

  form.hidden = false;
  input.addEventListener("focus", () => load().catch(() => (loading = null)), { once: true });
  input.addEventListener("input", run);
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    run().then(() => panel.querySelector("a")?.focus());
  });
  close.addEventListener("click", () => {
    hide();
    input.focus();
  });
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && !panel.hidden) {
      hide();
      input.focus();
    }
  });
}
