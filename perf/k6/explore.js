// NFR-01 load profile for the Phase 1 gate: search, neighbourhood and artist detail p95 against the local full-dump catalog.
// The API must run with RateLimiting__PermitPerMinutePerIp raised (e.g. 100000000): all k6 traffic comes from one IP and the public
// limit (300/min/IP) would turn the run into a 429 benchmark.
// Run (from repo root): docker run --rm -v "$PWD/perf/k6:/k6" -w /k6 -e API=http://host.docker.internal:8080 -e API_TOKEN grafana/k6@sha256:3d8e5c7f1d53ec59408c2ffbd9943602a0985ffcbd4a2430ec00f3ffca89796e run explore.js  (k6 v2.4.0)
// Warm = the same requests repeat (OS/DB caches hot); cold = first touch of artists not requested before in this run.
import http from "k6/http";
import { check } from "k6";
import { SharedArray } from "k6/data";

const API = __ENV.API || "http://localhost:8080";
// Slice 4.9: the catalogue is for people on the user list, so every request carries an access token of a listed account (API_TOKEN,
// from perf/k6/token.sh; forwarded with a bare `-e API_TOKEN`, never typed on the command line). It lives five minutes: get it right before the run.
if (!__ENV.API_TOKEN) throw new Error("Set API_TOKEN: export API_TOKEN=$(bash perf/k6/token.sh), then add -e API_TOKEN to docker run.");
const AUTH = { Authorization: `Bearer ${__ENV.API_TOKEN}` };
const seeds = new SharedArray("seeds", () => JSON.parse(open("./seeds.json")));

export const options = {
  scenarios: {
    search: { executor: "constant-vus", vus: 4, duration: "60s", exec: "search" },
    neighborhood: { executor: "constant-vus", vus: 4, duration: "60s", exec: "neighborhood" },
    artist: { executor: "constant-vus", vus: 4, duration: "60s", exec: "artist" },
    filtered: { executor: "constant-vus", vus: 4, duration: "60s", exec: "filtered" },
    surprise: { executor: "constant-vus", vus: 2, duration: "60s", exec: "surprise" },
  },
  thresholds: {
    "http_req_duration{scenario:search}": ["p(95)<200"],
    "http_req_duration{scenario:neighborhood}": ["p(95)<200"],
    "http_req_duration{scenario:artist}": ["p(95)<200"],
    "http_req_duration{scenario:filtered}": ["p(95)<200"],
    "http_req_duration{scenario:surprise}": ["p(95)<1500"],
    http_req_failed: ["rate<0.01"],
  },
};

const queries = [
  "King's X",
  "kings x",
  "nirvana",
  "dream thea",
  "queens of the stone age",
  "kyuss",
  "bo diddley",
  "radiohead",
  "the beatles",
  "metallica",
];

export function search() {
  const q = queries[Math.floor(Math.random() * queries.length)];
  const r = http.get(`${API}/api/v1/search?q=${encodeURIComponent(q)}&limit=10`, { headers: AUTH, tags: { name: "search" } });
  check(r, { "search 200": (x) => x.status === 200 });
}

export function neighborhood() {
  const mbid = seeds[Math.floor(Math.random() * seeds.length)];
  const r = http.get(`${API}/api/v1/artists/${mbid}/neighborhood`, { headers: AUTH, tags: { name: "neighborhood" } });
  check(r, { "neighborhood 200": (x) => x.status === 200 });
}

// Artist detail (FR-040 side panel incl. discography). Various Artists (~300 k release groups) is the worst case and always in the mix.
const VARIOUS_ARTISTS = "89ad4ac3-39f7-470e-963a-56509c546377";

export function artist() {
  const mbid = Math.random() < 0.1 ? VARIOUS_ARTISTS : seeds[Math.floor(Math.random() * seeds.length)];
  const r = http.get(`${API}/api/v1/artists/${mbid}`, { headers: AUTH, tags: { name: "artist" } });
  check(r, { "artist 200": (x) => x.status === 200 });
}

// FR-021 / FR-030 (slice 2.6): the neighbourhood with filter combinations — genre, country, era, year and relation types, each present
// about half the time, so the mix covers single filters, combinations and none.
const genres = ["rock", "metal", "pop", "electronic", "jazz", "rock,metal", "punk,rock"];
const countries = ["US", "GB", "DE", "JP", "GB,US", "SE,NO,FI"];
const eras = ["1960-1979", "1980-1999", "2000-2100", "1000-1969"];
const typeSets = ["member_of", "member_of,side_project", "collaboration,credit", "influenced_by"];
const pick = (list) => list[Math.floor(Math.random() * list.length)];

export function filtered() {
  const mbid = seeds[Math.floor(Math.random() * seeds.length)];
  const params = [];
  if (Math.random() < 0.5) params.push(`genre=${pick(genres)}`);
  if (Math.random() < 0.5) params.push(`country=${pick(countries)}`);
  if (Math.random() < 0.5) params.push(`era=${pick(eras)}`);
  if (Math.random() < 0.3) params.push(`at=${1960 + Math.floor(Math.random() * 60)}`);
  if (Math.random() < 0.3) params.push(`types=${pick(typeSets)}`);
  const r = http.get(`${API}/api/v1/artists/${mbid}/neighborhood?${params.join("&")}`, { headers: AUTH, tags: { name: "filtered" } });
  check(r, { "filtered 200": (x) => x.status === 200 });
}

// FR-060 (slice 2.7): a seeded surprise jump from a seed artist, a fresh seed each time (a breadth-first walk to distance 4 per request,
// so it shares the path budget, not the neighbourhood one).
export function surprise() {
  const mbid = seeds[Math.floor(Math.random() * seeds.length)];
  const seed = Math.floor(Math.random() * 1e9);
  const r = http.get(`${API}/api/v1/surprise?from=${mbid}&seed=${seed}`, { headers: AUTH, tags: { name: "surprise" } });
  check(r, { "surprise 200": (x) => x.status === 200 });
}
