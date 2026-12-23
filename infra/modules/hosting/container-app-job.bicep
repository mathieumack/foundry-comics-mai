@description('Name of the Container Apps Job')
param name string

@description('Azure region')
param location string

@description('Tags to apply to the resource')
param tags object = {}

@description('Container Apps Environment resource ID')
param environmentId string

@description('Container image deployed by azd')
param containerImage string = 'mcr.microsoft.com/dotnet/samples:dotnetapp'

@description('User-assigned managed identity resource ID')
param managedIdentityId string

@description('User-assigned managed identity client ID')
param managedIdentityClientId string

@description('Container registry login server')
param containerRegistryServer string

@description('Application Insights connection string')
param appInsightsConnectionString string

@description('Cosmos DB endpoint')
param cosmosDbEndpoint string

@description('Cosmos DB database name')
param cosmosDbDatabaseName string

@description('Storage Blob service endpoint')
param storageBlobEndpoint string

@description('Service Bus namespace name used by the scaler')
param serviceBusNamespace string

@description('Fully qualified Service Bus namespace used by the worker')
param serviceBusFullyQualifiedNamespace string

@description('Queue that triggers this generation job')
param jobsQueueName string

@description('Microsoft Foundry account endpoint')
param foundryEndpoint string

@description('Microsoft Foundry image deployment name')
param foundryImageDeploymentName string

@description('Maximum number of concurrent image provider requests')
@minValue(1)
@maxValue(16)
param maxParallelImages int = 3

@description('Maximum concurrent job executions')
@minValue(1)
@maxValue(10)
param maxExecutions int = 3

@description('azd service name')
param serviceName string = 'generationjob'

@description('Run the text worker in comic preparation mode')
param comicPreparationWorker bool = false

resource job 'Microsoft.App/jobs@2025-07-01' = {
  name: name
  location: location
  tags: union(tags, {
    'azd-service-name': serviceName
  })
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentityId}': {}
    }
  }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Event'
      replicaTimeout: 21600
      replicaRetryLimit: 0
      eventTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
        scale: {
          minExecutions: 0
          maxExecutions: maxExecutions
          pollingInterval: 30
          rules: [
            {
              name: 'generation-queue'
              type: 'azure-servicebus'
              metadata: {
                namespace: serviceBusNamespace
                queueName: jobsQueueName
                messageCount: '1'
              }
              identity: managedIdentityId
            }
          ]
        }
      }
      registries: [
        {
          server: containerRegistryServer
          identity: managedIdentityId
        }
      ]
    }
    template: {
      containers: [
        {
          name: name
          image: containerImage
          env: [
            {
              name: 'DOTNET_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
              value: appInsightsConnectionString
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: managedIdentityClientId
            }
            {
              name: 'CosmosDb__Endpoint'
              value: cosmosDbEndpoint
            }
            {
              name: 'CosmosDb__DatabaseName'
              value: cosmosDbDatabaseName
            }
            {
              name: 'StorageAccount__BlobsEndpoint'
              value: storageBlobEndpoint
            }
            {
              name: 'ServiceBus__FullyQualifiedNamespace'
              value: serviceBusFullyQualifiedNamespace
            }
            {
              name: 'ServiceBus__JobsQueueName'
              value: jobsQueueName
            }
            {
              name: 'ServiceBus__ComicPreparationWorker'
              value: string(comicPreparationWorker)
            }
            {
              name: 'Foundry__Endpoint'
              value: foundryEndpoint
            }
            {
              name: 'Foundry__PromptModel'
              value: 'MAI-Thinking-1'
            }
            {
              name: 'Foundry__ImageModel'
              value: foundryImageDeploymentName
            }
            {
              name: 'Foundry__ImageSize'
              value: '1024'
            }
            {
              name: 'Foundry__MaxParallelImages'
              value: string(maxParallelImages)
            }
          ]
          resources: {
            cpu: json('2.0')
            memory: '4Gi'
          }
        }
      ]
    }
    workloadProfileName: 'Consumption'
  }
}

output id string = job.id
output name string = job.name
