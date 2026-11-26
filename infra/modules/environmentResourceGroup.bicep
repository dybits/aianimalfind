// The environment's resource group, declared in ONE place (FEAT-020, ADR-0033). Called by main.bicep and by
// pipeline-access.bicep, so both declare the group identically (same name, location, tags) and what-if of main.bicep
// shows no change for it.
targetScope = 'subscription'

@description('Resource group name.')
param resourceGroupName string

@description('Azure region.')
param location string

@description('Tags.')
param tags object

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
  tags: tags
}

output name string = rg.name
output id string = rg.id
