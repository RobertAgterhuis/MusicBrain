// Writes the infrastructure secrets into Key Vault (ADR 0009 §2). Values arrive as one secure object and never leave this module.
param keyVaultName string
param tags object

@description('Secret name to value.')
@secure()
param values object

resource vault 'Microsoft.KeyVault/vaults@2026-02-01' existing = {
  name: keyVaultName
}

resource secret 'Microsoft.KeyVault/vaults/secrets@2026-02-01' = [
  for item in items(values): {
    parent: vault
    name: item.key
    tags: tags
    properties: {
      value: item.value
      contentType: 'text/plain'
    }
  }
]
