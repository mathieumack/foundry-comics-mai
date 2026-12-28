// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
// 
// This solution is provided for testing, learning, and evaluation purposes only.
// It is not intended for production use. Microsoft provides no support or guarantees.
// Use at your own risk.
targetScope = 'resourceGroup'

@minLength(1)
@maxLength(64)
@description('Name of the environment')
param environmentName string

@minLength(1)
@description('Primary location for all resources')
param location string

@description('Deploy the Foundry BYO connections and Agents capability host. These resources are immutable once created: after the first successful deployment the connections become owned by the capability host and can no longer be modified through the connections API. Set to false (via azd env set DEPLOY_FOUNDRY_CAPABILITY_HOST false) on subsequent re-provisions to avoid the "Connection is in use by the workspace capability host" error.')
param deployFoundryCapabilityHost bool = true

@description('Existing authentication application client ID. When nonempty, skip all Microsoft Graph application and redirect URI management.')
param existingEntraClientId string = ''

@description('API identifier URI exposed by the existing authentication application. When empty, use api://comics-<environmentName>. The application must expose access_as_user.')
param existingEntraApiAudience string = ''

@description('Container image for the API workload')
param apiContainerImage string

@description('Container image for the board generation job')
param generationJobContainerImage string

@description('Container image for the book plan generation job')
param bookPlanGenerationJobContainerImage string

@description('Container image for the comic preparation job')
param comicPreparationJobContainerImage string

@minValue(1)
@maxValue(16)
@description('Maximum number of image provider requests per board or book batch')
param imageGenerationMaxParallelism int = 3

@minValue(1)
@maxValue(10)
@description('Maximum concurrent executions for each generation job')
param generationJobMaxExecutions int = 3

@description('Enable dictation only when the primary region supports MAI-Transcribe.')
param speechDictationRequested bool = true

@allowed([
  'MAI-Transcribe-2.5'
  'MAI-Transcribe-2'
])
@description('Speech fast-transcription model selected per request; not a model deployment.')
param speechDictationModel string = 'MAI-Transcribe-2.5'

@allowed([
  '2025-10-15'
])
@description('Speech fast-transcription REST API version.')
param speechDictationApiVersion string = '2025-10-15'

@description('Enable on-demand narration only when the primary region supports MAI-Voice.')
param speechNarrationRequested bool = true

@allowed([
  'MAI-Voice-2.1-Flash'
  'MAI-Voice-2.1'
])
@description('Speech narration model selected by the configured voice suffix; not a model deployment.')
param speechNarrationModel string = 'MAI-Voice-2.1-Flash'

@description('Enable the experimental comic Studio by default. Set false to use classic editors only; book and classic editors remain available.')
param assistantStudioEnabled bool = true

// Generate unique suffix based on resource group
var suffix = substring(uniqueString(resourceGroup().id, environmentName), 0, 3)

var abbrs = loadJsonContent('abbreviations.json')
var normalizedLocation = toLower(replace(location, ' ', ''))
var maiTranscribeRegions = [
  'centralindia'
  'centralus'
  'eastus'
  'northeurope'
  'southeastasia'
  'swedencentral'
  'westeurope'
  'westus'
  'westus2'
]
var speechDictationEnabled = speechDictationRequested && contains(maiTranscribeRegions, normalizedLocation)
var maiVoiceRegions = [
  'francecentral'
  'eastasia'
  'southeastasia'
  'eastus'
  'canadacentral'
  'eastus2'
  'westus'
  'westeurope'
  'northeurope'
  'westus2'
  'westus3'
  'centralindia'
  'swedencentral'
  'japaneast'
]
var speechNarrationEnabled = speechNarrationRequested && contains(maiVoiceRegions, normalizedLocation)
var locationAbbreviation = abbrs.locationAbbreviations[normalizedLocation]
var regionalSuffix = '${locationAbbreviation}-${suffix}'
var compactRegionalSuffix = '${locationAbbreviation}${suffix}'
var staticWebAppLocation = 'westeurope'
var staticWebAppLocationAbbreviation = abbrs.locationAbbreviations[staticWebAppLocation]

