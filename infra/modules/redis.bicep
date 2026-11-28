// Redis runs as a container app, not as a managed Redis service.
// Why: it is by far the cheapest option for a demo, and it only holds per-customer scoring
// state, so losing it on a restart is acceptable (history rebuilds from new traffic).
// It has no password: ingress is internal, so only apps in this environment can reach it.
// Revisit both choices before this ever holds anything that matters.

@description('Name of the Redis container app.')
param name string
@description('Azure region.')
param location string
@description('Tags applied to every resource.')
param tags object
@description('Resource ID of the Container Apps environment.')
param environmentId string
@description('Redis container image.')
param image string = 'docker.io/library/redis:8-alpine'

resource redis 'Microsoft.App/containerApps@2025-01-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      ingress: {
        external: false
        transport: 'tcp'
        targetPort: 6379
        exposedPort: 6379
      }
    }
    template: {
      containers: [
        {
          name: 'redis'
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 1
      }
    }
  }
}

@description('Address other apps in the environment connect to.')
output connectionString string = '${redis.name}:6379'
