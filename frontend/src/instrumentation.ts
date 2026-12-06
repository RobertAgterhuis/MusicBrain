import { registerOTel, type Configuration } from "@vercel/otel";
import { assertProxyConfig } from "@/lib/proxy-config";
import { redactSpan, type RedactableSpan } from "@/lib/telemetry-redaction";

type SpanProcessor = Exclude<NonNullable<Configuration["spanProcessors"]>[number], string>;

/** D-41: share tokens are removed from span names and attributes before the exporter sees the span (it runs before "auto"). */
const redactShareTokenProcessor: SpanProcessor = {
  onStart: () => undefined,
  // A finished span is read-only by type, but its fields are plain properties; rewriting them here is the documented way to scrub data.
  onEnd: (span) => redactSpan(span as unknown as RedactableSpan),
  forceFlush: () => Promise.resolve(),
  shutdown: () => Promise.resolve(),
};

// OpenTelemetry for the Next.js server (ADR 0015): OTLP to the collector, W3C trace context propagated to the API.
// Endpoint and protocol come from OTEL_EXPORTER_OTLP_* environment variables (.env.example).
export function register() {
  assertProxyConfig();
  registerOTel({
    serviceName: process.env.OTEL_SERVICE_NAME ?? "sonstellation-web",
    spanProcessors: [redactShareTokenProcessor, "auto"],
  });
}