var tags = {
  'azd-env-name': environmentName
  workload: 'foundry-iq-agent'
}

var apiTags = union(tags, {
  workload: 'comics'
})

var webTags = union(apiTags, {
  'azd-service-name': 'web'
})

var entraApiDisplayName = 'Comics API (${environmentName})'
var manageEntraApplication = empty(existingEntraClientId)
var entraApiAudience = !manageEntraApplication && !empty(existingEntraApiAudience)
  ? existingEntraApiAudience
  : 'api://comics-${environmentName}'
var entraClientId = manageEntraApplication ? entraApiRegistration!.outputs.clientId : existingEntraClientId
var entraApiScope = '${entraApiAudience}/access_as_user'
var generationJobsQueueName = 'generation-jobs'
var bookPlanJobsQueueName = 'book-plan-jobs'
var comicPreparationQueueName = 'comic-preparation-jobs'
var panelGenerationStartedQueueName = 'panel-generation-started'
var panelGenerationCompletedQueueName = 'panel-generation-completed'

//=============================================================================
// MONITORING
//=============================================================================

module logAnalytics 'modules/monitoring/log-analytics.bicep' = {
  name: 'log-analytics'
  params: {
    name: '${abbrs.logAnalyticsWorkspace}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
  }
}

module appInsights 'modules/monitoring/application-insights.bicep' = {
  name: 'app-insights'
  params: {
    name: '${abbrs.applicationInsights}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
    workspaceResourceId: logAnalytics.outputs.id
  }
}

module operationsWorkbook 'modules/monitoring/workbook.bicep' = {
  name: 'operations-workbook'
  params: {
    name: 'comics-operations-${environmentName}'
    displayName: 'Comics operations (${environmentName})'
    location: location
    tags: tags
    applicationInsightsResourceId: appInsights.outputs.id
  }
}

// =============================================================================
// SECURITY & IDENTITY
// =============================================================================

module managedIdentity 'modules/security/managed-identity.bicep' = {
  name: 'managed-identity'
  params: {
    name: '${abbrs.managedIdentity}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
  }
}

// =============================================================================
// REAL-TIME MESSAGING
// =============================================================================

module signalR 'modules/signalr.bicep' = {
  name: 'signalr'
  params: {
    name: take('${abbrs.signalR}${environmentName}-${regionalSuffix}', 63)
    location: location
    tags: apiTags
  }
}

// =============================================================================
// VNET & PRIVATE DNS ZONES
// Must be deployed before any services that use private endpoints.
// =============================================================================

module vnet 'modules/network/virtual-network.bicep' = {
  name: 'virtual-network'
  params: {
    name: '${abbrs.virtualNetwork}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
  }
}

module privateDnsZones 'modules/network/private-dns-zones.bicep' = {
  name: 'private-dns-zones'
  params: {
    tags: tags
    virtualNetworkId: vnet.outputs.id
  }
}

//=============================================================================
// STORAGE
// Public access enabled — demo configuration.
//=============================================================================

module storage 'modules/storage/storage-account.bicep' = {
  name: 'storage-account'
  params: {
    name: '${abbrs.storageAccountName}${environmentName}${compactRegionalSuffix}'
    location: location
    tags: tags
    sku: 'Standard_LRS'
    allowPublicAccess: false
    enablePrivateEndpoint: true
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    blobPrivateDnsZoneId: privateDnsZones.outputs.blobZoneId
    tablePrivateDnsZoneId: privateDnsZones.outputs.tableZoneId
    filePrivateDnsZoneId: privateDnsZones.outputs.fileZoneId
    containers: [
      'documents'
      'aisindexer'
      'generations'
      'references'
    ]
    queues: []
    fileShares: []
    principalId: ''
    principalType: 'ServicePrincipal'
  }
}

//=============================================================================
// MESSAGING
//=============================================================================

