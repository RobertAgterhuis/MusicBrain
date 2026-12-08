// Container Apps environment (Consumption profile only, no virtual network, no Dedicated profile: none of the fixed fees) with
//   web, api, keycloak  — container apps at minimum 0 replicas (scale to zero, D-59); one replica at most
//   job-son-worker-daily  — the worker, started once a day, stopped by its replica timeout (ADR 0019: the worker has no "drain" mode yet)
//   job-son-worker-import — the same worker with a long timeout, started by hand for an import or update
//   job-son-migrate       — schema migrations (the API never migrates)
//   job-son-dbinit        — the role and database for Keycloak, as infra/postgres/init/01-keycloak-db.sh does locally
// Secrets are Key Vault references read with the user-assigned identity; nothing secret is in this file or in its outputs.
param environmentName string
param location string
param tags object
param deployApps bool
param logAnalyticsWorkspaceName string
param storageAccountName string
param dataShareName string
param certificateShareName string
param identityId string
param keyVaultUri string
param secretNames array
param postgresFqdn string
param postgresAdminLogin string
param keycloakAdminName string
param webImage string
param apiImage string
param workerImage string
param sitePublicUrl string
param signInPublicUrl string
param frontPageOrigin string
param workerDailyCron string

@description('Keycloak, pinned by digest: the same image as infra/docker-compose.yml.')
param keycloakImage string = 'quay.io/keycloak/keycloak:26.8.2@sha256:7e66a96e4739239070aeaf72e4c5decf0f7f682cfc725b9f7ea2b336eaba38b3'

@description('psql client for job-son-dbinit, pinned by digest: the same image as infra/docker-compose.yml.')
param postgresClientImage string = 'postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e'

var webName = 'ca-son-web-${environmentName}'
var apiName = 'ca-son-api-${environmentName}'
var keycloakName = 'ca-son-id-${environmentName}'

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-02-01' existing = {
  name: logAnalyticsWorkspaceName
}

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: storageAccountName
}

resource environment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-sonstellation-${environmentName}'
  location: location
  tags: tags
  properties: {
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
    zoneRedundant: false
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: workspace.properties.customerId
        sharedKey: workspace.listKeys().primarySharedKey
      }
    }
  }
}

resource dataStorage 'Microsoft.App/managedEnvironments/storages@2025-01-01' = {
  parent: environment
  name: 'data'
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: dataShareName
      accessMode: 'ReadWrite'
    }
  }
}

resource secretsStorage 'Microsoft.App/managedEnvironments/storages@2025-01-01' = {
  parent: environment
  name: 'secrets'
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: certificateShareName
      accessMode: 'ReadOnly'
    }
  }
}

var defaultDomain = environment.properties.defaultDomain
var appUrl = empty(sitePublicUrl) ? 'https://${webName}.${defaultDomain}' : sitePublicUrl
var signInUrl = empty(signInPublicUrl) ? 'https://${keycloakName}.${defaultDomain}' : signInPublicUrl
var issuer = '${signInUrl}/realms/sonstellation'

var userIdentity = {
  type: 'UserAssigned'
  userAssignedIdentities: { '${identityId}': {} }
}

// Each app or job gets only the secrets it reads.
func vaultSecrets(all array, wanted array, vaultUri string, identity string) array =>
  map(filter(all, n => contains(wanted, n)), n => {
    name: n
    keyVaultUrl: '${vaultUri}secrets/${n}'
    identity: identity
  })

var dotnetSecretNames = ['postgres-connection', 'data-protection-certificate-password']
var apiSecrets = vaultSecrets(secretNames, concat(dotnetSecretNames, ['narration-client-bucket-key']), keyVaultUri, identityId)
var workerSecrets = vaultSecrets(secretNames, dotnetSecretNames, keyVaultUri, identityId)
var webSecrets = vaultSecrets(secretNames, ['auth-secret', 'auth-keycloak-secret'], keyVaultUri, identityId)
var keycloakSecretNames = ['keycloak-db-password', 'keycloak-admin-password', 'auth-keycloak-secret', 'setup-client-secret']
var dbInitSecrets = vaultSecrets(secretNames, ['postgres-admin-password', 'keycloak-db-password'], keyVaultUri, identityId)

var dotnetEnv = [
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'DOTNET_ENVIRONMENT', value: 'Production' }
  { name: 'ConnectionStrings__Sonstellation', secretRef: 'postgres-connection' }
  { name: 'DataProtection__CertificatePath', value: '/run/sonstellation/data-protection.pfx' }
  { name: 'DataProtection__CertificatePassword', secretRef: 'data-protection-certificate-password' }
]

