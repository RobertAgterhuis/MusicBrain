// One user-assigned identity for the container apps and jobs. Its only right: read secret values of this Key Vault
// (Key Vault Secrets User). It cannot list, write or delete secrets and has no right on any other resource.
param name string
param location string
param tags object
param keyVaultName string

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: name
  location: location
  tags: tags
}

resource vault 'Microsoft.KeyVault/vaults@2026-02-01' existing = {
  name: keyVaultName
}

// Key Vault Secrets User (built-in role).
var readValuesRoleId = '4633458b-17de-408a-b874-0445c86b69e6'

resource secretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, readValuesRoleId)
  scope: vault
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', readValuesRoleId)
  }
}

output id string = identity.id
