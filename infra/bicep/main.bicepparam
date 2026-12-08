using 'main.bicep'

// No secrets here (ADR 0009). Secure parameters are read from the environment of the shell that runs the deployment (README.md):
// set each variable there, never in a file. A missing variable stops the deployment before anything is sent to Azure.
param resourceGroupName = 'rg-sonstellation'
param location = 'swedencentral'
param environmentName = 'prd'
param monthlyBudget = 37
param budgetContactEmails = []

param postgresAdminPassword = readEnvironmentVariable('SONSTELLATION_POSTGRES_ADMIN_PASSWORD')
param keycloakDbPassword = readEnvironmentVariable('SONSTELLATION_KEYCLOAK_DB_PASSWORD')
param keycloakAdminPassword = readEnvironmentVariable('SONSTELLATION_KEYCLOAK_ADMIN_PASSWORD')
param authSecret = readEnvironmentVariable('SONSTELLATION_AUTH_SECRET')
param authKeycloakSecret = readEnvironmentVariable('SONSTELLATION_AUTH_KEYCLOAK_SECRET')
param setupClientSecret = readEnvironmentVariable('SONSTELLATION_SETUP_CLIENT_SECRET')
param narrationClientBucketKey = readEnvironmentVariable('SONSTELLATION_NARRATION_CLIENT_BUCKET_KEY')
param dataProtectionCertificatePassword = readEnvironmentVariable('SONSTELLATION_DATA_PROTECTION_CERTIFICATE_PASSWORD')

// Second pass only: image references pinned by digest, and the public addresses once the domains are bound.
param webImage = readEnvironmentVariable('SONSTELLATION_WEB_IMAGE', '')
param apiImage = readEnvironmentVariable('SONSTELLATION_API_IMAGE', '')
param workerImage = readEnvironmentVariable('SONSTELLATION_WORKER_IMAGE', '')
param sitePublicUrl = readEnvironmentVariable('SONSTELLATION_SITE_PUBLIC_URL', '')
param signInPublicUrl = readEnvironmentVariable('SONSTELLATION_SIGN_IN_PUBLIC_URL', '')
param frontPageOrigin = readEnvironmentVariable('SONSTELLATION_FRONT_PAGE_ORIGIN', '')