module serviceBus 'modules/messaging/service-bus.bicep' = {
  name: 'service-bus'
  params: {
    name: take('sbns-${environmentName}-${regionalSuffix}', 50)
    location: location
    tags: apiTags
    queueNames: [
      generationJobsQueueName
      bookPlanJobsQueueName
      comicPreparationQueueName
      panelGenerationStartedQueueName
      panelGenerationCompletedQueueName
    ]
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    privateDnsZoneId: privateDnsZones.outputs.serviceBusZoneId
  }
}

//=============================================================================
// AI SERVICES
// Public access enabled — demo configuration.
//=============================================================================

module aiSearch 'modules/cognitives/aisearch.bicep' = {
  name: 'ai-search'
  params: {
    name: '${abbrs.aiSearch}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
    sku: 'standard'
    publicNetworkAccess: 'Disabled'
    logAnalyticsWorkspaceId: logAnalytics.outputs.id
    enablePrivateEndpoint: true
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    privateDnsZoneId: privateDnsZones.outputs.searchZoneId
  }
}

// =============================================================================
// DATABASE
// Cosmos DB stores project, generation, and reference metadata.
// =============================================================================

module cosmosDb 'modules/database/cosmosdb.bicep' = {
  name: 'cosmosdb'
  params: {
    name: '${abbrs.cosmosDbAccount}${environmentName}-${compactRegionalSuffix}'
    location: location
    tags: apiTags
    containerNames: [
      'documents'
      'projects'
      'references'
    ]
    partitionKeyPath: '/ownerId'
    publicNetworkAccess: 'Disabled'
    enablePrivateEndpoint: true
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    privateDnsZoneId: privateDnsZones.outputs.cosmosDbZoneId
    managedIdentityPrincipalId: managedIdentity.outputs.principalId
  }
}

// =============================================================================
// FOUNDRY
// Public network access enabled (required for Foundry control plane & agent hosting).
// =============================================================================

module foundry 'modules/foundry/foundry.bicep' = {
  name: 'foundry'
  params: {
    name: '${abbrs.cognitiveServices}foundry-${environmentName}-${locationAbbreviation}-01-${suffix}'
    projectName: 'foundry-iq-project'
    location: location
    tags: tags
    publicNetworkAccess: 'Disabled'
    cosmosDBName: cosmosDb.outputs.cosmosDbAccountName
    azureStorageName: storage.outputs.name
    aiSearchName: aiSearch.outputs.searchServiceName
    deployConnections: deployFoundryCapabilityHost
    enablePrivateEndpoint: true
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    cognitiveServicesPrivateDnsZoneId: privateDnsZones.outputs.cognitiveServicesZoneId
    openaiPrivateDnsZoneId: privateDnsZones.outputs.openaiZoneId
    aiServicesPrivateDnsZoneId: privateDnsZones.outputs.aiServicesZoneId
  }
}

// Ordering is strict: pre-caphost roles → capability host → post-caphost roles.
// =============================================================================

module foundryProjectPreCapHostRoles 'modules/foundry/foundry-project-precaphost-roles.bicep' = {
  name: 'foundry-project-precaphost-roles'
  params: {
    cosmosDBName: cosmosDb.outputs.cosmosDbAccountName
    projectPrincipalId: foundry.outputs.foundryProjectPrincipalId
  }
}

module foundryCapabilityHost 'modules/foundry/foundry-capability-host.bicep' = {
  name: 'foundry-capability-host'
  params: {
    accountName: foundry.outputs.foundryName
    projectName: foundry.outputs.foundryProjectName
    cosmosDBConnection: foundry.outputs.cosmosDBConnection
    azureStorageConnection: foundry.outputs.azureStorageConnection
    aiSearchConnection: foundry.outputs.aiSearchConnection
    projectCapHost: 'caphostproj'
    deployCapabilityHost: deployFoundryCapabilityHost
  }
  dependsOn: [
    foundryProjectPreCapHostRoles
    roleAssignments
  ]
}

module formatProjectWorkspaceId 'modules/foundry/format-project-workspace-id.bicep' = {
  name: 'foundry-format-project-workspace-id'
  params: {
    projectWorkspaceId: foundry.outputs.foundryProjectWorkspaceId
  }
}

