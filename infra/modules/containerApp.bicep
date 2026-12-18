// One Container App (INFRA-010, ADR-0028, FEAT-018 section 3.3 / 10).
// - System-assigned managed identity (the code uses ManagedIdentityCredential(SystemAssigned), ADR-0008).
// - Ingress: https only (allowInsecure false); external for gateway/Web, internal for Auth/Main.
// - Scale: min 0 (default) / max 1 replicas (decision 3A; HTTP scale rule, probes do not count as requests).
//   minReplicas is a param (INFRA-026): the keepWarm toggle in main.bicep sets it to 1 for a temporary always-on window.
// - Bootstrap (R4): with an empty imageTag the app runs a public placeholder image (port 80, platform default probes)
//   and has NO registry entry - the system identity and its AcrPull role must exist before the first pull from ACR.
//   With imageTag = build id the app pulls <registry>/aianimalfind/<repository>:<imageTag> with its system identity,
//   targets port 8080 and uses HTTP probes on /alive with the Host header (T6: AllowedHosts filtering).
// - Only non-secret env vars. No secrets block, no Key Vault references (only Auth reads the vault, in code).

@description('Azure region.')
param location string

@description('Container App name.')
param appName string

@description('Resource id of the Container Apps environment.')
param environmentId string

@description('Public (external) or environment-internal ingress.')
param external bool

@description('The FQDN this app answers on (Host header of the probes; must equal AllowedHosts).')
param hostName string

@description('Login server of the registry (e.g. craianimalfinddevsdc3.azurecr.io).')
param registryServer string

@description('Repository inside the registry (aianimalfind/<app>).')
param repository string

@description('Image tag = Azure DevOps build id. Empty = public placeholder image (bootstrap).')
param imageTag string = ''

@description('Public placeholder image used while imageTag is empty.')
param placeholderImage string = 'mcr.microsoft.com/k8se/quickstart:latest'

@description('vCPU (string, Bicep has no decimal literal), e.g. "0.25".')
param cpu string

@description('Memory, e.g. "0.5Gi" (must match the vCPU ratio 1:2).')
param memory string

@description('Non-secret environment variables: [{ name, value }].')
param envVars array

@description('Session affinity (Web: Blazor Server circuits).')
param stickySessions bool = false

@maxValue(1)
param maxReplicas int = 1

// INFRA-026: normally 0 (scale to zero, $0 when idle - cost policy rule 5). Set to 1 by the top-level keepWarm toggle
// in main.bicep to pin exactly one always-on replica during the pre-defence window (no cold start, no warm-up ping).
@minValue(0)
@maxValue(1)
param minReplicas int = 0

param tags object

var useRegistry = !empty(imageTag)
var image = useRegistry ? '${registryServer}/${repository}:${imageTag}' : placeholderImage
var targetPort = useRegistry ? 8080 : 80

var probeHeaders = [
  {
    name: 'Host'
    value: hostName
  }
]

// /alive only: /health on Auth/Main queries SQL and would keep the serverless databases awake (cost policy rule 5).
var appProbes = [
  {
    type: 'Startup'
    httpGet: {
      path: '/alive'
      port: 8080
      scheme: 'HTTP'
      httpHeaders: probeHeaders
    }
    initialDelaySeconds: 2
    periodSeconds: 3
    timeoutSeconds: 2
    failureThreshold: 20 // ~60 s (Web: Data Protection round trip; Auth: vault load)
    successThreshold: 1
  }
  {
    type: 'Liveness'
    httpGet: {
      path: '/alive'
      port: 8080
      scheme: 'HTTP'
      httpHeaders: probeHeaders
    }
    periodSeconds: 30
    timeoutSeconds: 3
    failureThreshold: 3
    successThreshold: 1
  }
  {
    type: 'Readiness'
    httpGet: {
      path: '/alive'
      port: 8080
      scheme: 'HTTP'
      httpHeaders: probeHeaders
    }
    periodSeconds: 10
    timeoutSeconds: 3
    failureThreshold: 3
    successThreshold: 1
  }
]

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: appName
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: external
        targetPort: targetPort
        transport: 'auto' // HTTP/1.1 + WebSockets (Blazor Server) + HTTP/2
        allowInsecure: false
        traffic: [
          {
            latestRevision: true
            weight: 100
          }
        ]
        stickySessions: {
          affinity: stickySessions ? 'sticky' : 'none'
        }
      }
      registries: useRegistry
        ? [
            {
              server: registryServer
              identity: 'system'
            }
          ]
        : []
      secrets: []
    }
    template: {
      containers: [
        {
          name: 'app'
          image: image
          resources: {
            cpu: json(cpu)
            memory: memory
          }
          env: envVars
          probes: useRegistry ? appProbes : []
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
    }
  }
}

output principalId string = app.identity.principalId
output appId string = app.id
output fqdn string = app.properties.configuration.ingress.fqdn
output image string = image
