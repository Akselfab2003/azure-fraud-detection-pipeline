using 'main.bicep'

param environmentName = readEnvironmentVariable('AZURE_ENV_NAME')
param location = readEnvironmentVariable('AZURE_LOCATION')
param workload = 'fraud'

// azd records each deployed image here; the placeholder is only used before the first deploy.
var placeholderImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
param apiImage = readEnvironmentVariable('SERVICE_API_IMAGE_NAME', placeholderImage)
param scoringImage = readEnvironmentVariable('SERVICE_SCORING_IMAGE_NAME', placeholderImage)
param simulatorImage = readEnvironmentVariable('SERVICE_SIMULATOR_IMAGE_NAME', placeholderImage)