module foundryProjectPostCapHostRoles 'modules/foundry/foundry-project-postcaphost-roles.bicep' = {
  name: 'foundry-project-postcaphost-roles'
  params: {
    azureStorageName: storage.outputs.name
    cosmosDBName: cosmosDb.outputs.cosmosDbAccountName
    projectPrincipalId: foundry.outputs.foundryProjectPrincipalId
    projectWorkspaceId: formatProjectWorkspaceId.outputs.projectWorkspaceIdGuid
  }
  dependsOn: [
    foundryCapabilityHost
  ]
}

// =============================================================================
// FOUNDRY PROJECT CONNECTIONS
// =============================================================================

module foundryProjectConnections 'modules/foundry/foundry-project-connections.bicep' = {
  name: 'foundry-project-connections'
  params: {
    foundryAccountName: foundry.outputs.foundryName
    projectName: foundry.outputs.foundryProjectName
    applicationInsightsResourceId: appInsights.outputs.id
    applicationInsightsName: appInsights.outputs.name
    applicationInsightsConnectionString: appInsights.outputs.connectionString
  }
}

// =============================================================================
// CONTAINER REGISTRY — hosts the Shared Web APIs container image built by azd.
// Public access enabled — demo configuration.
// =============================================================================

module containerRegistry 'modules/hosting/container-registry.bicep' = {
  name: 'container-registry'
  params: {
    name: '${abbrs.containerRegistry}${locationAbbreviation}${uniqueString(resourceGroup().id, environmentName, normalizedLocation)}'
    location: location
    tags: tags
    sku: 'Premium'
    publicNetworkAccess: 'Enabled'
    enablePrivateEndpoint: true
    privateEndpointSubnetId: vnet.outputs.privateEndpointsSubnetId
    privateDnsZoneId: privateDnsZones.outputs.acrZoneId
  }
}


// =============================================================================
// CONTAINER APP ENVIRONMENT (public/external)
// Single Container Apps environment for all workloads (jobs + MCP server).
// Uses an external load balancer so apps are reachable via a public domain name
// (containerAppEnv.outputs.defaultDomain), while still being VNet-integrated so
// they can privately reach Foundry, Cosmos DB, Storage and AI Search.
// =============================================================================

module containerAppEnv 'modules/hosting/container-app-environment.bicep' = {
  name: 'container-app-env'
  params: {
    name: '${abbrs.containerAppEnvironment}${environmentName}-${regionalSuffix}'
    location: location
    tags: tags
    logAnalyticsWorkspaceId: logAnalytics.outputs.id
    enableVNetIntegration: true
    infrastructureSubnetId: vnet.outputs.containerSubnetId
    internalLoadBalancerEnabled: false
  }
  dependsOn: [
    roleAssignments
  ]
}

module entraApiRegistration 'modules/security/entra-api-registration.bicep' = if (manageEntraApplication) {
  name: 'comics-entra-api'
  params: {
    displayName: entraApiDisplayName
    identifierUri: entraApiAudience
    spaRedirectUris: [
      'http://localhost:5173'
      'http://localhost:5173/authentication/login-callback'
      'https://localhost:7148/authentication/login-callback'
    ]
  }
}

module staticWebApp 'br/public:avm/res/web/static-site:0.9.5' = {
  name: 'comics-web'
  params: {
    name: take('${abbrs.staticWebApp}${environmentName}-${staticWebAppLocationAbbreviation}-${suffix}', 40)
    location: staticWebAppLocation
    sku: 'Free'
    provider: 'None'
    publicNetworkAccess: 'Enabled'
    stagingEnvironmentPolicy: 'Disabled'
    tags: webTags
    enableTelemetry: false
  }
}

module entraApiRegistrationUpdate 'modules/security/entra-api-registration-update.bicep' = if (manageEntraApplication) {
  name: 'comics-entra-api-update'
  params: {
    displayName: entraApiDisplayName
    uniqueName: entraApiRegistration!.outputs.uniqueName
    identifierUri: entraApiAudience
    clientId: entraClientId
    spaRedirectUris: [
      'https://${staticWebApp.outputs.defaultHostname}'
      'https://${staticWebApp.outputs.defaultHostname}/authentication/login-callback'
      'http://localhost:5173'
      'http://localhost:5173/authentication/login-callback'
      'https://localhost:7148/authentication/login-callback'
    ]
  }
}

