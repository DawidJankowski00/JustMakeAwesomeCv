@description('Azure region.')
param location string

@description('Resource name prefix, e.g. jmac-prod.')
param namePrefix string

param tags object = {}

@description('Log Analytics workspace name used by the Container Apps environment.')
param workspaceName string

@secure()
param appInsightsConnectionString string

@description('Container image of the API, e.g. ghcr.io/owner/jmac-api:sha.')
param image string

@description('Registry user for a private image registry (empty for a public image).')
param registryUsername string = ''

@secure()
@description('Registry password or token for a private image registry (empty for a public image).')
param registryPassword string = ''

@secure()
@description('Gemini API key (free tier); empty leaves the AI features "not configured".')
param geminiApiKey string = ''

param sqlServerFqdn string
param databaseName string
param blobEndpoint string

@description('Token issuer authority (Microsoft Entra External ID).')
param authAuthority string

@description('Audience (application ID URI or client ID) of the API registration.')
param authAudience string

@description('Origins allowed by CORS, e.g. the Static Web Apps URL.')
param allowedOrigins array = []

@description('Container image of the PDF renderer, e.g. ghcr.io/owner/jmac-pdf-renderer:sha. Empty: no renderer, server PDFs answer "unavailable".')
param pdfRendererImage string = ''

@description('Resource ID of the user-assigned managed identity used by the API.')
param identityId string

@description('Client ID of the user-assigned managed identity used by the API.')
param identityClientId string

var useRegistry = !empty(registryUsername) && !empty(registryPassword)
var deployRenderer = !empty(pdfRendererImage)
// Internal ingress: reachable only from apps of the same environment, under this name.
var rendererName = 'ca-${namePrefix}-pdf'

// The same origins for the app's own CORS policy (Cors:AllowedOrigins).
var corsEnv = [for (origin, i) in allowedOrigins: { name: 'Cors__AllowedOrigins__${i}', value: origin }]
var registryServer = split(image, '/')[0]

// The placeholder image used before CI pushes the API listens on port 80 and has no health endpoints.
var isPlaceholderImage = startsWith(image, 'mcr.microsoft.com/k8se/quickstart')
var targetPort = isPlaceholderImage ? 80 : 8080
var probes = isPlaceholderImage
  ? []
  : [
      {
        type: 'Liveness'
        httpGet: {
          path: '/health/live'
          port: targetPort
        }
        periodSeconds: 30
      }
      {
        type: 'Readiness'
        httpGet: {
          path: '/health/ready'
          port: targetPort
        }
        periodSeconds: 10
      }
    ]

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: workspaceName
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'cae-${namePrefix}'
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: workspace.properties.customerId
        sharedKey: workspace.listKeys().primarySharedKey
      }
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

resource api 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-${namePrefix}-api'
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: targetPort
        transport: 'auto'
        allowInsecure: false
        corsPolicy: empty(allowedOrigins)
          ? null
          : {
              allowedOrigins: allowedOrigins
              allowedMethods: ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'OPTIONS']
              allowedHeaders: ['*']
              exposeHeaders: ['ETag', 'Location', 'Retry-After']
              maxAge: 600
            }
      }
      registries: useRegistry
        ? [
            {
              server: registryServer
              username: registryUsername
              passwordSecretRef: 'registry-password'
            }
          ]
        : []
      secrets: concat(
        [
          {
            name: 'appinsights-connection-string'
            value: appInsightsConnectionString
          }
        ],
        useRegistry
          ? [
              {
                name: 'registry-password'
                value: registryPassword
              }
            ]
          : [],
        empty(geminiApiKey)
          ? []
          : [
              {
                name: 'gemini-api-key'
                value: geminiApiKey
              }
            ]
      )
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: concat([
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'AZURE_CLIENT_ID', value: identityClientId }
            {
              name: 'ConnectionStrings__jmacdb'
              value: 'Server=tcp:${sqlServerFqdn},1433;Database=${databaseName};Authentication=Active Directory Managed Identity;User Id=${identityClientId};Encrypt=True;Connect Timeout=60;'
            }
            { name: 'ConnectionStrings__blobs', value: blobEndpoint }
            { name: 'Auth__Authority', value: authAuthority }
            { name: 'Auth__Audience', value: authAudience }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', secretRef: 'appinsights-connection-string' }
          ], corsEnv, empty(geminiApiKey) ? [] : [
            { name: 'Ai__Gemini__ApiKey', secretRef: 'gemini-api-key' }
          ], deployRenderer ? [
            { name: 'PdfRenderer__BaseUrl', value: 'https://${rendererName}.internal.${environment.properties.defaultDomain}' }
          ] : [])
          probes: probes
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '50'
              }
            }
          }
        ]
      }
    }
  }
}

// Headless Chromium printing CVs to PDF for the API. No public ingress; it scales to zero between uses.
resource pdfRenderer 'Microsoft.App/containerApps@2024-03-01' = if (deployRenderer) {
  name: rendererName
  location: location
  tags: tags
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: useRegistry
        ? [
            {
              server: split(pdfRendererImage, '/')[0]
              username: registryUsername
              passwordSecretRef: 'registry-password'
            }
          ]
        : []
      secrets: concat(
        [
          {
            name: 'appinsights-connection-string'
            value: appInsightsConnectionString
          }
        ],
        useRegistry
          ? [
              {
                name: 'registry-password'
                value: registryPassword
              }
            ]
          : []
      )
    }
    template: {
      containers: [
        {
          name: 'pdf-renderer'
          image: pdfRendererImage
          // Chromium needs more memory than the API.
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', secretRef: 'appinsights-connection-string' }
            // One document at a time within 1 GiB (photos are embedded as data URLs).
            { name: 'Renderer__MaxConcurrency', value: '1' }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/health/live'
                port: 8080
              }
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health/ready'
                port: 8080
              }
              periodSeconds: 10
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '4'
              }
            }
          }
        ]
      }
    }
  }
}

output apiName string = api.name
output apiUrl string = 'https://${api.properties.configuration.ingress.fqdn}'
