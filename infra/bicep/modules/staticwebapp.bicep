// The "waking up" front page (hosting/wake): Azure Static Web Apps, Free plan — no charge, no SLA, 100 GB of bandwidth a month,
// two custom domains. No repository link: the owner uploads the folder with a deployment token (README.md).
param name string
param location string
param tags object

resource site 'Microsoft.Web/staticSites@2025-03-01' = {
  name: name
  location: location
  tags: tags
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {
    allowConfigFileUpdates: true
    stagingEnvironmentPolicy: 'Disabled'
  }
}

output defaultHostName string = site.properties.defaultHostname
