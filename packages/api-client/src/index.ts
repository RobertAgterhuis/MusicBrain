// Typed API client factory (ADR 0010). Types come only from the generated `schema.d.ts`; until the backend has produced
// contracts/openapi.json the paths type is empty and every call is a type error — by design, there are no hand-written DTOs.
import createClient, { type Client, type ClientOptions } from "openapi-fetch";
import type { paths } from "./schema";

export type { components, paths } from "./schema";

export interface SonstellationClientOptions extends Omit<ClientOptions, "baseUrl"> {
  /** Base URL of the API, e.g. http://localhost:8080 (the client appends /api/v1/... from the contract paths). */
  baseUrl: string;
}

export function createSonstellationClient(options: SonstellationClientOptions): Client<paths> {
  return createClient<paths>({ ...options, baseUrl: options.baseUrl.replace(/\/+$/, "") });
}
