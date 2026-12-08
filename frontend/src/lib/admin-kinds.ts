// FR-110: the external-service credential kinds, in the order the admin screen lists them. Wire names as the API uses them
// (AdminWireNames in the backend). A plain module: server components, server actions and client components all import it.
// D-57: no AI kinds — the installation has no AI key; every user enters their own on "AI and your key".
export const CREDENTIAL_KINDS = ["spotify", "youtube", "discogs", "lastfm"] as const;
export type CredentialKind = (typeof CREDENTIAL_KINDS)[number];

export function isCredentialKind(value: string): value is CredentialKind {
  return (CREDENTIAL_KINDS as readonly string[]).includes(value);
}
