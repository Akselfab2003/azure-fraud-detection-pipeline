targetScope = 'subscription'

@description('The name of the environment to deploy to.')
param environmentName string
@description('The location to deploy the resources to.')
param location string
@description('Region for PostgreSQL only, for when the main region has no capacity for it.')
param postgresLocation string = location
@description('The workload name to deploy.')
param workload string
@description('Image for the API container app.')
param apiImage string
@description('Image for the scoring container app.')
param scoringImage string
@description('Image for the simulator container app.')
param simulatorImage string
@description('Object ID of whoever runs the smoke test (tests/smoke). Empty grants nothing.')
param smokeTestPrincipalId string = ''
@description('Entra type of that principal: ServicePrincipal in CI, User on a developer machine.')
@allowed(['User', 'Group', 'ServicePrincipal'])
param smokeTestPrincipalType string = 'ServicePrincipal'

var rgName = 'rg-${workload}-${environmentName}'
var acrName = 'acr${workload}${environmentName}${uniqueString(subscription().id, environmentName, location)}'
var uniqueSuffix = uniqueString(subscription().id, environmentName, location)
var tags = { project: workload, env: environmentName, 'azd-env-name': environmentName }

resource rg 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: rgName
  location: location
  tags: tags
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  scope: rg
  params: {
    name: 'log-${workload}-${environmentName}'
    appInsightsName: 'appi-${workload}-${environmentName}'
    location: location
    tags: tags
  }
}

module containerAppsEnv 'modules/containerapps-env.bicep' = {
  name: 'containerAppsEnv'
  scope: rg
  params: {
    name: 'cae-${workload}-${environmentName}'
    location: location
    tags: tags
    logAnalyticsName: monitoring.outputs.workspaceName
  }
}

module identity 'modules/identity.bicep' = {
  name: 'identity'
  scope: rg
  params: {
    name: 'identity-${workload}-${environmentName}'
    location: location
    tags: tags
  }
}

module registry 'modules/registry.bicep' = {
  name: 'registry'
  scope: rg
  params: {
    name: acrName
    location: location
    tags: tags
    principalId: identity.outputs.principalId
  }
}

module postgres 'modules/postgres.bicep' = {
  name: 'postgres'
  scope: rg
  params: {
    name: 'psql-${workload}-${environmentName}-${uniqueString(subscription().id, environmentName, postgresLocation)}'
    location: postgresLocation
    tags: tags
    adminPrincipalId: identity.outputs.principalId
    adminPrincipalName: identity.outputs.name
    smokeTestPrincipalId: smokeTestPrincipalId
    smokeTestPrincipalType: smokeTestPrincipalType
  }
}

module serviceBus 'modules/servicebus.bicep' = {
  name: 'serviceBus'
  scope: rg
  params: {
    name: 'sb-${workload}-${environmentName}-${uniqueSuffix}'
    location: location
    tags: tags
    principalId: identity.outputs.principalId
    smokeTestPrincipalId: smokeTestPrincipalId
    smokeTestPrincipalType: smokeTestPrincipalType
  }
}

module redis 'modules/redis.bicep' = {
  name: 'redis'
  scope: rg
  params: {
    name: 'ca-${workload}-redis-${environmentName}'
    location: location
    tags: tags
    environmentId: containerAppsEnv.outputs.id
  }
}

module apps 'modules/apps.bicep' = {
  name: 'apps'
  scope: rg
  params: {
    workload: workload
    environmentName: environmentName
    location: location
    tags: tags
    environmentId: containerAppsEnv.outputs.id
    identityId: identity.outputs.id
    identityName: identity.outputs.name
    identityClientId: identity.outputs.clientId
    registryServer: registry.outputs.loginServer
    serviceBusNamespace: serviceBus.outputs.fullyQualifiedNamespace
    postgresFqdn: postgres.outputs.fqdn
    databaseName: postgres.outputs.databaseName
    redisConnectionString: redis.outputs.connectionString
    apiImage: apiImage
    scoringImage: scoringImage
    simulatorImage: simulatorImage
  }
}

output AZURE_CONTAINER_REGISTRY_ENDPOINT string = registry.outputs.loginServer
output AZURE_RESOURCE_GROUP string = rg.name
output AZURE_CONTAINER_APPS_ENVIRONMENT_ID string = containerAppsEnv.outputs.id
output AZURE_USER_ASSIGNED_IDENTITY_ID string = identity.outputs.id
output APPLICATIONINSIGHTS_CONNECTION_STRING string = monitoring.outputs.appInsightsConnectionString
output SERVICEBUS_NAMESPACE string = serviceBus.outputs.fullyQualifiedNamespace
output POSTGRES_FQDN string = postgres.outputs.fqdn
output POSTGRES_DATABASE string = postgres.outputs.databaseName
