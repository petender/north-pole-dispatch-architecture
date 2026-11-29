param environmentName string
param location string
param principalId string
@secure()
param adminToken string
param modelCapacity int
param maxReplicas int

var suffix = uniqueString(subscription().id, resourceGroup().id)
var tags = { 'azd-env-name': environmentName }
var foundryUserRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '53ca6127-db72-4b80-b1b0-d745d6d5456d')
var busOwnerRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '090c5cfd-751d-490a-894a-3ce6f1109419')
var cognitiveUserRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'a97b65f3-24c7-4388-baec-2e87135dc908')
var acrPullRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var acrPushRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '8311e382-0749-4cb8-b61a-304f252e45ec')
var metricsPublisherRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '3913510d-42f4-4e42-8a64-420c390055eb')
var projectEndpoint = 'https://${foundry.name}.services.ai.azure.com/api/projects/santa-workshop'

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-northpole-${suffix}'
  location: location
  tags: tags
}
resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: 'ai-northpole-${suffix}'
  location: location
  kind: 'AIServices'
  sku: { name: 'S0' }
  identity: { type: 'SystemAssigned' }
  tags: tags
  properties: {
    customSubDomainName: 'ai-northpole-${suffix}'
    allowProjectManagement: true
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
  }
}
resource model 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: foundry
  name: 'santa-model'
  sku: { name: 'GlobalStandard', capacity: modelCapacity }
  properties: {
    model: { format: 'OpenAI', name: 'gpt-5.4-mini', version: '2026-03-17' }
    versionUpgradeOption: 'NoAutoUpgrade'
  }
}
resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: foundry
  name: 'santa-workshop'
  location: location
  identity: { type: 'SystemAssigned' }
  tags: tags
  properties: { displayName: 'North Pole Cloud Operations', description: 'Five prompt agents; durable application-orchestrated handoffs.' }
  dependsOn: [model]
}
resource foundryAppRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: foundry
  name: guid(foundry.id, identity.id, foundryUserRole)
  properties: { roleDefinitionId: foundryUserRole, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource foundryAdminRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: foundry
  name: guid(foundry.id, principalId, foundryUserRole)
  properties: { roleDefinitionId: foundryUserRole, principalId: principalId, principalType: 'User' }
}
resource safety 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: 'safety-northpole-${suffix}'
  location: location
  kind: 'ContentSafety'
  sku: { name: 'S0' }
  tags: tags
  properties: {
    customSubDomainName: 'safety-northpole-${suffix}'
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
  }
}
resource safetyAppRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: safety
  name: guid(safety.id, identity.id, cognitiveUserRole)
  properties: { roleDefinitionId: cognitiveUserRole, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource safetyAdminRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: safety
  name: guid(safety.id, principalId, cognitiveUserRole)
  properties: { roleDefinitionId: cognitiveUserRole, principalId: principalId, principalType: 'User' }
}
resource bus 'Microsoft.ServiceBus/namespaces@2024-01-01' = {
  name: 'sb-northpole-${suffix}'
  location: location
  sku: { name: 'Standard', tier: 'Standard' }
  tags: tags
  properties: { disableLocalAuth: true, minimumTlsVersion: '1.2', publicNetworkAccess: 'Enabled' }
}
resource queue 'Microsoft.ServiceBus/namespaces/queues@2024-01-01' = {
  parent: bus
  name: 'letters'
  properties: {
    lockDuration: 'PT2M'
    maxDeliveryCount: 5
    requiresDuplicateDetection: true
    duplicateDetectionHistoryTimeWindow: 'P1D'
    defaultMessageTimeToLive: 'P7D'
    deadLetteringOnMessageExpiration: true
    enablePartitioning: false
  }
}
resource busAppRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: bus
  name: guid(bus.id, identity.id, busOwnerRole)
  properties: { roleDefinitionId: busOwnerRole, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource busAdminRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: bus
  name: guid(bus.id, principalId, busOwnerRole)
  properties: { roleDefinitionId: busOwnerRole, principalId: principalId, principalType: 'User' }
}
resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2024-11-15' = {
  name: 'cosmos-northpole-${suffix}'
  location: location
  kind: 'GlobalDocumentDB'
  tags: tags
  properties: {
    databaseAccountOfferType: 'Standard'
    capabilities: [{ name: 'EnableServerless' }]
    locations: [{ locationName: location, failoverPriority: 0 }]
    consistencyPolicy: { defaultConsistencyLevel: 'Session' }
    disableLocalAuth: true
    publicNetworkAccess: 'Disabled'
  }
}
resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: 'vnet-northpole-${suffix}'
  location: location
  tags: tags
  properties: {
    addressSpace: { addressPrefixes: ['10.74.0.0/16'] }
    subnets: [
      {
        name: 'container-apps'
        properties: {
          addressPrefix: '10.74.0.0/23'
          delegations: [{ name: 'container-apps', properties: { serviceName: 'Microsoft.App/environments' } }]
        }
      }
      {
        name: 'private-endpoints'
        properties: { addressPrefix: '10.74.2.0/27', privateEndpointNetworkPolicies: 'Disabled' }
      }
    ]
  }
}
resource privateDns 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: 'privatelink.documents.azure.com'
  location: 'global'
  tags: tags
}
resource dnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: privateDns
  name: 'northpole'
  location: 'global'
  properties: { registrationEnabled: false, virtualNetwork: { id: network.id } }
}
resource cosmosEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = {
  name: 'pe-cosmos-northpole-${suffix}'
  location: location
  tags: tags
  properties: {
    subnet: { id: '${network.id}/subnets/private-endpoints' }
    privateLinkServiceConnections: [
      { name: 'cosmos-sql', properties: { privateLinkServiceId: cosmos.id, groupIds: ['Sql'] } }
    ]
  }
}
resource endpointDns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = {
  parent: cosmosEndpoint
  name: 'cosmos'
  properties: { privateDnsZoneConfigs: [{ name: 'cosmos', properties: { privateDnsZoneId: privateDns.id } }] }
}
resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-11-15' = {
  parent: cosmos
  name: 'northpole'
  properties: { resource: { id: 'northpole' }, options: {} }
}
resource operations 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2024-11-15' = {
  parent: database
  name: 'operations'
  properties: {
    resource: {
      id: 'operations'
      partitionKey: { paths: ['/partition'], kind: 'Hash' }
      defaultTtl: 604800
      indexingPolicy: { indexingMode: 'consistent', automatic: true }
    }
    options: {}
  }
}
resource cosmosAppRole 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-11-15' = {
  parent: cosmos
  name: guid(cosmos.id, identity.id, 'data')
  properties: {
    roleDefinitionId: '${cosmos.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'
    principalId: identity.properties.principalId
    scope: cosmos.id
  }
}
resource cosmosAdminRole 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-11-15' = {
  parent: cosmos
  name: guid(cosmos.id, principalId, 'data')
  properties: {
    roleDefinitionId: '${cosmos.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'
    principalId: principalId
    scope: cosmos.id
  }
}
resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-northpole-${suffix}'
  location: location
  tags: tags
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}
resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-northpole-${suffix}'
  location: location
  kind: 'web'
  tags: tags
  properties: { Application_Type: 'web', WorkspaceResourceId: workspace.id, DisableLocalAuth: true }
}
resource appTelemetryRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: insights
  name: guid(insights.id, identity.id, metricsPublisherRole)
  properties: { roleDefinitionId: metricsPublisherRole, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource projectTelemetryRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: insights
  name: guid(insights.id, project.id, metricsPublisherRole)
  properties: { roleDefinitionId: metricsPublisherRole, principalId: project.identity.principalId, principalType: 'ServicePrincipal' }
}
resource traceConnection 'Microsoft.CognitiveServices/accounts/projects/connections@2026-09-01' = {
  parent: project
  name: 'northpole-traces'
  properties: {
    category: 'AppInsights'
    // Supported by Foundry; older Bicep type metadata omits this documented auth type.
    #disable-next-line BCP036
    authType: 'ProjectManagedIdentity'
    target: insights.id
    metadata: {
      ResourceId: insights.id
      ApplicationInsightsConnectionString: insights.properties.ConnectionString
    }
  }
  dependsOn: [projectTelemetryRole]
}
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'acrnorthpole${suffix}'
  location: location
  sku: { name: 'Basic' }
  tags: tags
  properties: { adminUserEnabled: false }
}
resource acrAppRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: guid(registry.id, identity.id, acrPullRole)
  properties: { roleDefinitionId: acrPullRole, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource acrAdminRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: guid(registry.id, principalId, acrPushRole)
  properties: { roleDefinitionId: acrPushRole, principalId: principalId, principalType: 'User' }
}
resource environment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-northpole-private-${suffix}'
  location: location
  tags: tags
  properties: {
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    vnetConfiguration: { infrastructureSubnetId: '${network.id}/subnets/container-apps', internal: false }
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: { customerId: workspace.properties.customerId, sharedKey: workspace.listKeys().primarySharedKey }
    }
  }
}
resource app 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-northpole-${suffix}'
  location: location
  tags: union(tags, { 'azd-service-name': 'web' })
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080, allowInsecure: false, transport: 'auto' }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
      secrets: [{ name: 'presenter-token', value: adminToken }]
    }
    template: {
      containers: [
        {
          name: 'web'
          image: 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'AZURE_CLIENT_ID', value: identity.properties.clientId }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
            { name: 'Workshop__Mode', value: 'Foundry' }
            { name: 'Workshop__UseCompletedLessons', value: 'true' }
            { name: 'Workshop__ProjectEndpoint', value: projectEndpoint }
            { name: 'Workshop__ModelDeployment', value: 'santa-model' }
            { name: 'Workshop__MaxModelCalls', value: '1000' }
            { name: 'Architecture__CosmosEndpoint', value: cosmos.properties.documentEndpoint }
            { name: 'Architecture__ServiceBusNamespace', value: '${bus.name}.servicebus.windows.net' }
            { name: 'Architecture__SafetyEndpoint', value: safety.properties.endpoint }
            { name: 'Architecture__AdminToken', secretRef: 'presenter-token' }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: maxReplicas
        rules: [
          {
            name: 'letter-backlog'
            custom: {
              type: 'azure-servicebus'
              identity: identity.id
              metadata: { namespace: bus.name, queueName: queue.name, messageCount: '5' }
            }
          }
        ]
      }
    }
  }
  dependsOn: [foundryAppRole, safetyAppRole, busAppRole, cosmosAppRole, acrAppRole, appTelemetryRole, endpointDns, dnsLink]
}

resource dlqAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'northpole-deadletters'
  location: 'global'
  tags: tags
  properties: {
    description: 'A letter needs operator investigation. Configure an action group for notification.'
    severity: 2
    enabled: true
    scopes: [bus.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'dlq'
          metricNamespace: 'Microsoft.ServiceBus/namespaces'
          metricName: 'DeadletteredMessages'
          operator: 'GreaterThan'
          threshold: 0
          timeAggregation: 'Maximum'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: []
  }
}

output registryName string = registry.name
output registryEndpoint string = registry.properties.loginServer
output appName string = app.name
output environmentName string = environment.name
output foundryName string = foundry.name
output projectEndpoint string = projectEndpoint
output cosmosEndpoint string = cosmos.properties.documentEndpoint
output busNamespace string = '${bus.name}.servicebus.windows.net'
output safetyEndpoint string = safety.properties.endpoint
output insightsName string = insights.name
output webUrl string = 'https://${app.properties.configuration.ingress.fqdn}'
