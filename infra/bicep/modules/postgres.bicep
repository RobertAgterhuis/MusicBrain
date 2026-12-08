// Azure Database for PostgreSQL flexible server, Burstable, no high availability (docs/azurecosts, scenario "Budget").
// Version 18: managed PostgreSQL 19 is a preview outside Europe (checked 2026-12-08), the app runs 19 locally (D-24) — ADR 0019.
// Public access: a virtual network would add a load balancer and two public addresses to the Container Apps bill (about EUR 23 a
// month), which the budget does not carry. The firewall admits Azure services only; TLS is required; the password is in Key Vault.
param name string
param location string
param tags object
param skuName string
param storageGb int
param administratorLogin string

@secure()
param administratorPassword string

@allowed(['18', '17'])
param version string = '18'

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2025-08-01' = {
  name: name
  location: location
  tags: tags
  sku: {
    name: skuName
    tier: 'Burstable'
  }
  properties: {
    version: version
    administratorLogin: administratorLogin
    administratorLoginPassword: administratorPassword
    authConfig: {
      activeDirectoryAuth: 'Disabled'
      passwordAuth: 'Enabled'
    }
    storage: {
      storageSizeGB: storageGb
      // Doubling the disk doubles its price in one step: growth is a decision, not an accident.
      autoGrow: 'Disabled'
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: { mode: 'Disabled' }
    network: { publicNetworkAccess: 'Enabled' }
  }
}

// The start and end address 0.0.0.0 is the documented way to admit connections from inside Azure (any tenant), and nothing else.
resource allowAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2025-08-01' = {
  parent: server
  name: 'AllowAllAzureServicesAndResourcesWithinAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

// The catalogue migrations create these three extensions; a managed server refuses any that is not on this list.
resource extensions 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2025-08-01' = {
  parent: server
  name: 'azure.extensions'
  dependsOn: [allowAzure]
  properties: {
    value: 'PG_TRGM,UNACCENT,UUID-OSSP'
    source: 'user-override'
  }
}

resource appDatabase 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2025-08-01' = {
  parent: server
  name: 'sonstellation'
  dependsOn: [extensions]
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

// The database "keycloak" and its role are made by the job job-son-dbinit, as infra/postgres/init/01-keycloak-db.sh does locally:
// the role must exist before a database can be owned by it.

output fqdn string = server.properties.fullyQualifiedDomainName
output databaseName string = appDatabase.name