module apiContainerApp 'modules/hosting/container-app.bicep' = {
  name: 'comics-api'
  params: {
    name: '${abbrs.containerApp}api-${environmentName}-${regionalSuffix}'
    location: location
    tags: apiTags
    environmentId: containerAppEnv.outputs.id
    managedIdentityId: managedIdentity.outputs.id
    containerRegistryServer: containerRegistry.outputs.loginServer
    managedIdentityClientId: managedIdentity.outputs.clientId
    containerImage: apiContainerImage
    targetPort: 8080
    externalIngress: true
    //allowedOrigins: [
    //  'https://${staticWebApp.outputs.defaultHostname}'
    //]
    appInsightsConnectionString: appInsights.outputs.connectionString
    cosmosDbEndpoint: cosmosDb.outputs.cosmosDbEndpoint
    cosmosDbDatabaseName: cosmosDb.outputs.databaseName
    storageAccountBlobEndpoint: storage.outputs.blobEndpoint
    serviceBusFullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    jobsQueueName: generationJobsQueueName
    bookPlanJobsQueueName: bookPlanJobsQueueName
    comicPreparationQueueName: comicPreparationQueueName
    azureFoundryEndpoint: foundry.outputs.foundryEndpoint
    speechEndpoint: foundry.outputs.foundryEndpoint
    speechDictationEnabled: speechDictationEnabled
    speechDictationModel: speechDictationModel
    speechDictationApiVersion: speechDictationApiVersion
    speechNarrationEnabled: speechNarrationEnabled
    speechNarrationModel: speechNarrationModel
    assistantStudioEnabled: assistantStudioEnabled
    foundryImageDeploymentName: foundry.outputs.imageDeploymentName
    maxParallelImages: imageGenerationMaxParallelism
    azureAISearchEndpoint: aiSearch.outputs.searchServiceEndpoint
    azureContentUnderstandingEndpoint: 'https://${foundry.outputs.foundryName}.services.ai.azure.com'
    signalREndpoint: signalR.outputs.endpoint
    minReplicas: 0
    maxReplicas: 3
    serviceName: 'api'
    backendAppRegistrationClientId: entraClientId
    //backendAppRegistrationAudience: entraApiRegistration.outputs.audience
  }
  dependsOn: [
    roleAssignments
  ]
}

module boardGenerationJob 'modules/hosting/container-app-job.bicep' = {
  name: 'comics-generation-job'
  params: {
    name: '${abbrs.containerApp}generation-${environmentName}-${regionalSuffix}'
    location: location
    tags: apiTags
    environmentId: containerAppEnv.outputs.id
    managedIdentityId: managedIdentity.outputs.id
    managedIdentityClientId: managedIdentity.outputs.clientId
    containerRegistryServer: containerRegistry.outputs.loginServer
    containerImage: generationJobContainerImage
    appInsightsConnectionString: appInsights.outputs.connectionString
    cosmosDbEndpoint: cosmosDb.outputs.cosmosDbEndpoint
    cosmosDbDatabaseName: cosmosDb.outputs.databaseName
    storageBlobEndpoint: storage.outputs.blobEndpoint
    serviceBusNamespace: serviceBus.outputs.name
    serviceBusFullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    jobsQueueName: generationJobsQueueName
    foundryEndpoint: foundry.outputs.foundryEndpoint
    foundryImageDeploymentName: foundry.outputs.imageDeploymentName
    maxParallelImages: imageGenerationMaxParallelism
    maxExecutions: generationJobMaxExecutions
    serviceName: 'generationjob'
  }
  dependsOn: [
    roleAssignments
  ]
}

