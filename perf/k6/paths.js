// D-21 path SLO (FR-050): p95 < 1.5 s for 50 fixed pairs (ADR 0002 scenario 6) against the local full-dump catalog.
// path-pairs.json: Bo Diddley → Queens of the Stone Age (the Phase 2 demo) plus 49 pairs drawn deterministically from the 10,000 most
// prominent artists (order by md5(mbid)); about three in four of those have no path within 6 hops, which is part of the load.
// The API must run with RateLimiting__PermitPerMinutePerIp raised (see explore.js).
// Run (from repo root): docker run --rm -v "$PWD/perf/k6:/k6" -w /k6 -e API=http://host.docker.internal:8080 -e API_TOKEN grafana/k6@sha256:3d8e5c7f1d53ec59408c2ffbd9943602a0985ffcbd4a2430ec00f3ffca89796e run paths.js  (k6 v2.4.0)
import http from "k6/http";
import { check } from "k6";
import { SharedArray } from "k6/data";

const API = __ENV.API || "http://localhost:8080";
// Slice 4.9: an access token of a listed account on every request (see explore.js).
if (!__ENV.API_TOKEN) throw new Error("Set API_TOKEN: export API_TOKEN=$(bash perf/k6/token.sh), then add -e API_TOKEN to docker run.");
const AUTH = { Authorization: `Bearer ${__ENV.API_TOKEN}` };
const pairs = new SharedArray("pairs", () => JSON.parse(open("./path-pairs.json")));

export const options = {
  scenarios: {
    paths: { executor: "constant-vus", vus: 4, duration: "60s", exec: "paths" },
  },
  thresholds: {
    "http_req_duration{scenario:paths}": ["p(95)<1500"],
    http_req_failed: ["rate<0.01"],
  },
};

export function paths() {
  const [from, to] = pairs[Math.floor(Math.random() * pairs.length)];
  const r = http.get(`${API}/api/v1/paths?from=${from}&to=${to}`, { headers: AUTH, tags: { name: "paths" } });
  check(r, { "paths 200": (x) => x.status === 200, "paths not over budget": (x) => x.json("outcome") !== "budget_exceeded" });
}
