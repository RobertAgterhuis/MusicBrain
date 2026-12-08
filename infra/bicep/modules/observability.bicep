// Log Analytics workspace: the cloud counterpart of the local LGTM stack (ADR 0015). Container Apps sends its console and system logs
// here. The daily cap keeps ingestion inside the 5 GB a month that is free (docs/azurecosts): 0.15 GB x 31 days = 4.65 GB.
param name string
param location string
param tags object

@minValue(30)
param retentionInDays int = 30

@description('Daily ingestion cap in GB as text (Bicep has no decimals). When it is reached, logs of that day are dropped, not billed.')
param dailyQuotaGb string = '0.15'

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-02-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: retentionInDays
    features: { enableLogAccessUsingOnlyResourcePermissions: true }
    workspaceCapping: { dailyQuotaGb: json(dailyQuotaGb) }
  }
}

output workspaceId string = workspace.id
output workspaceName string = workspace.name
