using 'main.bicep'

param environmentName = readEnvironmentVariable('AZURE_ENV_NAME')
param location = readEnvironmentVariable('AZURE_LOCATION')
param workload = 'fraud'
// Set with `azd env set POSTGRES_LOCATION <region>`; defaults to the main region.
param postgresLocation = readEnvironmentVariable('POSTGRES_LOCATION', readEnvironmentVariable('AZURE_LOCATION'))

// The smoke test's identity. The deploy workflow sets it to its own principal.
param smokeTestPrincipalId = readEnvironmentVariable('SMOKE_TEST_PRINCIPAL_ID', '')
param smokeTestPrincipalType = readEnvironmentVariable('SMOKE_TEST_PRINCIPAL_TYPE', 'ServicePrincipal')

// azd records each deployed image here; the placeholder is only used before the first deploy.
var placeholderImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
param apiImage = readEnvironmentVariable('SERVICE_API_IMAGE_NAME', placeholderImage)
param scoringImage = readEnvironmentVariable('SERVICE_SCORING_IMAGE_NAME', placeholderImage)
param simulatorImage = readEnvironmentVariable('SERVICE_SIMULATOR_IMAGE_NAME', placeholderImage)

