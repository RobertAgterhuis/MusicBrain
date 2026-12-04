import { registerOTel } from "@vercel/otel";
import { assertProxyConfig } from "@/lib/proxy-config";

// OpenTelemetry for the Next.js server (ADR 0015): OTLP to the collector, W3C trace context propagated to the API.
// Endpoint and protocol come from OTEL_EXPORTER_OTLP_* environment variables (.env.example).
export function register() {
  assertProxyConfig();
  registerOTel({ serviceName: process.env.OTEL_SERVICE_NAME ?? "sonstellation-web" });
}
