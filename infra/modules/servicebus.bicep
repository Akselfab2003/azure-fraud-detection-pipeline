@description('Name of the Service Bus namespace.')
param name string
@description('Azure region.')
param location string
@description('Tags applied to every resource.')
param tags object
@description('Name of the transactions queue. Must match QueueNames.Transactions in Fraud.Contracts.')
param queueName string = 'transactions-queue'
@description('Deliveries before a message is dead-lettered.')
param maxDeliveryCount int = 10
@description('Principal ID of the managed identity that sends and receives.')
param principalId string
@description('Object ID of the smoke test principal. Empty grants nothing.')
param smokeTestPrincipalId string = ''
@description('Entra type of the smoke test principal.')
@allowed(['User', 'Group', 'ServicePrincipal'])
param smokeTestPrincipalType string = 'ServicePrincipal'

var roleIds = [
  '69a216fc-b8fb-44d8-bc22-1f3c2cd27a39' // Azure Service Bus Data Sender
  '4f6d3b9b-027b-4f4c-9142-0e5a2a2247e0' // Azure Service Bus Data Receiver
]

resource namespace 'Microsoft.ServiceBus/namespaces@2024-01-01' = {
  name: name
  location: location
  tags: tags
  sku: {
    name: 'Standard'
    tier: 'Standard'
  }
  properties: {
    // Entra only: no connection strings or SAS keys.
    disableLocalAuth: true
    minimumTlsVersion: '1.2'
  }
}

resource queue 'Microsoft.ServiceBus/namespaces/queues@2024-01-01' = {
  name: queueName
  parent: namespace
  properties: {
    maxDeliveryCount: maxDeliveryCount
    lockDuration: 'PT1M'
    deadLetteringOnMessageExpiration: true
  }
}

resource roleAssignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for roleId in roleIds: {
    name: guid(namespace.id, principalId, roleId)
    scope: namespace
    properties: {
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleId)
      principalId: principalId
      principalType: 'ServicePrincipal'
    }
  }
]

// The smoke test sends to the queue and peeks its dead-letter queue.
resource smokeTestRoleAssignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for roleId in roleIds: if (!empty(smokeTestPrincipalId)) {
    name: guid(namespace.id, smokeTestPrincipalId, roleId)
    scope: namespace
    properties: {
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleId)
      principalId: smokeTestPrincipalId
      principalType: smokeTestPrincipalType
    }
  }
]

@description('Fully qualified host name, used by the clients as their connection string.')
output fullyQualifiedNamespace string = '${namespace.name}.servicebus.windows.net'
