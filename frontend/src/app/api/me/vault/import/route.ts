// BFF: FR-097 — re-import of an exported Obsidian vault. The browser posts the ZIP as the raw body (same origin only, read as a capped
// stream before anything else); this route forwards it to the API as multipart with the visitor's token and passes the report back.
import { problem, readBytesCapped } from "@/lib/bff";
import { NO_STORE, signedInApi } from "@/lib/me-bff";
import { VAULT_MAX_UPLOAD } from "@/lib/vault";

export const dynamic = "force-dynamic";

const refused = (status: number, code: string) =>
  Response.json({ type: "about:blank", title: "Vault not imported", status, code }, { status, headers: NO_STORE });

export async function POST(request: Request): Promise<Response> {
  const auth = await signedInApi(request, "notes");
  if ("error" in auth) return auth.error;
  const bytes = await readBytesCapped(request, VAULT_MAX_UPLOAD);
  if (bytes === null) return refused(413, "tooLarge");
  try {
    const { data, error, response } = await auth.api.POST("/api/v1/me/vault/import", {
      body: { vault: "" },
      bodySerializer: () => {
        const form = new FormData();
        form.append("vault", new Blob([bytes as BlobPart], { type: "application/zip" }), "vault.zip");
        return form;
      },
    });
    if (response.status === 200) return Response.json(data, { headers: NO_STORE });
    if (response.status === 401) return refused(401, "signedOut");
    // 429: this person's import window is used up, or the server is already running imports (security review 3.10, M1).
    if (response.status === 429) return refused(429, "busy");
    if (response.status === 400 || response.status === 413) {
      const code = (error as { code?: unknown } | undefined)?.code;
      return refused(response.status, typeof code === "string" ? code : "failed");
    }
    return problem(502, "Import unavailable");
  } catch {
    return problem(502, "Import unavailable");
  }
}
