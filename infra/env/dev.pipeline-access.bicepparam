// Parameters of pipeline-access.bicep (human-applied, FEAT-020). Values come from the human's shell only:
//   AAF_ADO_WIF_ISSUER           https://login.microsoftonline.com/<tenant>/v2.0
//   AAF_ADO_WIF_SUBJECT_PLAN     /eid1/c/pub/t/.../sc/<orgId>/<connectionId> of sc-aianimalfind-dev-plan (draft connection)
//   AAF_ADO_WIF_SUBJECT_INFRA    the same for sc-aianimalfind-dev-infra
//   AAF_ADO_WIF_SUBJECT_MIGRATE  the same for sc-aianimalfind-dev-migrate (FEAT-024; empty in run P1, set in run P2)
//   AAF_ROLLOUT_PRINCIPAL_ID     object id of the rollout identity (az identity show), required
using '../pipeline-access.bicep'

param env = 'dev'
param location = 'swedencentral'
param regionShort = 'sdc'
param instance = '2'
param owner = readEnvironmentVariable('AAF_OWNER')
param rolloutPrincipalId = readEnvironmentVariable('AAF_ROLLOUT_PRINCIPAL_ID') // object id of id-aianimalfind-pipeline-dev-sdc2, no default
param federatedIssuer = readEnvironmentVariable('AAF_ADO_WIF_ISSUER', '')
param federatedSubjectPlan = readEnvironmentVariable('AAF_ADO_WIF_SUBJECT_PLAN', '')
param federatedSubjectInfra = readEnvironmentVariable('AAF_ADO_WIF_SUBJECT_INFRA', '')
param federatedSubjectMigrate = readEnvironmentVariable('AAF_ADO_WIF_SUBJECT_MIGRATE', '')
