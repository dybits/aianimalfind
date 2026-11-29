// Deterministic ids of the four custom roles of the project (FEAT-020, FEAT-023). Pure reference: no resource is declared here.
// The role DEFINITIONS live only in pipeline-access.bicep (applied by a human, ADR-0033); main.bicep and the assignment
// modules only need the ids. The expression guid(subscription().id, resourceGroupName, roleName) is the one the former
// acsEmailSenderRole.bicep used, so the existing role keeps its id and no assignment changes.
targetScope = 'subscription'

@description('Resource group the roles are assignable in.')
param resourceGroupName string

var imageDeployerName = 'AIAnimalFind Container App Image Deployer'
var whatIfName = 'AIAnimalFind Deployment What-If'
var acsEmailSenderName = 'AIAnimalFind ACS Email Sender'
var functionCodeDeployerName = 'AIAnimalFind Function Code Deployer'

output imageDeployerRoleId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', guid(subscription().id, resourceGroupName, imageDeployerName))
output whatIfRoleId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', guid(subscription().id, resourceGroupName, whatIfName))
output acsEmailSenderRoleId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', guid(subscription().id, resourceGroupName, acsEmailSenderName))
output imageDeployerRoleGuid string = guid(subscription().id, resourceGroupName, imageDeployerName)
output whatIfRoleGuid string = guid(subscription().id, resourceGroupName, whatIfName)
output acsEmailSenderRoleGuid string = guid(subscription().id, resourceGroupName, acsEmailSenderName)
output functionCodeDeployerRoleId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', guid(subscription().id, resourceGroupName, functionCodeDeployerName))
output functionCodeDeployerRoleGuid string = guid(subscription().id, resourceGroupName, functionCodeDeployerName)
