# Hosting in Azure

Status: **proposed, not deployed** (D-59; [ADR 0019](adr/0019-azure-hosting-on-a-budget.md)). The supported way to run Sonstellation
today is the self-hosted Docker variant: [`install.md`](install.md).

| What | Where |
|---|---|
| The decision, its alternatives and what the product still needs | [ADR 0019](adr/0019-azure-hosting-on-a-budget.md) |
| What it costs, item by item, and what is unverified | [`azurecosts/README.md`](azurecosts/README.md), prices in [`azurecosts/unit-prices.md`](azurecosts/unit-prices.md) |
| The templates and the owner's deployment steps (what-if first, confirmation points, teardown) | [`../infra/bicep/README.md`](../infra/bicep/README.md) |
| The "waking up" front page | [`../hosting/wake/README.md`](../hosting/wake/README.md) |

In short: web, API and Keycloak as Azure Container Apps that scale to zero, PostgreSQL 18 on a small always-on managed server, the
worker as jobs, and a free static page that wakes the app and forwards the visitor. About €42 a month excluding VAT at two awake
hours a day, against a limit of €45. The product cannot yet be installed there end to end: see the follow-ups in the ADR.
