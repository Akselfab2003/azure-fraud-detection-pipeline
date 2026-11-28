// The three .NET services. All connection details arrive as environment variables;
// none of them are secrets, because every dependency authenticates with the managed identity.

@description('Workload name used in resource names.')
param workload string
@description('Environment name used as the resource name suffix.')
param environmentName string
@description('Azure region.')
param location string
@description('Tags applied to every resource.')
param tags object
@description('Resource ID of the Container Apps environment.')
param environmentId string
@description('Resource ID of the user-assigned managed identity the apps run as.')
param identityId string
@description('Name of that identity. It is also the Postgres user name.')
param identityName string
@description('Client ID of that identity, so DefaultAzureCredential picks it.')
param identityClientId string
@description('Login server of the container registry.')
param registryServer string
@description('Fully qualified Service Bus namespace.')
param serviceBusNamespace string
@description('Host name of the PostgreSQL server.')
param postgresFqdn string
@description('Name of the PostgreSQL database.')
param databaseName string
@description('Redis address.')
param redisConnectionString string
@description('Image for the API. azd sets it after the first deploy.')
param apiImage string
@description('Image for the scoring worker. azd sets it after the first deploy.')
param scoringImage string
@description('Image for the simulator. azd sets it after the first deploy.')
param simulatorImage string

var commonEnv = [
  { name: 'AZURE_CLIENT_ID', value: identityClientId }
  { name: 'ConnectionStrings__ServiceBus', value: serviceBusNamespace }
  {
    name: 'ConnectionStrings__FraudDB'
    value: 'Host=${postgresFqdn};Database=${databaseName};Username=${identityName};SSL Mode=Require'
  }
]

// serviceName must match the service keys in azure.yaml.
var apps = [
  {
    serviceName: 'api'
    image: apiImage
    // Internal only until the API has authentication.
    ingress: { external: false, targetPort: 8080, transport: 'auto' }
    env: []
  }
  {
    serviceName: 'scoring'
    image: scoringImage
    ingress: null
    env: [
      { name: 'ConnectionStrings__Redis', value: redisConnectionString }
      { name: 'Database__MigrateOnStartup', value: 'true' }
    ]
  }
  {
    serviceName: 'simulator'
    image: simulatorImage
    ingress: null
    env: [
      { name: 'Database__MigrateOnStartup', value: 'true' }
    ]
  }
]

resource containerApps 'Microsoft.App/containerApps@2025-01-01' = [
  for app in apps: {
    name: 'ca-${workload}-${app.serviceName}-${environmentName}'
    location: location
    tags: union(tags, { 'azd-service-name': app.serviceName })
    identity: {
      type: 'UserAssigned'
      userAssignedIdentities: {
        '${identityId}': {}
      }
    }
    properties: {
      environmentId: environmentId
      workloadProfileName: 'Consumption'
      configuration: {
        ingress: app.ingress
        registries: [
          {
            server: registryServer
            identity: identityId
          }
        ]
      }
      template: {
        containers: [
          {
            name: app.serviceName
            image: app.image
            env: concat(commonEnv, app.env)
            resources: {
              cpu: json('0.25')
              memory: '0.5Gi'
            }
          }
        ]
        // One replica: the workers have no ingress to scale on, and two simulators would double the traffic.
        scale: {
          minReplicas: 1
          maxReplicas: 1
        }
      }
    }
  }
]
