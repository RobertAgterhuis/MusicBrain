// Sonstellation — Azure hosting on a budget (D-59, ADR 0019, docs/azurecosts). NOT deployed: every step in README.md is for the owner
// to run and to confirm (tenant-changing action). Subscription scope: the template creates the one resource group and deploys every
// module into it. No secrets in files (ADR 0009): secure parameters are asked for at deployment time and go straight into Key Vault.
//
// Two passes (README.md): the first, without image parameters, creates everything that costs little and holds state (Key Vault,
// PostgreSQL, storage, the Container Apps environment, the front page, the budget). The second, with the three image references,
// adds the container apps and jobs.
targetScope = 'subscription'

@description('Name of the one resource group that holds everything. Created by this deployment.')
param resourceGroupName string = 'rg-sonstellation'

@description('Azure region. Sweden Central is the cheapest EU region for this mix (docs/azurecosts).')
param location string = 'swedencentral'

@description('Region of the Static Web Apps resource (metadata only, the content is served globally). Sweden Central does not offer it.')
@allowed(['westeurope', 'centralus', 'eastus2', 'westus2', 'eastasia'])
param frontPageLocation string = 'westeurope'

@description('Short environment name.')
@allowed(['dev', 'tst', 'prd'])
param environmentName string = 'prd'

@description('Object id of the Entra group that administers secrets (Key Vault Secrets Officer). Empty = no assignment.')
param keyVaultAdminsGroupId string = ''

@description('Monthly budget in the billing currency of the subscription, excluding VAT as Azure counts costs (D-59: EUR 45 including 21 % VAT = 37).')
@minValue(1)
param monthlyBudget int = 37

@description('E-mail addresses that get the budget alerts. Empty = the owners of the resource group are notified instead.')
param budgetContactEmails array = []

@description('First day of the month the budget starts in (yyyy-MM-01). Defaults to the current month.')
param budgetStartDate string = utcNow('yyyy-MM-01')

@description('PostgreSQL compute. Standard_B1ms (2 GiB) is the default: the only size that fits EUR 45 a month including VAT (D-59). Standard_B2s (4 GiB) costs about EUR 13 a month more and is the next step when it does not perform.')
@allowed(['Standard_B1ms', 'Standard_B2s', 'Standard_B2ms'])
param postgresSkuName string = 'Standard_B1ms'

@description('PostgreSQL storage in GiB. It can grow later, never shrink.')
@allowed([32, 64, 128])
param postgresStorageGb int = 64

@description('PostgreSQL administrator login.')
param postgresAdminLogin string = 'sonstellation'

@description('PostgreSQL administrator password. Asked for at deployment time; stored only in Key Vault.')
@secure()
param postgresAdminPassword string

@description('Password of the PostgreSQL role "keycloak" (created by the job job-son-dbinit).')
@secure()
param keycloakDbPassword string

@description('Keycloak bootstrap administrator name.')
param keycloakAdminName string = 'kc-admin'

@description('Keycloak bootstrap administrator password.')
@secure()
param keycloakAdminPassword string

@description('Session secret of the web tier (at least 32 characters).')
@secure()
@minLength(32)
param authSecret string

@description('Client secret of the Keycloak client sonstellation-web.')
@secure()
param authKeycloakSecret string

@description('Client secret of the Keycloak client sonstellation-setup. The realm import needs a value; the worker in Azure never gets it.')
@secure()
param setupClientSecret string

@description('Key for anonymous quota buckets in the API (at least 32 characters).')
@secure()
@minLength(32)
param narrationClientBucketKey string

@description('Password of the Data Protection certificate (data-protection.pfx on the "secrets" file share).')
@secure()
param dataProtectionCertificatePassword string

@description('Web image, pinned by digest (registry/name@sha256:...). Empty = no apps or jobs are deployed (first pass).')
param webImage string = ''

@description('API image, pinned by digest.')
param apiImage string = ''

@description('Worker (Sonstellation.Ingest) image, pinned by digest.')
param workerImage string = ''

@description('Public address of the app when a custom domain is bound (https://app.example.org). Empty = the generated Container Apps address.')
param sitePublicUrl string = ''

@description('Public address of Keycloak when a custom domain is bound (https://id.example.org). Empty = the generated address.')
param signInPublicUrl string = ''

@description('Origin of the "waking up" front page (https://example.org). It may read the app\'s readiness answer (CORS at the ingress). Empty = no origin allowed.')
param frontPageOrigin string = ''

@description('Cron expression (UTC) of the daily worker run that performs the update check (rule update-check-schedule-v1).')
param workerDailyCron string = '15 3 * * *'

