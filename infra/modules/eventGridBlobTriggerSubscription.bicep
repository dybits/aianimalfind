// Event Grid subscription: listing-state BlobCreated -> AiAnalysis Blob trigger (Event Grid source) webhook.
// INFRA-005 (= INFRA-004 phase 2, FEAT-007, ADR-0016). Requires the function code to be published (webhook validation).
// Webhook auth: the Functions host system key `blobs_extension` is read with listKeys() INSIDE this module and only
// placed into the write-only `endpointUrl` (ARM never returns it; not a parameter, not an output, never printed).
// Dead-letter: topic system-assigned MI -> dedicated account `stdl…/eventgrid-deadletter` (account-scope role,
// INFRA-005 rev 2 — Event Grid validates the role at storage-account scope).
// Cost: $0 — first 100,000 Event Grid operations/month free (then $0.06 per 100,000).

@description('Existing Event Grid system topic (source = photos/documents storage account).')
param systemTopicName string

@description('Subscription name.')
param subscriptionName string

@description('Existing Function App name.')
param functionAppName string

@description('Blob-triggered function name (as registered by the host).')
param functionName string = 'ListingStateTrigger'

@description('Container whose blobs trigger the function.')
param containerName string = 'listing-state'

@description('Existing storage account holding the dead-letter container.')
param deadLetterAccountName string

@description('Dead-letter container.')
param deadLetterContainerName string = 'eventgrid-deadletter'

@description('Max delivery attempts (design: 30).')
param maxDeliveryAttempts int = 30

@description('Event time to live in minutes (design: 24 h).')
param eventTimeToLiveInMinutes int = 1440

resource topic 'Microsoft.EventGrid/systemTopics@2025-02-15' existing = {
  name: systemTopicName
}

resource site 'Microsoft.Web/sites@2024-04-01' existing = {
  name: functionAppName
}

resource deadLetterAccount 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: deadLetterAccountName
}

resource subscription 'Microsoft.EventGrid/systemTopics/eventSubscriptions@2025-02-15' = {
  parent: topic
  name: subscriptionName
  properties: {
    eventDeliverySchema: 'EventGridSchema' // the Blob trigger extension expects the Event Grid schema
    destination: {
      endpointType: 'WebHook'
      properties: {
        // Write-only property; the system key never leaves ARM.
        endpointUrl: 'https://${site.properties.defaultHostName}/runtime/webhooks/blobs?functionName=Host.Functions.${functionName}&code=${listKeys('${site.id}/host/default', '2024-04-01').systemKeys.blobs_extension}'
        maxEventsPerBatch: 1
        preferredBatchSizeInKilobytes: 64
      }
    }
    filter: {
      includedEventTypes: [
        'Microsoft.Storage.BlobCreated'
      ]
      // SEC-F7A-06: only listing-state/*.json
      subjectBeginsWith: '/blobServices/default/containers/${containerName}/blobs/'
      subjectEndsWith: '.json'
      isSubjectCaseSensitive: false
      enableAdvancedFilteringOnArrays: true
    }
    retryPolicy: {
      maxDeliveryAttempts: maxDeliveryAttempts
      eventTimeToLiveInMinutes: eventTimeToLiveInMinutes
    }
    deadLetterWithResourceIdentity: {
      identity: {
        type: 'SystemAssigned'
      }
      deadLetterDestination: {
        endpointType: 'StorageBlob'
        properties: {
          resourceId: deadLetterAccount.id
          blobContainerName: deadLetterContainerName
        }
      }
    }
  }
}

output subscriptionName string = subscription.name
