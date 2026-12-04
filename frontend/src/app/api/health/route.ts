// Liveness of the Next.js container (ADR 0015 §5): no dependencies checked.
export function GET() {
  return Response.json({ status: "Healthy" });
}
