// Key Vault for infrastructure secrets (ADR 0009 §2): RBAC only, purge protection, no public secrets in templates.
// Apps reach it with a managed identity; external-service credentials stay in the app's own encrypted store (ADR 0009 §3).
param name string
param location string
param tags object
param logAnalyticsWorkspaceId string
param keyVaultAdminsGroupId string

resource vault 'Microsoft.KeyVault/vaults@2026-02-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    publicNetworkAccess: 'Enabled' // tightened to private endpoints with the hosting decision (D-02)
    networkAcls: { bypass: 'AzureServices', defaultAction: 'Allow' }
  }
}

// Key Vault Secrets Officer (built-in role).
var secretsOfficerRoleId = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource secretsAdmin 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(keyVaultAdminsGroupId)) {
  name: guid(vault.id, keyVaultAdminsGroupId, secretsOfficerRoleId)
  scope: vault
  properties: {
    principalId: keyVaultAdminsGroupId
    principalType: 'Group'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsOfficerRoleId)
  }
}

// categoryGroup needs the preview API; the only newer GA version (2016-09-01) predates it.
#disable-next-line use-recent-api-versions
resource diagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: vault
  properties: {
    workspaceId: logAnalyticsWorkspaceId
    logs: [{ categoryGroup: 'audit', enabled: true }]
    metrics: [{ category: 'AllMetrics', enabled: true }]
  }
}

output vaultUri string = vault.properties.vaultUri
output vaultName string = vault.name