var suffix = uniqueString(subscription().id, resourceGroupName, environmentName)
var tags = {
  product: 'sonstellation'
  environment: environmentName
  managedBy: 'bicep'
  decision: 'D-59'
}
var deployApps = !empty(webImage) && !empty(apiImage) && !empty(workerImage)

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: resourceGroupName
  location: location
  tags: tags
}

module observability 'modules/observability.bicep' = {
  scope: group
  name: 'observability'
  params: {
    name: 'log-sonstellation-${environmentName}-${suffix}'
    location: location
    tags: tags
  }
}

module keyVault 'modules/keyvault.bicep' = {
  scope: group
  name: 'keyvault'
  params: {
    name: take('kv-son-${environmentName}-${suffix}', 24)
    location: location
    tags: tags
    logAnalyticsWorkspaceId: observability.outputs.workspaceId
    keyVaultAdminsGroupId: keyVaultAdminsGroupId
  }
}

module identity 'modules/identity.bicep' = {
  scope: group
  name: 'identity'
  params: {
    name: 'id-sonstellation-${environmentName}'
    location: location
    tags: tags
    keyVaultName: keyVault.outputs.vaultName
  }
}

module postgres 'modules/postgres.bicep' = {
  scope: group
  name: 'postgres'
  params: {
    name: 'psql-son-${environmentName}-${suffix}'
    location: location
    tags: tags
    skuName: postgresSkuName
    storageGb: postgresStorageGb
    administratorLogin: postgresAdminLogin
    administratorPassword: postgresAdminPassword
  }
}

module storage 'modules/storage.bicep' = {
  scope: group
  name: 'storage'
  params: {
    name: take('stson${environmentName}${suffix}', 24)
    location: location
    tags: tags
  }
}

// Names and values in the same order; the names alone go to the container apps module, which builds Key Vault references from them.
var secretNames = [
  'postgres-connection'
  'postgres-admin-password'
  'keycloak-db-password'
  'keycloak-admin-password'
  'auth-secret'
  'auth-keycloak-secret'
  'setup-client-secret'
  'narration-client-bucket-key'
  'data-protection-certificate-password'
]
var secretValues = [
  'Host=${postgres.outputs.fqdn};Database=sonstellation;Username=${postgresAdminLogin};Password=${postgresAdminPassword};SSL Mode=Require'
  postgresAdminPassword
  keycloakDbPassword
  keycloakAdminPassword
  authSecret
  authKeycloakSecret
  setupClientSecret
  narrationClientBucketKey
  dataProtectionCertificatePassword
]

module secrets 'modules/secrets.bicep' = {
  scope: group
  name: 'secrets'
  params: {
    keyVaultName: keyVault.outputs.vaultName
    tags: tags
    values: toObject(secretNames, n => n, n => secretValues[indexOf(secretNames, n)])
  }
}

module containerApps 'modules/containerapps.bicep' = {
  scope: group
  name: 'containerapps'
  // The apps read Key Vault at start: the secrets come first (the identity module, with its right to read them, is already
  // a dependency through identityId).
  dependsOn: [secrets]
  params: {
    environmentName: environmentName
    location: location
    tags: tags
    deployApps: deployApps
    logAnalyticsWorkspaceName: observability.outputs.workspaceName
    storageAccountName: storage.outputs.accountName
    dataShareName: storage.outputs.dataShareName
    certificateShareName: storage.outputs.certificateShareName
    identityId: identity.outputs.id
    keyVaultUri: keyVault.outputs.vaultUri
    secretNames: secretNames
    postgresFqdn: postgres.outputs.fqdn
    postgresAdminLogin: postgresAdminLogin
    keycloakAdminName: keycloakAdminName
    webImage: webImage
    apiImage: apiImage
    workerImage: workerImage
    sitePublicUrl: sitePublicUrl
    signInPublicUrl: signInPublicUrl
    frontPageOrigin: frontPageOrigin
    workerDailyCron: workerDailyCron
  }
}

module frontPage 'modules/staticwebapp.bicep' = {
  scope: group
  name: 'frontpage'
  params: {
    name: 'stapp-sonstellation-${environmentName}-${suffix}'
    location: frontPageLocation
    tags: tags
  }
}

module budget 'modules/budget.bicep' = {
  scope: group
  name: 'budget'
  params: {
    name: 'budget-sonstellation-${environmentName}'
    amount: monthlyBudget
    startDate: budgetStartDate
    contactEmails: budgetContactEmails
  }
}

output resourceGroupName string = group.name
output keyVaultUri string = keyVault.outputs.vaultUri
output logAnalyticsWorkspaceId string = observability.outputs.workspaceId
output postgresFqdn string = postgres.outputs.fqdn
output storageAccountName string = storage.outputs.accountName
output frontPageHostName string = frontPage.outputs.defaultHostName
output appUrl string = containerApps.outputs.appUrl
output signInUrl string = containerApps.outputs.signInUrl
