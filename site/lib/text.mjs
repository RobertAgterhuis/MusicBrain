// Small text helpers shared by the generator. Both are written without the patterns that go wrong on hostile input: the entity
// decoder works in one pass (decoding `&amp;` first would turn `&amp;lt;` into `<`), and the slash trimmers use no backtracking regex.

const ENTITIES = { amp: "&", lt: "<", gt: ">", quot: '"', "#39": "'" };

/** Decodes the five entities the renderer writes, each exactly once. */
export function decodeEntities(value) {
  return String(value).replace(/&(amp|lt|gt|quot|#39);/g, (_, name) => ENTITIES[name]);
}

/** The value without trailing slashes. */
export function trimTrailingSlashes(value) {
  const text = String(value);
  let end = text.length;
  while (end > 0 && text.charCodeAt(end - 1) === 47) end--;
  return text.slice(0, end);
}

/** The value without leading and trailing slashes. */
export function trimSlashes(value) {
  const text = trimTrailingSlashes(value);
  let start = 0;
  while (start < text.length && text.charCodeAt(start) === 47) start++;
  return text.slice(start);
}