module bookPlanGenerationJob 'modules/hosting/container-app-job.bicep' = {
  name: 'comics-book-plan-generation-job'
  params: {
    name: '${abbrs.containerApp}book-plan-${environmentName}-${regionalSuffix}'
    location: location
    tags: apiTags
    environmentId: containerAppEnv.outputs.id
    managedIdentityId: managedIdentity.outputs.id
    managedIdentityClientId: managedIdentity.outputs.clientId
    containerRegistryServer: containerRegistry.outputs.loginServer
    containerImage: bookPlanGenerationJobContainerImage
    appInsightsConnectionString: appInsights.outputs.connectionString
    cosmosDbEndpoint: cosmosDb.outputs.cosmosDbEndpoint
    cosmosDbDatabaseName: cosmosDb.outputs.databaseName
    storageBlobEndpoint: storage.outputs.blobEndpoint
    serviceBusNamespace: serviceBus.outputs.name
    serviceBusFullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    jobsQueueName: bookPlanJobsQueueName
    foundryEndpoint: foundry.outputs.foundryEndpoint
    foundryImageDeploymentName: foundry.outputs.imageDeploymentName
    maxExecutions: generationJobMaxExecutions
    serviceName: 'bookplanjob'
  }
  dependsOn: [
    roleAssignments
  ]
}

module comicPreparationJob 'modules/hosting/container-app-job.bicep' = {
  name: 'comics-preparation-job'
  params: {
    name: '${abbrs.containerApp}prepare-${environmentName}-${regionalSuffix}'
    location: location
    tags: apiTags
    environmentId: containerAppEnv.outputs.id
    managedIdentityId: managedIdentity.outputs.id
    managedIdentityClientId: managedIdentity.outputs.clientId
    containerRegistryServer: containerRegistry.outputs.loginServer
    containerImage: comicPreparationJobContainerImage
    appInsightsConnectionString: appInsights.outputs.connectionString
    cosmosDbEndpoint: cosmosDb.outputs.cosmosDbEndpoint
    cosmosDbDatabaseName: cosmosDb.outputs.databaseName
    storageBlobEndpoint: storage.outputs.blobEndpoint
    serviceBusNamespace: serviceBus.outputs.name
    serviceBusFullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    jobsQueueName: comicPreparationQueueName
    foundryEndpoint: foundry.outputs.foundryEndpoint
    foundryImageDeploymentName: foundry.outputs.imageDeploymentName
    maxExecutions: generationJobMaxExecutions
    serviceName: 'comicpreparationjob'
    comicPreparationWorker: true
  }
  dependsOn: [
    roleAssignments
  ]
}

module panelGenerationStartedBinding 'modules/hosting/dapr-service-bus-queue-binding.bicep' = {
  name: 'panel-generation-started-binding'
  params: {
    environmentName: containerAppEnv.outputs.name
    name: panelGenerationStartedQueueName
    fullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    managedIdentityClientId: managedIdentity.outputs.clientId
    scopes: [
      'api'
    ]
  }
  dependsOn: [
    apiContainerApp
    roleAssignments
  ]
}

module panelGenerationCompletedBinding 'modules/hosting/dapr-service-bus-queue-binding.bicep' = {
  name: 'panel-generation-completed-binding'
  params: {
    environmentName: containerAppEnv.outputs.name
    name: panelGenerationCompletedQueueName
    fullyQualifiedNamespace: serviceBus.outputs.fullyQualifiedNamespace
    managedIdentityClientId: managedIdentity.outputs.clientId
    scopes: [
      'api'
    ]
  }
  dependsOn: [
    apiContainerApp
    roleAssignments
  ]
}

module signalRBinding 'modules/hosting/dapr-signalr-binding.bicep' = {
  name: 'signalr-dapr-binding'
  params: {
    environmentName: containerAppEnv.outputs.name
    signalREndpoint: signalR.outputs.endpoint
    managedIdentityClientId: managedIdentity.outputs.clientId
    scopes: [
      'api'
    ]
  }
  dependsOn: [
    apiContainerApp
    roleAssignments
  ]
}

// =============================================================================
// RBAC ROLE ASSIGNMENTS
// =============================================================================

