// HUMAN-APPLIED ONLY (FEAT-020, ADR-0033). The pipeline never applies this file (the identity that applies infrastructure
// must not be able to change its own rights, roles or credentials). It defines:
//   - the resource group (shared module, identical to main.bicep),
//   - the four custom role definitions (Image Deployer, Deployment What-If, ACS Email Sender - moved unchanged from main.bicep - and, since FEAT-023, Function Code Deployer),
//   - the plan identity (read-only what-if) and the infra identity (gated apply), each with a federated credential and a ReadOnly lock,
//   - their subscription-scope role assignments.
// There is no Role Definition Writer and no roleDefinitions/write right anywhere: the infra identity cannot rewrite a custom role.
// Order (INFRA-013): create both service connections as drafts -> apply this file (az deployment sub create) -> finish the connections
// -> apply main.bicep. Re-running this file needs the human to remove the two locks first (Owner); the run puts them back.
// FEAT-023 / INFRA-016: applied by run P BEFORE the merge of FEAT-023 (Function Code Deployer role + the extended rollout condition). The pipeline
// applies the two role assignments that use them (infra/modules/functionCodeDeployerAssignments.bicep) after the merge.
// FEAT-024 / INFRA-017: applied by run P BEFORE the merge of FEAT-024 (migrator identity, SQL Status Reader role, narrowed RBAC condition).
// The migrator identity follows the INFRA-013 order: run without federatedSubjectMigrate -> service connection with the real client id -> run again with it.
targetScope = 'subscription'

@description('Environment name.')
param env string

@description('Azure region.')
param location string = 'swedencentral'

@description('Region short name used in resource names.')
param regionShort string = 'sdc'

@description('Instance number appended to the region short name (subscription migration).')
param instance string = ''

@description('Owner tag value.')
param owner string

@description('Entra issuer: https://login.microsoftonline.com/<tenant>/v2.0 (R-A). Empty = no credential yet.')
param federatedIssuer string = ''

@description('Subject Azure DevOps shows for sc-aianimalfind-dev-plan (/eid1/c/pub/t/.../sc/<orgId>/<connectionId>). Empty = no credential yet.')
param federatedSubjectPlan string = ''

@description('Subject Azure DevOps shows for sc-aianimalfind-dev-infra. Empty = no credential yet.')
param federatedSubjectInfra string = ''

@description('FEAT-024: subject Azure DevOps shows for sc-aianimalfind-dev-migrate. Empty = no credential yet (and no lock yet, INFRA-013 order).')
param federatedSubjectMigrate string = ''

@description('Principal (object) id of the rollout identity id-aianimalfind-pipeline-<env>-<suffix> (read it once: az identity show). Required, no default: the RBAC condition limits what that identity may be given (SEC-020-03).')
@minLength(36)
param rolloutPrincipalId string

var suffix = '${regionShort}${instance}'
var resourceGroupName = 'rg-aianimalfind-${env}-${suffix}'
var resourceGroupScope = '${subscription().id}/resourceGroups/${resourceGroupName}'
var planIdentityName = 'id-aianimalfind-pipeline-plan-${env}-${suffix}'
var infraIdentityName = 'id-aianimalfind-pipeline-infra-${env}-${suffix}'
// FEAT-024: the database migrator (applies EF Core migrations from the pipeline). Its database rights are T-SQL (db/security/add-migrator.sql), not Azure roles.
var migrateIdentityName = 'id-aianimalfind-pipeline-migrate-${env}-${suffix}'

// Same tags as main.bicep puts on the resource group (baseTags + changeRequest INFRA-001 + component platform).
var groupTags = {
  project: 'aianimalfind'
  env: env
  owner: owner
  costCenter: 'diploma'
  managedBy: 'bicep'
  changeRequest: 'INFRA-001'
  component: 'platform'
}
var identityTags = {
  project: 'aianimalfind'
  env: env
  owner: owner
  costCenter: 'diploma'
  managedBy: 'bicep'
  changeRequest: 'INFRA-013'
  component: 'pipeline-identity'
}

