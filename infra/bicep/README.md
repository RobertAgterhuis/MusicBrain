# Azure on a budget (D-59) — infrastructure as code

Status: **compiled and linted, never applied.** No what-if has been run and nothing exists in Azure. The design and its alternatives
are in [ADR 0019](../../docs/adr/0019-azure-hosting-on-a-budget.md) (Proposed); the costs in
[`docs/azurecosts`](../../docs/azurecosts/README.md).

> **Read this first.** The template deploys a complete platform, but the product cannot yet be installed on it end to end: setup
> answers nobody behind an ingress, the worker has no run-once mode and CI publishes no images. Steps 6 and 7 below say where that
> bites. The follow-ups are in ADR 0019 and `docs/BACKLOG.md`. Step 5 alone (no images) costs about €35 a month from the moment it runs.

## What it creates

One resource group, **`rg-sonstellation`**, created by the deployment itself (`main.bicep` has subscription scope), in **Sweden Central**:

| Module | Resources |
|---|---|
| `observability.bicep` | Log Analytics workspace, daily cap 0.15 GB, 30 days |
| `keyvault.bicep`, `secrets.bicep` | Key Vault (RBAC, soft delete 90 days, purge protection) and nine secrets |
| `identity.bicep` | One user-assigned identity with *Key Vault Secrets User* on that vault only |
| `postgres.bicep` | PostgreSQL flexible server 18, Burstable B2s, 64 GiB, 7-day backup, password sign-in, firewall "Azure services only", extensions `pg_trgm`, `unaccent`, `uuid-ossp` allowed |
| `storage.bicep` | Storage account with file shares `data` (worker's working folder) and `secrets` (the Data Protection certificate) |
| `containerapps.bicep` | Consumption-only environment (no virtual network); apps web, API (internal), Keycloak — all minimum 0, maximum 1; jobs worker-daily (03:15 UTC), worker-import, migrate, dbinit. **Only when the three image parameters are set** |
| `staticwebapp.bicep` | Static Web Apps Free in West Europe (the service is not offered in Sweden Central) for [`hosting/wake`](../../hosting/wake/README.md) |
| `budget.bicep` | A €37 monthly budget on the resource group (€45 including 21 % VAT; Azure counts costs without VAT): alerts at 50, 80, 100 % actual and 100 % forecast. It warns; it stops nothing |

No secret is in a file: `main.bicepparam` reads every secret from an environment variable and stops when one is missing.

## Before you start

- **Role of the deploying account.** The deployment creates a resource group, resources, two role assignments and a budget. Least
  privilege: **Contributor** on the subscription (to create the group and its resources; it also covers the budget) **plus Role Based
  Access Control Administrator** on the subscription, with the condition limited to the roles *Key Vault Secrets User* and *Key Vault
  Secrets Officer*. **Owner** on the subscription also works and is broader than needed. If someone else creates the empty group
  `rg-sonstellation` first, both roles are enough on that group alone only with a group-scope template, which this is not. (Role
  contents are from memory of the built-in roles, not re-read on Learn: check in the portal before relying on it.)
- **Resource providers** that must be registered: `Microsoft.App`, `Microsoft.OperationalInsights`, `Microsoft.Insights`,
  `Microsoft.KeyVault`, `Microsoft.ManagedIdentity`, `Microsoft.DBforPostgreSQL`, `Microsoft.Storage`, `Microsoft.Web`,
  `Microsoft.Consumption` (and `Microsoft.CostManagement` for the budget's notifications). `Microsoft.Resources` and
  `Microsoft.Authorization` are always registered.
- Azure CLI with Bicep (`az bicep install`), a shell that keeps environment variables (the examples are Bash).

**Every step marked ⛔ changes the subscription: run it yourself, after reading its what-if.** Never paste a subscription id, tenant id
or secret into a file in this repository — it is public.

## Steps

### 1. Sign in (reads only)

```bash
az login --tenant <tenant-id>
az account set --subscription <subscription-id>
az account show --query "{name:name, tenant:tenantId}" -o table   # check it is the right one
```

### 2. Check the resource providers

```bash
for p in Microsoft.App Microsoft.OperationalInsights Microsoft.Insights Microsoft.KeyVault Microsoft.ManagedIdentity \
         Microsoft.DBforPostgreSQL Microsoft.Storage Microsoft.Web Microsoft.Consumption Microsoft.CostManagement; do
  az provider show --namespace "$p" --query "{provider:namespace, state:registrationState}" -o tsv
done
```

⛔ For each one that is not `Registered`: `az provider register --namespace <provider>` (needs Contributor on the subscription).

### 3. Put the secrets in the shell, not in a file

```bash
gen() { openssl rand -base64 36 | tr -d '\n'; }
export SONSTELLATION_POSTGRES_ADMIN_PASSWORD="$(gen)"
export SONSTELLATION_KEYCLOAK_DB_PASSWORD="$(gen)"
export SONSTELLATION_KEYCLOAK_ADMIN_PASSWORD="$(gen)"
export SONSTELLATION_AUTH_SECRET="$(gen)"
export SONSTELLATION_AUTH_KEYCLOAK_SECRET="$(gen)"
export SONSTELLATION_SETUP_CLIENT_SECRET="$(gen)"
export SONSTELLATION_NARRATION_CLIENT_BUCKET_KEY="$(gen)"
export SONSTELLATION_DATA_PROTECTION_CERTIFICATE_PASSWORD="$(gen)"
```

They end up in Key Vault; read them back there (you need *Key Vault Secrets Officer*: pass your admin group's object id as
`keyVaultAdminsGroupId`, at run time, not in a file). **A second deployment from a new shell needs the same values**: read them from
Key Vault into the same variables first, or the template overwrites the secrets with new ones and the database password no longer
matches.

### 4. What-if — always first

```bash
cd infra/bicep
az deployment sub what-if --name sonstellation-budget --location swedencentral \
  --template-file main.bicep --parameters main.bicepparam
```

Read the whole list. **Confirmation point:** only creations, all inside `rg-sonstellation`, no container apps yet (no images set), a
PostgreSQL server `Standard_B1ms` with 64 GiB, a budget of 37.

### 5. ⛔ Deploy the platform

```bash
az deployment sub create --name sonstellation-budget --location swedencentral \
  --template-file main.bicep --parameters main.bicepparam
```

Optional parameters, added as `--parameters name=value` after the file: `budgetContactEmails='["<address>"]'` (default: the
subscription's owners are told), `keyVaultAdminsGroupId=<object-id>`, `postgresSkuName=Standard_B1ms` (€13 cheaper, 2 GiB),
`postgresStorageGb=32` (cannot be made smaller later).

### 6. Images and the certificate, then the apps

1. **Images.** CI builds the web, API and worker images but publishes none (follow-up). Until it does: build the three Dockerfiles
   and push them to a registry the environment can pull from without credentials (public GitHub Container Registry packages), and
   refer to them **by digest**.
2. **Data Protection certificate** (the API reads a PFX file; follow-up: read it from Key Vault):

   ```bash
   openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=sonstellation-data-protection" -keyout dp.key -out dp.crt
   openssl pkcs12 -export -inkey dp.key -in dp.crt -out data-protection.pfx \
     -passout env:SONSTELLATION_DATA_PROTECTION_CERTIFICATE_PASSWORD
   export AZURE_STORAGE_KEY="$(az storage account keys list -g rg-sonstellation -n <storage-account> --query '[0].value' -o tsv)"
   az storage file upload --account-name <storage-account> --share-name secrets --source data-protection.pfx   # ⛔
   rm dp.key dp.crt data-protection.pfx; unset AZURE_STORAGE_KEY
   ```

   Keep a copy of the PFX somewhere safe outside the repository: without it the stored service keys of users cannot be read.
3. Set the addresses and images, **what-if again**, then ⛔ deploy again (same two commands as steps 4 and 5):

   ```bash
   export SONSTELLATION_WEB_IMAGE="<registry>/<web>@sha256:<digest>"
   export SONSTELLATION_API_IMAGE="<registry>/<api>@sha256:<digest>"
   export SONSTELLATION_WORKER_IMAGE="<registry>/<worker>@sha256:<digest>"
   export SONSTELLATION_FRONT_PAGE_ORIGIN="https://<front page host>"   # output frontPageHostName, or your domain
   # only with your own domain (step 9); leave unset to use the environment's default addresses:
   export SONSTELLATION_SITE_PUBLIC_URL="https://app.<domain>"
   export SONSTELLATION_SIGN_IN_PUBLIC_URL="https://id.<domain>"
   ```

   **Decide the public addresses before the first start of Keycloak**: the realm (redirect addresses) is imported once. Changing them
   later is an edit in the Keycloak console.

### 7. Database, migrations, data

```bash
az containerapp job start -g rg-sonstellation -n job-son-dbinit-prd    # ⛔ Keycloak's role and database
az containerapp job start -g rg-sonstellation -n job-son-migrate-prd   # ⛔ schema
az containerapp job execution list -g rg-sonstellation -n job-son-migrate-prd -o table
```

**Here the product stops today.** The data import is started by the setup wizard, and setup answers only a browser on the same
computer (D-52) — never through an ingress. Until the follow-up "setup behind a cloud ingress" is built, the only route is by hand:
put an extracted MusicBrainz dump on the `data` share and start `job-son-worker-import-prd` with the command overridden to
`dotnet Sonstellation.Ingest.dll musicbrainz /data/<folder>` (the installation is then adopted as completed at the next migrate), and
create the first administrator in the Keycloak console (realm role `admin`). **This route has not been tried.** After that,
"Update now" on the admin screen only queues the work: start `job-son-worker-import-prd` yourself.

### 8. The front page

1. In `hosting/wake`, replace the two placeholder origins in the three places its [README](../../hosting/wake/README.md) names and run
   `npm test` there.
2. ⛔ Upload (the token is read from the environment, never typed on the command line):

   ```bash
   export SWA_CLI_DEPLOYMENT_TOKEN="$(az staticwebapp secrets list -g rg-sonstellation -n <static-site-name> --query properties.apiKey -o tsv)"
   npx @azure/static-web-apps-cli deploy hosting/wake --env production
   unset SWA_CLI_DEPLOYMENT_TOKEN
   ```

3. Do not commit the edited addresses unless you mean to publish them.

### 9. Your own domain (optional, free certificates)

Bookmark = the front page (`www.<domain>` or the bare domain) → Static Web Apps custom domain. `app.<domain>` → the web app,
`id.<domain>` → Keycloak: ⛔ `az containerapp hostname add` and `az containerapp hostname bind --validation-method CNAME` with a managed
certificate ([Learn](https://learn.microsoft.com/azure/container-apps/custom-domains-managed-certificates)). A later template
deployment may drop a binding made this way (unverified; follow-up) — run what-if and re-bind if it says so.

### 10. Watch the money

After two days: Cost analysis on `rg-sonstellation`, grouped by meter. Look for anything named *Environment Management* or
*Dedicated* (should not be there), the Container Apps seconds (are the apps going back to zero?) and PostgreSQL backup storage.

## Teardown

```bash
az group delete --name rg-sonstellation        # ⛔ deletes everything, including the database and its backups
az deployment sub delete --name sonstellation-budget
```

The Key Vault has purge protection: it stays soft-deleted for 90 days and keeps its name. A new deployment in that time fails on the
vault's name until you recover it (`az keyvault recover`) — it cannot be purged earlier. The budget goes with the group.

## Checks that run without Azure

```bash
az bicep build --file infra/bicep/main.bicep --stdout > /dev/null
az bicep lint --file infra/bicep/main.bicep
```

Both are in CI (job *infra*). `bicep build-params main.bicepparam` needs the eight secret variables set (any value of the right length).