module roleAssignments 'modules/security/role-assignments.bicep' = {
  name: 'role-assignments'
  params: {
    principalId: managedIdentity.outputs.principalId
    foundryProjectPrincipalId: foundry.outputs.foundryProjectPrincipalId
    foundryAccountPrincipalId: foundry.outputs.foundryPrincipalId
    cosmosDbAccountName: cosmosDb.outputs.cosmosDbAccountName
    foundryName: foundry.outputs.foundryName
    storageAccountName: storage.outputs.name
    serviceBusNamespaceName: serviceBus.outputs.name
    aiSearchIdentityPrincipalId: aiSearch.outputs.searchServicePrincipalId
    aiSearchName: aiSearch.outputs.searchServiceName
    containerRegistryName: containerRegistry.outputs.name
    signalRName: signalR.outputs.name
  }
}

// =============================================================================
// OUTPUTS
// =============================================================================

output AZURE_LOCATION string = location
output AZURE_TENANT_ID string = tenant().tenantId
output AZURE_RESOURCE_GROUP string = resourceGroup().name

// Storage
output AZURE_STORAGE_ACCOUNT_NAME string = storage.outputs.name
output AZURE_STORAGE_BLOB_ENDPOINT string = storage.outputs.blobEndpoint

// AI Services
output AZURE_SEARCH_ENDPOINT string = aiSearch.outputs.searchServiceEndpoint
output AZURE_SEARCH_NAME string = aiSearch.outputs.searchServiceName
output AZURE_SEARCH_INDEX_NAME string = 'kb-advanced-index'
output AZURE_CONTENT_UNDERSTANDING_ENDPOINT string = 'https://${foundry.outputs.foundryName}.services.ai.azure.com'
output AZURE_CONTENT_UNDERSTANDING_NAME string = foundry.outputs.foundryName

// Database
output AZURE_COSMOS_ENDPOINT string = cosmosDb.outputs.cosmosDbEndpoint
output AZURE_COSMOS_DATABASE_NAME string = cosmosDb.outputs.databaseName

// Real-time messaging
output AZURE_SIGNALR_ENDPOINT string = signalR.outputs.endpoint

// Foundry
output AZURE_FOUNDRY_ENDPOINT string = foundry.outputs.foundryEndpoint
output AZURE_FOUNDRY_PROJECT_ENDPOINT string = foundry.outputs.foundryProjectEndpoint
output AZURE_FOUNDRY_NAME string = foundry.outputs.foundryName

// Monitoring
@secure()
output APPLICATIONINSIGHTS_CONNECTION_STRING string = appInsights.outputs.connectionString
output APPLICATIONINSIGHTS_RESOURCE_ID string = appInsights.outputs.id
output AZURE_MONITOR_WORKBOOK_ID string = operationsWorkbook.outputs.id

// AI Project
output AZURE_AI_ACCOUNT_NAME string = foundry.outputs.foundryName
output AZURE_AI_PROJECT_ENDPOINT string = foundry.outputs.foundryProjectEndpoint
output AZURE_AI_PROJECT_ID string = foundry.outputs.foundryProjectId
output AZURE_AI_PROJECT_NAME string = foundry.outputs.foundryProjectName

// Container Registry (consumed by azd for remote container build/push)
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = containerRegistry.outputs.loginServer
output AZURE_CONTAINER_REGISTRY_NAME string = containerRegistry.outputs.name

// Container Apps Environment (public FQDN suffix for container apps hosted in this environment)
output AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN string = containerAppEnv.outputs.defaultDomain

output SERVICE_API_URI string = 'https://${apiContainerApp.outputs.fqdn}'
output SERVICE_WEB_URI string = 'https://${staticWebApp.outputs.defaultHostname}'
output AZURE_ENTRA_CLIENT_ID string = entraClientId
output AZURE_ENTRA_API_AUDIENCE string = entraApiAudience
output AZURE_ENTRA_API_SCOPE string = entraApiScope
output VITE_ENTRA_CLIENT_ID string = entraClientId
output VITE_ENTRA_TENANT_ID string = tenant().tenantId
output VITE_API_SCOPE string = entraApiScope
output VITE_API_BASE_URL string = 'https://${apiContainerApp.outputs.fqdn}'
