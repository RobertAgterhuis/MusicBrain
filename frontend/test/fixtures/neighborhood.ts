// A small, hand-made extract shaped like the API's King's X neighbourhood (real MBIDs, simplified edges).
import type { components } from "@sonstellation/api-client";

type Summary = components["schemas"]["ArtistSummaryDto"];
type Relation = components["schemas"]["RelationDto"];

export const KINGS_X = "c8f5272e-8a94-4807-9099-70181e92fc46";
export const DOUG = "8caafd6a-3a82-4e17-afb0-611fe49779b6";
export const TY = "9d5d0f89-88cb-4f49-8719-d592d7567845";
export const JERRY = "da88db9b-d74d-4854-a4dc-eb6708340d3a";
export const JELLY_JAM = "246f0c12-d09c-4c75-a1ff-970a58fb3d24";
export const KXM = "a4d58597-f741-4953-a70d-7e006e8fccdb";
export const DREAM_THEATER = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";

const period = (begin: string | null = null, end: string | null = null) => ({ begin, end, ended: end !== null });
const summary = (mbid: string, name: string, kind: string, genreFamily: string | null, prominence: number): Summary => ({
  mbid,
  name,
  kind,
  disambiguation: null,
  country: "US",
  lifeSpan: period(),
  genreFamily,
  prominence,
});
const rel = (id: string, type: string, from: string, to: string, extra: Partial<Relation> = {}): Relation => ({
  id,
  type,
  role: null,
  from,
  to,
  period: period(),
  source: "musicbrainz",
  license: "CC0-1.0",
  confidence: 1,
  derived: false,
  evidenceRelationIds: [],
  ...extra,
});

export const centre = summary(KINGS_X, "King’s X", "group", "rock", 0.996);

export const neighborhood: components["schemas"]["NeighborhoodResponse"] = {
  center: KINGS_X,
  nodes: [
    centre,
    summary(DOUG, "Doug Pinnick", "person", "rock", 0.98),
    summary(TY, "Ty Tabor", "person", "rock", 0.99),
    summary(JERRY, "Jerry Gaskill", "person", null, 0.88),
    summary(JELLY_JAM, "The Jelly Jam", "group", "rock", 0.95),
    summary(KXM, "KXM", "group", "metal", 0.94),
  ],
  edges: [
    rel("e1", "member_of", DOUG, KINGS_X, { period: period("1985") }),
    rel("e2", "member_of", TY, KINGS_X, { period: period("1985") }),
    rel("e3", "member_of", JERRY, KINGS_X),
    rel("e4", "side_project", JELLY_JAM, KINGS_X, { source: "derived", derived: true }),
    rel("e5", "side_project", KXM, KINGS_X, { source: "derived", derived: true }),
    rel("e6", "member_of", TY, JELLY_JAM),
    rel("e7", "member_of", DOUG, KXM, { role: "bass guitar", period: period("2013") }),
    rel("e8", "credit", TY, KINGS_X, { role: "producer" }),
  ],
  clusters: [{ relationType: "collaboration", hiddenCount: 23 }],
  at: null,
  dataVersion: "mb-test",
  years: null,
  timeRule: "time-filter-v1",
  dateUnknownEdges: [],
  filterRule: "neighbour-filter-v1",
  facets: [],
  types: ["member_of", "side_project", "solo_project", "collaboration"],
};
