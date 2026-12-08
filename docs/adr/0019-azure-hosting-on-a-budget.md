# 0019 — Azure hosting on a budget (D-59)

- **Status:** Proposed (2026-12-08). Nothing is deployed; the owner decides, and confirms every step that touches the subscription.
- **Date:** 2026-12-08
- **Decision makers:** the user (product owner: D-59, the resource group name), Claude (proposal and design)
- **Related:** D-02, D-20, D-24, D-49, D-52, D-57, D-58, D-59; NFR-01, NFR-04, NFR-05; ADR 0002 (PostgreSQL), ADR 0004 (Keycloak),
  ADR 0009 (secrets), ADR 0015 (observability), ADR 0018 (worker, setup); [`docs/azurecosts`](../azurecosts/README.md),
  [`infra/bicep`](../../infra/bicep/README.md), [`hosting/wake`](../../hosting/wake/README.md)

## Context

D-59 (user, 2026-12-08): host Sonstellation in Azure for **at most €45 a month**. The earlier estimate (2026-12-05) put a demo at €62.
The product today is a Docker Compose stack: web (Next.js), API (.NET 11), a long-running worker with a job queue in PostgreSQL,
PostgreSQL 19 with ≈ 20 GB, Keycloak, and a telemetry stack.

## Requirements

- R1. At most €45 a month, with an alert when it is reached.
- R2. One resource group, `rg-sonstellation`, created by the deployment (owner, 2026-12-08).
- R3. No secret, subscription id, tenant id or personal detail in the repository (public). Managed identity and least privilege.
- R4. Reproducible: infrastructure as code that passes `bicep build` and `lint` in CI without access to Azure.
- R5. A visitor who arrives while the app sleeps is told so honestly and ends on the page they asked for.
- R6. No change to the product in this work; what the product needs is listed, not built.

## Assumptions

- A1. ~~€45 is excluding VAT.~~ **Answered by the owner on 2026-12-08: €45 includes VAT**, so €37.19 excluding. Including 21 % VAT
  the B2s option is €50.68 at 60 awake hours and does not fit; **B1ms (€28.64 excluding, €34.65 including) is the starting size**,
  as the owner had already chosen (D-59), and the Bicep defaults are B1ms and a budget of 37.
- A2. Use is light: all three apps awake **60 hours a month** in total. The limit under €45 is 78 hours (B2s).
- A3. 4 GiB for PostgreSQL gives usable, not SLO-grade, response times with 20 GB of data. Unmeasured.
- A4. The product runs on PostgreSQL 18 (no 19-only SQL was found by reading; nothing was run on 18).
- A5. Cold starts fit in the front page's three minutes. Unmeasured.
- A6. Public images on GitHub Container Registry stay free of charge.

## Decision

1. **Container Apps, Consumption only, web / API / Keycloak at minimum 0; PostgreSQL flexible server Burstable B2s, version 18,
   64 GiB; the worker as Container Apps jobs; a free Static Web App as the front page.** Sweden Central (West Europe for the front
   page, where Sweden Central is not offered). **€41.88 a month** at A2 — calculated in `docs/azurecosts`.
2. **No virtual network.** In a workload-profiles environment a custom network adds a load balancer and two public addresses to the
   bill. The database therefore has public access limited to "Azure services", TLS, and a password in Key Vault.
3. **One user-assigned identity** reads the secrets (Key Vault Secrets User on that vault only). The containers get secrets as Key
   Vault references; parameters come from environment variables at deployment time.
4. **A subscription-scope template** creates `rg-sonstellation` and deploys modules per concern into it. The apps are deployed only
   when image references are given, so the platform can exist (and be inspected) before the product can run on it.
