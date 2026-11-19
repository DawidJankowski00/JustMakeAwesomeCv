@description('Azure region.')
param location string

@description('Resource name prefix, e.g. jmac-prod.')
param namePrefix string

param tags object = {}

@description('Display name of the Microsoft Entra principal that administers the SQL server.')
param adminLogin string

@description('Object ID of the Microsoft Entra principal that administers the SQL server.')
param adminObjectId string

@allowed(['User', 'Group', 'Application'])
param adminPrincipalType string = 'User'

param databaseName string = 'jmacdb'

resource server 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'sql-${namePrefix}-${uniqueString(resourceGroup().id)}'
  location: location
  tags: tags
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: adminLogin
      sid: adminObjectId
      principalType: adminPrincipalType
      tenantId: tenant().tenantId
    }
  }
}

// Allows other Azure services (Container Apps) to connect. No public client IPs are opened.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: server
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

// Azure SQL Database free offer: 100,000 vCore-seconds and 32 GB per month. When the monthly
// allowance is used up the database pauses until the next month instead of generating charges.
resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: server
  name: databaseName
  location: location
  tags: tags
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
  properties: {
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
    autoPauseDelay: 60
    minCapacity: json('0.5')
    maxSizeBytes: 34359738368
    zoneRedundant: false
    requestedBackupStorageRedundancy: 'Local'
  }
}

output serverName string = server.name
output serverFqdn string = server.properties.fullyQualifiedDomainName
output databaseName string = database.name
