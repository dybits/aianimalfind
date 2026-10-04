// Subscription cost budget with email notifications (notification only — does not stop spending).
// Cost: $0. Note: Microsoft lists the Azure for Students offer (AzureForStudents_2018-01-01) as not supported by
// Cost Management; if creation fails, set deployBudget=false. The offer's spending limit stays the hard stop.
targetScope = 'subscription'

@description('Budget name.')
param budgetName string

@description('Monthly amount in the billing currency (USD).')
param amount int

@description('Start date: first day of a month (ISO 8601).')
param startDate string

@description('Email that receives notifications.')
param contactEmail string

resource budget 'Microsoft.Consumption/budgets@2024-08-01' = {
  name: budgetName
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: startDate
    }
    notifications: {
      actual50: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 50
        thresholdType: 'Actual'
        contactEmails: [contactEmail]
      }
      actual80: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: [contactEmail]
      }
      actual100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Actual'
        contactEmails: [contactEmail]
      }
      forecast100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: [contactEmail]
      }
    }
  }
}