5. **A budget of €45 on the resource group**, alerts at 50, 80, 100 % and on the forecast; recipients are a parameter, default empty
   (then the subscription's owners).
6. **The front page and the app have different addresses.** The bookmark is the front page (`www.<domain>` or the bare domain); the app
   is `app.<domain>`, Keycloak `id.<domain>`. `Site__PublicUrl`, `AUTH_URL` and Keycloak's redirect addresses are the **app's** origin,
   so cookies and OIDC never involve the front page. Shared-map and help links are made from `Site__PublicUrl` and so point at the app:
   they bypass the front page, and a visitor who follows one while the app sleeps waits on the platform or sees the web tier's own
   "starting" page, which refreshes itself.
7. **Deep links through the front page are by path**: the front page serves itself on every path and forwards to the same path, query
   and fragment on the configured app origin. No target parameter exists, and the result is checked to be on that origin.
8. **Readiness is read across origins**: the app's ingress allows `GET` from the front page's origin (CORS at the ingress, not in the
   app); the page asks for a public page (`/en/help`) and counts only `200`. For a page behind sign-in it also waits until Keycloak
   answers anything. Fallback without CORS: load an image of the app.

## Alternatives considered

| Alternative | Why not |
|---|---|
| **One small VM running Compose as it is** | The honest second choice, and the only one that needs no product change. 4 GiB: €40.65, but the stack is assumed not to fit; 8 GiB: €66.54 always on, €45.30 reserved for a year, €40.65 at 12 hours a day. Keeps PostgreSQL 19, the wizard and the worker; costs patching, own TLS and backups, no scale to zero. **Take this if the follow-ups below are not worth building** |
| PostgreSQL B1ms (2 GiB) | €13.24 cheaper (total €28.64) and the only variant under €45 including VAT. Kept as a parameter; 2 GiB against 20 GB is expected to be slow. Decide after a measurement |
| PostgreSQL in a container on Container Apps | No durable local disk (Azure Files is not a place for a database), and it would have to run always |
| A virtual network with private access to the database | ≥ €6.65 for the addresses plus a load balancer; outside the budget |
| Front page and app on one address (the front page proxying) | Static Web Apps Free cannot proxy to a container app; a reverse proxy would be an always-on component |
| Target as a query parameter (`?to=`) | An open redirect to defend; the path carries the same information without it |
| Minimum 1 for the web app | €37.73 a month at idle rates for all three, ≈ €10.8 for the web app alone; the visitor would still wait for the API and Keycloak |
| Azure Container Registry | €4.62 a month; public images need no private registry |
| Region with a PostgreSQL 19 preview (US, Canada, East Asia) | A preview, and far from the users; prices there were not retrieved (West Europe's Burstable price is twice Sweden Central's) |
| App Service, AKS | Not re-priced. The 2026-12-05 estimate (§3.2) chose Container Apps over App Service; neither scales to zero |

## Consequences

Positive: fits R1 under A1 and A2 with €3.12 to spare; no server to patch; everything reproducible and removable with one command.

Negative: a cold start after five idle minutes; PostgreSQL 18, not 19 (deviates from D-24 in this variant); Burstable is "not
recommended for production"; no traces or metrics (the telemetry stack is not deployed — NFR-04 is not met here); several admin cards
show a permanent warning; the margin is smaller than any one of the risks in `docs/azurecosts`.

**Product follow-ups before a real deployment** (all on the BACKLOG; none built here):

1. Worker run-once mode (`worker --drain`: do what is queued and due, then exit), and admin texts that do not assume a worker that is
   always there; a way for "Update now" to start the import job.
2. Setup behind a cloud ingress (ADR 0018 named a one-time setup token as not taken) including the first administrator — today the
   wizard cannot run in Azure at all.
3. Publish the three images from CI, by digest.
4. The Data Protection certificate from Key Vault or a base64 setting instead of a file path.
5. CI on PostgreSQL 18 as well as 19.
6. Client address and rate limits behind the environment's proxy (`ForwardedHeaders` known networks have no fixed value there).
7. A readiness address that says "web and API answer" in one cheap, CORS-readable call.
8. No timers that keep a hidden tab calling the server.
9. Measure cold starts; a pre-built (optimised) Keycloak image if Keycloak dominates.
10. `TrailRetentionWorker`: remember the last run.

## Known limitations

- Nothing was applied or measured in Azure: no what-if, no cold start, no import, no invoice. Every such point is listed under
  "Unverified" in `docs/azurecosts`.
- The price API lists an "Environment Management Hour" meter (€66.54 a month) that Learn's billing page does not explain. If it ever
  applies to a Consumption-only environment, this decision is void.
- The budget alert is a notification. Nothing stops spending.
- The front page cannot wake the database (always on) and cannot start a VM (the VM alternative would need a function for that).
- The front page's addresses are literals in three files, checked by a test, edited by hand before upload.
- A custom domain bound with the CLI may be dropped by a later template deployment (unverified).
