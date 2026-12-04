// Sonstellation — IaC skeleton (Phase 0). NOT deployed: hosting is decided at the Phase 1 gate (D-02).
// Contains only what every hosting option needs: observability workspace and a Key Vault (ADR 0009, ADR 0015).
// Idempotent and declarative; deploy with `az deployment group create -g <rg> -f main.bicep -p main.bicepparam`
// only after explicit confirmation (tenant-changing action).
targetScope = 'resourceGroup'

@description('Short environment name, e.g. dev, prd.')
@allowed(['dev', 'tst', 'prd'])
param environmentName string

@description('Azure region; defaults to the resource group region.')
param location string = resourceGroup().location

@description('Object id of the Entra group that administers secrets (RBAC: Key Vault Secrets Officer). Empty = no assignment.')
param keyVaultAdminsGroupId string = ''

var suffix = uniqueString(resourceGroup().id, environmentName)
var tags = {
  product: 'sonstellation'
  environment: environmentName
  managedBy: 'bicep'
}

module observability 'modules/observability.bicep' = {
  name: 'observability'
  params: {
    name: 'log-sonstellation-${environmentName}-${suffix}'
    location: location
    tags: tags
  }
}

module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault'
  params: {
    name: take('kv-son-${environmentName}-${suffix}', 24)
    location: location
    tags: tags
    logAnalyticsWorkspaceId: observability.outputs.workspaceId
    keyVaultAdminsGroupId: keyVaultAdminsGroupId
  }
}

output keyVaultUri string = keyVault.outputs.vaultUri
output logAnalyticsWorkspaceId string = observability.outputs.workspaceId