// Built-in roles (verified: az role definition list / Microsoft Learn built-in roles)
var readerRoleId = 'acdd72a7-3385-48ef-bd42-f606fba81ae7'
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f7382dd24c'
var rbacAdministratorRoleId = 'f58310d9-a9f6-439a-9e8d-f62e7b41a168'

// Custom role names. Ids: guid(subscription().id, resourceGroupName, roleName), the same expression as modules/customRoleIds.bicep.
var imageDeployerRoleName = 'AIAnimalFind Container App Image Deployer'
var whatIfRoleName = 'AIAnimalFind Deployment What-If'
var acsEmailSenderRoleName = 'AIAnimalFind ACS Email Sender'
var functionCodeDeployerRoleName = 'AIAnimalFind Function Code Deployer'
var sqlStatusReaderRoleName = 'AIAnimalFind SQL Status Reader'
var imageDeployerRoleGuid = guid(subscription().id, resourceGroupName, imageDeployerRoleName)
var whatIfRoleGuid = guid(subscription().id, resourceGroupName, whatIfRoleName)
var acsEmailSenderRoleGuid = guid(subscription().id, resourceGroupName, acsEmailSenderRoleName)
var functionCodeDeployerRoleGuid = guid(subscription().id, resourceGroupName, functionCodeDeployerRoleName)
var sqlStatusReaderRoleGuid = guid(subscription().id, resourceGroupName, sqlStatusReaderRoleName)

module rgDeclaration 'modules/environmentResourceGroup.bicep' = {
  name: 'rg-access-${env}-${suffix}'
  params: {
    resourceGroupName: resourceGroupName
    location: location
    tags: groupTags
  }
}

