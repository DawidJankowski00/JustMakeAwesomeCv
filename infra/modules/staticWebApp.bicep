@description('Static Web Apps region (the service is available only in selected regions).')
param location string

@description('Resource name prefix, e.g. jmac-prod.')
param namePrefix string

param tags object = {}

resource site 'Microsoft.Web/staticSites@2023-12-01' = {
  name: 'swa-${namePrefix}'
  location: location
  tags: tags
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {
    stagingEnvironmentPolicy: 'Enabled'
    allowConfigFileUpdates: true
  }
}

output name string = site.name
output url string = 'https://${site.properties.defaultHostname}'
