targetScope = 'resourceGroup'

@description('Environment name used in resource names, e.g. prod or staging.')
@maxLength(10)
param environmentName string = 'prod'

@description('Azure region for all resources except Static Web Apps.')
param location string = resourceGroup().location

@description('Static Web Apps region (westeurope, centralus, eastus2, westus2 or eastasia).')
param staticWebAppLocation string = 'westeurope'

@description('Container image of the API. The default public sample image allows the first deployment before CI has pushed a real image.')
param apiImage string = 'mcr.microsoft.com/k8se/quickstart:latest'

@description('Container image of the PDF renderer. Empty (the default) deploys no renderer until CI pushes one.')
param pdfRendererImage string = ''

@description('Registry user for a private API image (e.g. the GitHub account for GHCR).')
param registryUsername string = ''

@secure()
@description('Registry token for a private API image (a GitHub token with read:packages for GHCR).')
param registryPassword string = ''

@secure()
@description('Gemini API key of an AI Studio project without billing (free tier). Empty: the AI features answer "not configured".')
param geminiApiKey string = ''

@description('Display name of the Microsoft Entra principal that administers the SQL server.')
param sqlAdminLogin string

@description('Object ID of the Microsoft Entra principal that administers the SQL server.')
param sqlAdminObjectId string

@allowed(['User', 'Group', 'Application'])
param sqlAdminPrincipalType string = 'User'

@description('Token issuer authority of the Microsoft Entra External ID tenant.')
param authAuthority string = ''

@description('Audience of the API app registration.')
param authAudience string = 'api://jmac'

@description('Monthly cost budget in USD for the resource group; 0 disables the budget.')
param monthlyBudgetUsd int = 5

@description('E-mail address notified when the budget threshold is reached.')
param budgetContactEmail string = ''

@description('First day of the budget period (yyyy-MM-01, current or future month). Set once; leave empty to skip the budget.')
param budgetStartDate string = ''

var namePrefix = 'jmac-${environmentName}'
var compactPrefix = replace(namePrefix, '-', '')
var tags = {
  application: 'justmakeawsomecv'
  environment: environmentName
}

resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${namePrefix}-api'
  location: location
  tags: tags
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: {
    location: location
    namePrefix: namePrefix
    tags: tags
  }
}

module sql 'modules/sql.bicep' = {
  name: 'sql'
  params: {
    location: location
    namePrefix: namePrefix
    tags: tags
    adminLogin: sqlAdminLogin
    adminObjectId: sqlAdminObjectId
    adminPrincipalType: sqlAdminPrincipalType
  }
}

module storage 'modules/storage.bicep' = {
  name: 'storage'
  params: {
    location: location
    compactPrefix: compactPrefix
    tags: tags
    apiPrincipalId: apiIdentity.properties.principalId
    corsOrigins: [web.outputs.url]
  }
}

module web 'modules/staticWebApp.bicep' = {
  name: 'web'
  params: {
    location: staticWebAppLocation
    namePrefix: namePrefix
    tags: tags
  }
}

module api 'modules/api.bicep' = {
  name: 'api'
  params: {
    location: location
    namePrefix: namePrefix
    tags: tags
    workspaceName: monitoring.outputs.workspaceName
    appInsightsConnectionString: monitoring.outputs.appInsightsConnectionString
    image: apiImage
    pdfRendererImage: pdfRendererImage
    registryUsername: registryUsername
    registryPassword: registryPassword
    geminiApiKey: geminiApiKey
    sqlServerFqdn: sql.outputs.serverFqdn
    databaseName: sql.outputs.databaseName
    blobEndpoint: storage.outputs.blobEndpoint
    authAuthority: authAuthority
    authAudience: authAudience
    allowedOrigins: [web.outputs.url]
    identityId: apiIdentity.id
    identityClientId: apiIdentity.properties.clientId
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = if (monthlyBudgetUsd > 0 && !empty(budgetContactEmail) && !empty(budgetStartDate)) {
  name: 'budget-${namePrefix}'
  properties: {
    category: 'Cost'
    amount: monthlyBudgetUsd
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: budgetStartDate
    }
    notifications: {
      actual80: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: [budgetContactEmail]
      }
      forecast100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: [budgetContactEmail]
      }
    }
  }
}

output apiUrl string = api.outputs.apiUrl
output apiName string = api.outputs.apiName
output apiIdentityName string = apiIdentity.name
output webUrl string = web.outputs.url
output staticWebAppName string = web.outputs.name
output sqlServerName string = sql.outputs.serverName
output sqlServerFqdn string = sql.outputs.serverFqdn
output sqlDatabaseName string = sql.outputs.databaseName
output storageAccountName string = storage.outputs.accountName