var secretsVolume = { name: 'secrets', storageType: 'AzureFile', storageName: secretsStorage.name }
var secretsMount = { volumeName: 'secrets', mountPath: '/run/sonstellation' }

resource web 'Microsoft.App/containerApps@2025-01-01' = if (deployApps) {
  name: webName
  location: location
  tags: tags
  identity: userIdentity
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: webSecrets
      ingress: {
        external: true
        targetPort: 3000
        transport: 'auto'
        allowInsecure: false
        // The front page on another origin may read whether the app answers (hosting/wake); nothing else may.
        corsPolicy: empty(frontPageOrigin)
          ? null
          : {
              allowedOrigins: [frontPageOrigin]
              allowedMethods: ['GET']
              allowCredentials: false
              maxAge: 600
            }
      }
    }
    template: {
      containers: [
        {
          name: 'web'
          image: webImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: [
            { name: 'SONSTELLATION_API_URL', value: 'http://${apiName}' }
            // One proxy in front: the Container Apps ingress, which sets the rightmost X-Forwarded-For entry itself.
            { name: 'SONSTELLATION_TRUSTED_PROXY_HOPS', value: '1' }
            { name: 'SONSTELLATION_BIND_ADDRESS', value: '0.0.0.0' }
            { name: 'AUTH_URL', value: appUrl }
            { name: 'AUTH_SECRET', secretRef: 'auth-secret' }
            { name: 'AUTH_KEYCLOAK_ID', value: 'sonstellation-web' }
            { name: 'AUTH_KEYCLOAK_SECRET', secretRef: 'auth-keycloak-secret' }
            { name: 'AUTH_KEYCLOAK_ISSUER', value: issuer }
            { name: 'OTEL_SERVICE_NAME', value: 'sonstellation-web' }
          ]
          probes: [
            { type: 'Startup', httpGet: { path: '/api/health', port: 3000 }, periodSeconds: 2, failureThreshold: 60 }
          ]
        }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

resource api 'Microsoft.App/containerApps@2025-01-01' = if (deployApps) {
  name: apiName
  location: location
  tags: tags
  identity: userIdentity
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: apiSecrets
      // Reachable from inside the environment only; the web tier calls it by name over http.
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
        allowInsecure: true
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: concat(dotnetEnv, [
            { name: 'OTEL_SERVICE_NAME', value: 'sonstellation-api' }
            { name: 'Authentication__Authority', value: issuer }
            { name: 'Authentication__Audience', value: 'sonstellation-api' }
            { name: 'Site__PublicUrl', value: appUrl }
            { name: 'Narration__ClientBucketKey', secretRef: 'narration-client-bucket-key' }
            // Setup answers nobody behind an ingress (rule setup-access-v3, D-52): the installation is adopted instead (README.md).
            { name: 'Setup__BindAddress', value: '0.0.0.0' }
            { name: 'Setup__TrustedProxyHops', value: '1' }
          ])
          volumeMounts: [secretsMount]
          probes: [
            { type: 'Startup', httpGet: { path: '/health/live', port: 8080 }, periodSeconds: 2, failureThreshold: 60 }
          ]
        }
      ]
      volumes: [secretsVolume]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

resource keycloak 'Microsoft.App/containerApps@2025-01-01' = if (deployApps) {
  name: keycloakName
  location: location
  tags: tags
  identity: userIdentity
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: concat(vaultSecrets(secretNames, keycloakSecretNames, keyVaultUri, identityId), [
        // Not a secret: the realm file with its placeholders, delivered as a file through a secret volume (no image build, no upload).
        { name: 'realm', value: loadTextContent('../../keycloak/realm-sonstellation.json') }
      ])
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'keycloak'
          image: keycloakImage
          // TLS ends at the ingress, which sets the X-Forwarded headers Keycloak is told to trust.
          args: ['start', '--import-realm', '--http-enabled=true', '--health-enabled=true', '--proxy-headers=xforwarded']
          resources: { cpu: json('0.75'), memory: '1.5Gi' }
          env: [
            { name: 'KC_DB', value: 'postgres' }
            { name: 'KC_CACHE', value: 'local' }
            { name: 'KC_DB_URL', value: 'jdbc:postgresql://${postgresFqdn}:5432/keycloak?sslmode=require' }
            { name: 'KC_DB_USERNAME', value: 'keycloak' }
            { name: 'KC_DB_PASSWORD', secretRef: 'keycloak-db-password' }
            { name: 'KC_BOOTSTRAP_ADMIN_USERNAME', value: keycloakAdminName }
            { name: 'KC_BOOTSTRAP_ADMIN_PASSWORD', secretRef: 'keycloak-admin-password' }
            { name: 'KC_HOSTNAME', value: signInUrl }
            { name: 'AUTH_KEYCLOAK_SECRET', secretRef: 'auth-keycloak-secret' }
            { name: 'SONSTELLATION_SETUP_CLIENT_SECRET', secretRef: 'setup-client-secret' }
            { name: 'SONSTELLATION_PUBLIC_URL', value: appUrl }
          ]
          volumeMounts: [{ volumeName: 'realm', mountPath: '/opt/keycloak/data/import' }]
          // A JVM on three quarters of a core: five minutes to start before the platform gives up.
          probes: [{ type: 'Startup', tcpSocket: { port: 8080 }, periodSeconds: 5, failureThreshold: 60 }]
        }
      ]
      volumes: [
        {
          name: 'realm'
          storageType: 'Secret'
          secrets: [{ secretRef: 'realm', path: 'realm-sonstellation.json' }]
        }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

// The worker never exits by itself: the replica timeout ends it (SIGTERM puts a running job back in the queue, ADR 0018). It gets no
// Keycloak settings, so starting it does not wake Keycloak, and no database disk path: there is none on a managed server.
var workerContainer = {
  name: 'worker'
  image: workerImage
  resources: { cpu: json('1.0'), memory: '2Gi' }
  env: concat(dotnetEnv, [
    { name: 'OTEL_SERVICE_NAME', value: 'sonstellation-worker' }
    { name: 'Worker__DataRoot', value: '/data' }
  ])
  volumeMounts: [secretsMount, { volumeName: 'data', mountPath: '/data' }]
}
var workerVolumes = [
  secretsVolume
  // The image runs as uid 1654 and must be able to write its downloads.
  { name: 'data', storageType: 'AzureFile', storageName: dataStorage.name, mountOptions: 'uid=1654,gid=1654,nobrl' }
]

var jobs = [
  {
    name: 'job-son-worker-daily-${environmentName}'
    trigger: 'Schedule'
    timeout: 1200
    retries: 0
    secrets: workerSecrets
    containers: [workerContainer]
    volumes: workerVolumes
  }
  {
    name: 'job-son-worker-import-${environmentName}'
    trigger: 'Manual'
    timeout: 43200
    // Platform maintenance may interrupt a long run; the queue resumes at the last finished step.
    retries: 1
    secrets: workerSecrets
    containers: [workerContainer]
    volumes: workerVolumes
  }
  {
    name: 'job-son-migrate-${environmentName}'
    trigger: 'Manual'
    timeout: 3600
    retries: 0
    secrets: workerSecrets
    containers: [union(workerContainer, { name: 'migrate', command: ['dotnet', 'Sonstellation.Ingest.dll', 'migrate'] })]
    volumes: workerVolumes
  }
  {
    name: 'job-son-dbinit-${environmentName}'
    trigger: 'Manual'
    timeout: 300
    retries: 0
    secrets: dbInitSecrets
    containers: [
      {
        name: 'dbinit'
        image: postgresClientImage
        resources: { cpu: json('0.25'), memory: '0.5Gi' }
        command: ['sh', '-c', loadTextContent('dbinit.sh')]
        env: [
          { name: 'PGHOST', value: postgresFqdn }
          { name: 'PGUSER', value: postgresAdminLogin }
          { name: 'PGDATABASE', value: 'postgres' }
          { name: 'PGSSLMODE', value: 'require' }
          { name: 'PGPASSWORD', secretRef: 'postgres-admin-password' }
          { name: 'KEYCLOAK_DB_PASSWORD', secretRef: 'keycloak-db-password' }
        ]
      }
    ]
    volumes: []
  }
]

resource job 'Microsoft.App/jobs@2025-01-01' = [
  for item in jobs: if (deployApps) {
    name: item.name
    location: location
    tags: tags
    identity: userIdentity
    properties: {
      environmentId: environment.id
      workloadProfileName: 'Consumption'
      configuration: {
        triggerType: item.trigger
        replicaTimeout: item.timeout
        replicaRetryLimit: item.retries
        secrets: item.secrets
        manualTriggerConfig: item.trigger == 'Manual' ? { parallelism: 1, replicaCompletionCount: 1 } : null
        scheduleTriggerConfig: item.trigger == 'Schedule'
          ? { cronExpression: workerDailyCron, parallelism: 1, replicaCompletionCount: 1 }
          : null
      }
      template: {
        containers: item.containers
        volumes: item.volumes
      }
    }
  }
]

output appUrl string = appUrl
output signInUrl string = signInUrl
output environmentDefaultDomain string = defaultDomain
