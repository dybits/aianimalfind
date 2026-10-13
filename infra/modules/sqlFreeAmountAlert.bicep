// Email alert when a free-offer Azure SQL database is close to its monthly free vCore-seconds.
// Cost: $0 — first 10 monitored metric time series per month and first 1,000 emails are free.

@description('Action group name (global).')
param actionGroupName string

@description('Action group short name (max 12 chars).')
@maxLength(12)
param actionGroupShortName string

@description('Email receiver.')
param alertEmail string

@description('Resource ids of the free-offer databases.')
param databaseIds array

@description('Names of the free-offer databases (same order as databaseIds).')
param databaseNames array

@description('Alert name prefix.')
param namePrefix string

@description('Alert name suffix (env-region).')
param nameSuffix string

@description('Alert when free_amount_remaining (vCore-seconds) drops below this value.')
param thresholdVCoreSeconds int

@description('Tags of the action group.')
param tags object

@description('Tags per alert (same order as databaseIds) — the changeRequest tag is pinned per alert.')
param alertTags array

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: actionGroupName
  location: 'global'
  tags: tags
  properties: {
    groupShortName: actionGroupShortName
    enabled: true
    emailReceivers: [
      {
        name: 'owner-email'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

resource freeAmountAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = [
  for (dbId, i) in databaseIds: {
    name: '${namePrefix}-${databaseNames[i]}db-free-remaining-${nameSuffix}'
    location: 'global'
    tags: alertTags[i]
    properties: {
      description: 'Free-offer database ${databaseNames[i]}: less than ${thresholdVCoreSeconds} free vCore-seconds left this month. The database auto-pauses until next month when it reaches 0. Stop the app and close SQL tools.'
      severity: 2
      enabled: true
      scopes: [dbId]
      evaluationFrequency: 'PT15M'
      windowSize: 'PT1H'
      autoMitigate: true
      criteria: {
        'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
        allOf: [
          {
            criterionType: 'StaticThresholdCriterion'
            name: 'FreeAmountRemainingLow'
            metricNamespace: 'Microsoft.Sql/servers/databases'
            metricName: 'free_amount_remaining'
            operator: 'LessThan'
            threshold: thresholdVCoreSeconds
            timeAggregation: 'Minimum'
          }
        ]
      }
      actions: [
        {
          actionGroupId: actionGroup.id
        }
      ]
    }
  }
]
