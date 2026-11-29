targetScope = 'subscription'

@minLength(3)
@maxLength(24)
param environmentName string
param location string
param principalId string
@secure()
@minLength(24)
param adminToken string
param modelCapacity int = 50
param maxReplicas int = 3

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: { 'azd-env-name': environmentName }
}

module lab 'resources.bicep' = {
  name: '${environmentName}-architecture'
  scope: rg
  params: {
    environmentName: environmentName
    location: location
    principalId: principalId
    adminToken: adminToken
    modelCapacity: modelCapacity
    maxReplicas: maxReplicas
  }
}

output AZURE_RESOURCE_GROUP string = rg.name
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = lab.outputs.registryEndpoint
output AZURE_CONTAINER_REGISTRY_NAME string = lab.outputs.registryName
output AZURE_CONTAINER_APP_NAME string = lab.outputs.appName
output AZURE_CONTAINER_APPS_ENVIRONMENT_NAME string = lab.outputs.environmentName
output AZURE_FOUNDRY_NAME string = lab.outputs.foundryName
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output AZURE_MODEL_DEPLOYMENT string = 'santa-model'
output AZURE_COSMOS_ENDPOINT string = lab.outputs.cosmosEndpoint
output AZURE_SERVICE_BUS_NAMESPACE string = lab.outputs.busNamespace
output AZURE_CONTENT_SAFETY_ENDPOINT string = lab.outputs.safetyEndpoint
output AZURE_APPLICATION_INSIGHTS_NAME string = lab.outputs.insightsName
output SERVICE_WEB_ENDPOINT_URL string = lab.outputs.webUrl
