// Storage account with two file shares for the Container Apps environment:
//   data    — the worker's download and extraction folder (ADR 0018). A replica's own disk is at most 8 GiB; one import needs more.
//   secrets — holds data-protection.pfx, mounted read-only (the apps load the certificate from a file path only).
// Pay-as-you-go shares are billed on what is stored, not on the quota.
param name string
param location string
param tags object

@description('Quota of the data share in GiB: MusicBrainz and Discogs archives plus one extraction.')
param dataShareQuotaGb int = 64

resource account 'Microsoft.Storage/storageAccounts@2025-06-01' = {
  name: name
  location: location
  tags: tags
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    allowCrossTenantReplication: false
    // Container Apps mounts an SMB share with the account key (identity-based mounts are a preview).
    allowSharedKeyAccess: true
    publicNetworkAccess: 'Enabled'
  }
}

resource files 'Microsoft.Storage/storageAccounts/fileServices@2025-06-01' = {
  parent: account
  name: 'default'
  properties: {
    shareDeleteRetentionPolicy: { enabled: true, days: 7 }
  }
}

resource dataShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = {
  parent: files
  name: 'data'
  properties: {
    shareQuota: dataShareQuotaGb
    accessTier: 'Hot'
  }
}

resource secretsShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = {
  parent: files
  name: 'secrets'
  properties: {
    shareQuota: 1
    accessTier: 'Hot'
  }
}

output accountName string = account.name
output dataShareName string = dataShare.name
output certificateShareName string = secretsShare.name
