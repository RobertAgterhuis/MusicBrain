// A stand-in for an OpenAI-compatible AI service, for own-key.spec.ts (D-57, D-28: no test ever calls a real model or holds a real key).
// It listens on this computer only, records what the API sends it — above all the Authorization header, which is how the journey proves
// whose key a call ran on — and answers like the real thing: a streamed chat completion whose text is the structured answer.
//   narration: one grounded part per hop of the <route> in the prompt, citing that hop's relation
//   question:  "cannot_express" (the journeys only need the call, not a query)
// A key that contains "REFUSED" gets 401, as a provider answers a revoked key.
import { createServer, type Server } from "node:http";

export type StubRequest = { path: string; authorization: string | null; body: string };

export type ProviderStub = { requests: StubRequest[]; close: () => Promise<void> };

function answerFor(prompt: string): string {
  const start = prompt.indexOf("<route>\n");
  const end = prompt.indexOf("\n</route>");
  if (start < 0 || end < 0) return JSON.stringify({ outcome: "cannot_express", query: null, reason: "not in the catalogue" });
  const route = JSON.parse(prompt.slice(start + 8, end)) as {
    hops: { hopIndex: number; from: string; to: string; type: string; relationId: string }[];
    yourNotes?: unknown[];
  };
  const personal = Array.isArray(route.yourNotes) && route.yourNotes.length > 0;
  return JSON.stringify({
    schemaVersion: "1.0",
    segments: route.hops.map((h) => ({
      hopIndex: h.hopIndex,
      text: `${h.from} and ${h.to} are connected (${h.type.replaceAll("_", " ")})${personal ? ", as your own note says" : ""}.`,
      evidenceRelationIds: [h.relationId],
    })),
  });
}

function promptOf(body: string): string {
  const parsed = JSON.parse(body) as { messages?: { content?: unknown }[] };
  return (parsed.messages ?? [])
    .map((m) =>
      typeof m.content === "string"
        ? m.content
        : Array.isArray(m.content)
          ? m.content.map((c) => (typeof c === "object" && c !== null && "text" in c ? String((c as { text: unknown }).text) : "")).join("")
          : "",
    )
    .join("");
}

export async function startProviderStub(port: number): Promise<ProviderStub> {
  const requests: StubRequest[] = [];
  const server: Server = createServer((request, response) => {
    const chunks: Buffer[] = [];
    request.on("data", (c: Buffer) => chunks.push(c));
    request.on("end", () => {
      const body = Buffer.concat(chunks).toString("utf8");
      const authorization = request.headers.authorization ?? null;
      requests.push({ path: request.url ?? "", authorization, body });
      if (request.method !== "POST" || !request.url?.endsWith("/chat/completions")) {
        response.writeHead(404).end();
        return;
      }
      if (authorization?.includes("REFUSED")) {
        response.writeHead(401, { "Content-Type": "application/json" }).end('{"error":{"message":"invalid api key"}}');
        return;
      }
      let text: string;
      try {
        text = answerFor(promptOf(body));
      } catch {
        response.writeHead(400).end();
        return;
      }
      const half = Math.ceil(text.length / 2);
      const delta = (content: string) =>
        `data: ${JSON.stringify({ choices: [{ index: 0, delta: { content }, finish_reason: null }] })}\n\n`;
      response.writeHead(200, { "Content-Type": "text/event-stream", "Cache-Control": "no-store" });
      response.write(delta(text.slice(0, half)));
      response.write(delta(text.slice(half)));
      response.write(`data: ${JSON.stringify({ choices: [{ index: 0, delta: {}, finish_reason: "stop" }] })}\n\n`);
      response.write(`data: ${JSON.stringify({ choices: [], usage: { prompt_tokens: 900, completion_tokens: 250 } })}\n\n`);
      response.end("data: [DONE]\n\n");
    });
  });
  await new Promise<void>((resolve, reject) => {
    server.once("error", reject);
    // Loopback only: nothing outside this computer can reach it, and the API accepts plain http for a loopback address alone.
    server.listen(port, "127.0.0.1", resolve);
  });
  return {
    requests,
    close: () =>
      new Promise<void>((resolve) => {
        server.closeAllConnections();
        server.close(() => resolve());
      }),
  };
}
