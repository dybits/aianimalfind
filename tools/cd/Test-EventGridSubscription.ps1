# Read-only check of the Event Grid subscription that feeds the function app (FEAT-023, ADR-0035, architecture 1.5). Used after the function deploy
# (step C) and after a rollback. It runs with the read-only plan identity (sc-aianimalfind-dev-plan) and only reads: one GET of the site and one GET of the
# subscription. It never asks for the key-revealing endpoint URL; the webhook base URL it reads has no key.
# Environment: RESOURCE_GROUP, NAME_SUFFIX. -DryRun validates them and prints the plan without calling az.
# Exit codes: 0 healthy, 1 not healthy (the reason is printed), 2 invalid input. Step output: result = Succeeded | Failed.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AzCli.ps1')

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$(Remove-CdSensitiveText -Text $Message)"
    exit 2
}

$resourceGroup = $env:RESOURCE_GROUP
if ([string]$resourceGroup -cnotmatch '^[A-Za-z0-9._()-]{1,90}$') { Stop-Validation 'RESOURCE_GROUP is not valid.' }
try {
    $names = Get-CdNames -NameSuffix $env:NAME_SUFFIX
} catch {
    Stop-Validation $_.Exception.Message
}

if ($DryRun) {
    Write-Output "plan: event subscription $($names.EventSubscription) on system topic $($names.SystemTopic), function app $($names.FunctionApp)"
    Write-Output 'plan: read the site (default host name) and the subscription, GET only'
    Write-Output 'plan: check provisioningState=Succeeded, WebHook, base URL = the function app blob webhook, subject filter = listing-state container'
    exit 0
}

$subscriptionId = Get-AzSubscriptionId
$providers = "https://management.azure.com/subscriptions/$subscriptionId/resourceGroups/$resourceGroup/providers"
$ok = $false
try {
    $site = Invoke-AzRest -Url "$providers/Microsoft.Web/sites/$($names.FunctionApp)?api-version=2023-12-01"
    $defaultHost = [string](Get-CdProperty -Object $site -Path @('properties', 'defaultHostName'))
    if ($defaultHost -cnotmatch '^[a-z0-9.-]{3,100}$') { throw 'the default host name of the function app could not be read' }
    $subscription = Invoke-AzRest -Url "$providers/Microsoft.EventGrid/systemTopics/$($names.SystemTopic)/eventSubscriptions/$($names.EventSubscription)?api-version=2022-06-15" -NullOn404
    $verdict = Test-EventGridVerdict -Subscription $subscription -DefaultHostName $defaultHost
    if ($null -ne $subscription) {
        $base = (([string](Get-CdProperty -Object $subscription -Path @('properties', 'destination', 'properties', 'endpointBaseUrl'))) -split '\?')[0]
        Write-Output ("eventgrid: provisioningState={0} endpointType={1} baseUrl={2} subjectBeginsWith={3}" -f `
            (Remove-CdSensitiveText -Text ([string](Get-CdProperty -Object $subscription -Path @('properties', 'provisioningState')))),
            (Remove-CdSensitiveText -Text ([string](Get-CdProperty -Object $subscription -Path @('properties', 'destination', 'endpointType')))),
            (Remove-CdSensitiveText -Text $base),
            (Remove-CdSensitiveText -Text ([string](Get-CdProperty -Object $subscription -Path @('properties', 'filter', 'subjectBeginsWith')))))
    }
    $ok = $verdict.Ok
    Write-Output "eventgrid verdict: $(Remove-CdSensitiveText -Text $verdict.Reason)"
} catch {
    Write-Output "##vso[task.logissue type=error]Event Grid check could not run: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
}
Write-Output "##vso[task.setvariable variable=result;isOutput=true]$(if ($ok) { 'Succeeded' } else { 'Failed' })"
if (-not $ok) {
    Write-Output '##vso[task.logissue type=error]The Event Grid subscription is not healthy. Recreating it is an INFRA change request (Q3).'
    exit 1
}
exit 0