resource imageDeployerRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: imageDeployerRoleGuid
  dependsOn: [
    rgDeclaration
  ]
  properties: {
    roleName: imageDeployerRoleName
    description: 'Update the image of the four AIAnimalFind container apps and read their revisions. No secrets, no delete, no restart, no role rights. FEAT-020.'
    type: 'CustomRole'
    assignableScopes: [
      resourceGroupScope
    ]
    permissions: [
      {
        actions: [
          'Microsoft.App/containerApps/read'
          'Microsoft.App/containerApps/write'
          'Microsoft.App/containerApps/revisions/read'
          'Microsoft.App/containerApps/revisions/replicas/read'
          'Microsoft.App/managedEnvironments/read'
          'Microsoft.App/managedEnvironments/join/action'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

resource whatIfRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: whatIfRoleGuid
  properties: {
    roleName: whatIfRoleName
    description: 'Run what-if and validate on deployments (no resource writes). FEAT-020.'
    type: 'CustomRole'
    assignableScopes: [
      subscription().id
    ]
    permissions: [
      {
        actions: [
          'Microsoft.Resources/deployments/whatIf/action'
          'Microsoft.Resources/deployments/validate/action'
          'Microsoft.Resources/deployments/read'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

// Moved unchanged from the former modules/acsEmailSenderRole.bicep (same name, id expression, assignable scope, actions): Azure sees no change.
resource acsEmailSenderRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: acsEmailSenderRoleGuid
  dependsOn: [
    rgDeclaration
  ]
  properties: {
    roleName: acsEmailSenderRoleName
    description: 'Send e-mail through Azure Communication Services with Entra ID (no keys). INFRA-007.'
    type: 'CustomRole'
    assignableScopes: [
      resourceGroupScope
    ]
    permissions: [
      {
        actions: [
          'Microsoft.Communication/CommunicationServices/Read'
          'Microsoft.Communication/CommunicationServices/Write'
          'Microsoft.Communication/EmailServices/write'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

resource functionCodeDeployerRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: functionCodeDeployerRoleGuid
  dependsOn: [
    rgDeclaration
  ]
  properties: {
    roleName: functionCodeDeployerRoleName
    description: 'Deploy a code package to the AiAnalysis Function App (one-deploy) and read its state. No settings, keys, restart, routing or role rights. FEAT-023, ADR-0035.'
    type: 'CustomRole'
    assignableScopes: [
      resourceGroupScope
    ]
    permissions: [
      {
        actions: [
          'Microsoft.Web/sites/Read'
          'Microsoft.Web/sites/publish/Action'
          'microsoft.web/sites/functions/read'
          'Microsoft.Web/sites/host/properties/read'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

// FEAT-024 / INFRA-017: the migrator must find the SQL server and see whether a database is online (serverless resume). Read only: no write, no delete, no list-keys.
// NOT in the RBAC allow-list on purpose: an approved infra apply can never assign this role (or any role) to the migrator.
resource sqlStatusReaderRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: sqlStatusReaderRoleGuid
  dependsOn: [
    rgDeclaration
  ]
  properties: {
    roleName: sqlStatusReaderRoleName
    description: 'Read the SQL server and its databases (status only) so the migration tool can wait for a paused serverless database. FEAT-024, ADR-0036.'
    type: 'CustomRole'
    assignableScopes: [
      resourceGroupScope
    ]
    permissions: [
      {
        actions: [
          'Microsoft.Sql/servers/read'
          'Microsoft.Sql/servers/databases/read'
        ]
        notActions: []
        dataActions: []
        notDataActions: []
      }
    ]
  }
}

module planIdentity 'modules/pipelineIdentity.bicep' = {
  name: 'id-plan-${env}-${suffix}'
  scope: resourceGroup(resourceGroupName)
  dependsOn: [
    rgDeclaration
  ]
  params: {
    location: location
    identityName: planIdentityName
    federatedIssuer: federatedIssuer
    federatedSubject: federatedSubjectPlan
    federatedCredentialName: 'ado-sc-aianimalfind-dev-plan'
    readOnlyLock: true
    tags: identityTags
  }
}

module infraIdentity 'modules/pipelineIdentity.bicep' = {
  name: 'id-infra-${env}-${suffix}'
  scope: resourceGroup(resourceGroupName)
  dependsOn: [
    rgDeclaration
  ]
  params: {
    location: location
    identityName: infraIdentityName
    federatedIssuer: federatedIssuer
    federatedSubject: federatedSubjectInfra
    federatedCredentialName: 'ado-sc-aianimalfind-dev-infra'
    readOnlyLock: true
    tags: identityTags
  }
}

// FEAT-024: no lock until the credential exists (the lock would make the second run P impossible without lifting it); INFRA-013 order.
module migrateIdentity 'modules/pipelineIdentity.bicep' = {
  name: 'id-migrate-${env}-${suffix}'
  scope: resourceGroup(resourceGroupName)
  dependsOn: [
    rgDeclaration
  ]
  params: {
    location: location
    identityName: migrateIdentityName
    federatedIssuer: federatedIssuer
    federatedSubject: federatedSubjectMigrate
    federatedCredentialName: 'ado-sc-aianimalfind-dev-migrate'
    readOnlyLock: !empty(federatedSubjectMigrate)
    tags: identityTags
  }
}

// ---- Plan identity: Reader + What-If (read only) ----
resource planReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(subscription().id, planIdentityName, readerRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', readerRoleId)
    principalId: planIdentity.outputs.principalId
    principalType: 'ServicePrincipal'
    description: 'Plan identity reads the environment for what-if (FEAT-020).'
  }
}

resource planWhatIf 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(subscription().id, planIdentityName, whatIfRoleGuid)
  properties: {
    roleDefinitionId: whatIfRole.id
    principalId: planIdentity.outputs.principalId
    principalType: 'ServicePrincipal'
    description: 'Plan identity runs what-if and validate only (FEAT-020).'
  }
}

// ---- Migrator identity: SQL Status Reader at resource-group scope (not subscription) ----
module migrateSqlStatusReader 'modules/sqlStatusReaderAssignment.bicep' = {
  name: 'sql-status-reader-${env}-${suffix}'
  scope: resourceGroup(resourceGroupName)
  dependsOn: [
    rgDeclaration
  ]
  params: {
    principalId: migrateIdentity.outputs.principalId
    roleDefinitionId: sqlStatusReaderRole.id
    nameSeed: migrateIdentityName
  }
}

// ---- Infra identity: Contributor + RBAC Administrator with a condition ----
// Allow-list: every role main.bicep and its modules assign (literal ids, a test pins the list against infra/**) + the four custom roles.
// Owner, User Access Administrator and Role Based Access Control Administrator are NOT in it.
var allowedRoleIds = [
  '7f951dda-4ed3-4680-a7ca-43fe172d538d' // AcrPull
  '8311e382-0749-4cb8-b61a-304f252e45ec' // AcrPush
  'ba92f5b4-2d11-453d-a403-e96b0029c9fe' // Storage Blob Data Contributor
  'b7e6dc6d-f1e8-4753-8033-0f276bb0955b' // Storage Blob Data Owner
  '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1' // Storage Blob Data Reader
  'e147488a-f6f5-4113-8e2d-b22465e65bf6' // Key Vault Crypto Service Encryption User
  '21090545-7ca7-4776-b22c-e363652d74d2' // Key Vault Reader
  '3913510d-42f4-4e42-8a64-420c390055eb' // Monitoring Metrics Publisher
  '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd' // Cognitive Services OpenAI User
  '974c5e8b-45b9-4653-ba55-5f855dd0fb88' // Storage Queue Data Contributor
  'b86a8fe4-44ce-4948-aee5-eccb2c155cd7' // Key Vault Secrets Officer
  '4633458b-17de-408a-b874-0445c86b69e6' // Key Vault Secrets User
  imageDeployerRoleGuid
  whatIfRoleGuid
  acsEmailSenderRoleGuid
  functionCodeDeployerRoleGuid
]
var allowedRoleList = join(allowedRoleIds, ', ')
// Grammar: Microsoft Learn "Delegate Azure role assignment management to others with conditions"
// https://learn.microsoft.com/azure/role-based-access-control/delegate-role-assignments-portal
// write: allowed role AND the principal is neither of the two pipeline identities (no self-assignment); delete: allowed role.
// FEAT-024: the migrator is excluded as well, so no approved infra apply can give it a role.
var principalExclusion = '${planIdentity.outputs.principalId}, ${infraIdentity.outputs.principalId}, ${migrateIdentity.outputs.principalId}'
// SEC-020-03 (amended by FEAT-023 / ADR-0035): the rollout identity runs after every merge without approval, so an approved apply may give it only AcrPush,
// Image Deployer, Function Code Deployer or Storage Blob Data Reader (2a2b9908-..., used only at the scope of the container deploymentpackage, pinned by a test).
var rolloutRoleList = '8311e382-0749-4cb8-b61a-304f252e45ec, ${imageDeployerRoleGuid}, ${functionCodeDeployerRoleGuid}, 2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'
var rbacCondition = '((!(ActionMatches{\'Microsoft.Authorization/roleAssignments/write\'})) OR (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {${allowedRoleList}} AND @Request[Microsoft.Authorization/roleAssignments:PrincipalId] ForAnyOfAllValues:GuidNotEquals {${principalExclusion}} AND (@Request[Microsoft.Authorization/roleAssignments:PrincipalId] ForAnyOfAllValues:GuidNotEquals {${rolloutPrincipalId}} OR @Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {${rolloutRoleList}}))) AND ((!(ActionMatches{\'Microsoft.Authorization/roleAssignments/delete\'})) OR (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {${allowedRoleList}}))'

resource infraContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(subscription().id, infraIdentityName, contributorRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', contributorRoleId)
    principalId: infraIdentity.outputs.principalId
    principalType: 'ServicePrincipal'
    description: 'Infra identity applies main.bicep after approval (FEAT-020).'
  }
}

resource infraRbacAdministrator 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(subscription().id, infraIdentityName, rbacAdministratorRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', rbacAdministratorRoleId)
    principalId: infraIdentity.outputs.principalId
    principalType: 'ServicePrincipal'
    description: 'Infra identity creates the role assignments of main.bicep, limited by an allow-list condition (FEAT-020).'
    condition: rbacCondition
    conditionVersion: '2.0'
  }
}

output planIdentityClientId string = planIdentity.outputs.clientId
output infraIdentityClientId string = infraIdentity.outputs.clientId
output migrateIdentityClientId string = migrateIdentity.outputs.clientId
