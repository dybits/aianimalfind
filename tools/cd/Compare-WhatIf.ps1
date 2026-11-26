# Summary and plan comparison of az deployment what-if JSON (FEAT-020). Reads files only.
#   -Mode Summary -PlanFile whatif.json                       prints counts, warns for every Delete and every sensitive change
#   -Mode Compare -PlanFile plan.json -CurrentFile now.json   exit 1 when the change sets differ or a file is unreadable
param(
    [Parameter(Mandatory)][ValidateSet('Summary', 'Compare')][string]$Mode,
    [Parameter(Mandatory)][string]$PlanFile,
    [string]$CurrentFile = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

function Write-Warnings([string]$Json) {
    $summary = Get-WhatIfSummary -Json $Json
    Write-Output "what-if: create=$($summary.Create) modify=$($summary.Modify) delete=$($summary.Delete) nochange=$($summary.NoChange) ignore=$($summary.Ignore)"
    foreach ($id in @($summary.Deletes)) {
        Write-Output "##vso[task.logissue type=warning]what-if DELETE: $id"
    }
    foreach ($change in @(Get-WhatIfSensitiveChanges -Json $Json)) {
        Write-Output "##vso[task.logissue type=warning]what-if SENSITIVE $($change.ChangeType): $($change.ResourceId)"
    }
}

try {
    $plan = Get-Content -Raw -LiteralPath $PlanFile
    if ($Mode -eq 'Summary') {
        Write-Warnings -Json $plan
        exit 0
    }
    if ([string]::IsNullOrEmpty($CurrentFile)) { throw 'CurrentFile is required for Compare.' }
    $current = Get-Content -Raw -LiteralPath $CurrentFile
    $result = Compare-WhatIfPlan -Plan $plan -Current $current
    Write-Warnings -Json $current
    if ($result.Equal) {
        Write-Output 'what-if plan and current change set are equal'
        exit 0
    }
    Write-Output '##vso[task.logissue type=error]The change set differs from the approved plan. Nothing is applied.'
    foreach ($line in @($result.Differences)) { Write-Output $line }
    exit 1
} catch {
    Write-Output "##vso[task.logissue type=error]$($_.Exception.Message)"
    exit 1
}
