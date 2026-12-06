// FR-110 / NFR-08: the price table as the admin form sends it. Pure, so it is unit-tested on its own.

/** One row of the price table as typed (euro per million tokens, NFR-08). */
export type PriceRow = { model: string; input: string; output: string };

/** Rows of the price table; a row left entirely empty is not a price. At most 40 rows are read (the API allows 20 models). */
export function priceRows(form: FormData): PriceRow[] {
  const all = (name: string) => form.getAll(name).map((v) => (typeof v === "string" ? v.trim().slice(0, 100) : ""));
  const models = all("priceModel");
  const inputs = all("priceInput");
  const outputs = all("priceOutput");
  return models
    .slice(0, 40)
    .map((model, i) => ({ model, input: inputs[i] ?? "", output: outputs[i] ?? "" }))
    .filter((r) => r.model !== "" || r.input !== "" || r.output !== "");
}

/** A non-negative decimal as typed (comma or point), or NaN; the API checks the range. */
export function decimal(raw: string): number {
  const v = raw.replace(",", ".");
  return /^\d+(\.\d+)?$/.test(v) ? Number(v) : Number.NaN;
}
