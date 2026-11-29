# Last step of the Rollback job (FEAT-023, architecture 1.6): turns the run red with the right label when the joint rollback did not fully work.
# Environment: PREVIOUS_DIR (the downloaded deploy-previous artifact: function-record.json, deploy-previous.json, migration-record.json (FEAT-024)), RECORD_DIR (where the summary goes),
#   FUNCTION_STEP, APPS_STEP, EVENTGRID_STEP (the `result` step outputs of the three rollback steps; an unresolved value counts as "did not report").
# Exit codes: 0 rolled back (or nothing to roll back), 1 ROLLBACK FAILED / ROLLBACK INCOMPLETE.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

function Read-Flag([string]$File, [string[]]$Path) {
    if (-not (Test-Path -LiteralPath $File)) { return $false }
    try { $doc = Get-Content -Raw -LiteralPath $File | ConvertFrom-Json } catch { return $false }
    return ([string](Get-CdProperty -Object $doc -Path $Path) -eq 'True')
}

function Clean-Step([string]$Value) {
    if ($Value -cin @('RolledBack', 'RollbackFailed', 'NotStarted', 'NothingToRollBack', 'Succeeded', 'Failed')) { return $Value }
    return ''
}

$dir = $env:PREVIOUS_DIR
$functionWritten = (-not [string]::IsNullOrEmpty($dir)) -and (Read-Flag (Join-Path $dir 'function-record.json') @('function', 'writeStarted'))
$appsWritten = (-not [string]::IsNullOrEmpty($dir)) -and (Read-Flag (Join-Path $dir 'deploy-previous.json') @('appsWritten'))
$plan = Get-RollbackOutcome -FunctionWriteStarted $functionWritten -AppsWritten $appsWritten -FunctionStep (Clean-Step $env:FUNCTION_STEP) -AppsStep (Clean-Step $env:APPS_STEP) -EventGridStep (Clean-Step $env:EVENTGRID_STEP)

$lines = @("## Rollback: $($plan.Label)", '', "Actions planned: $(if ($plan.Actions.Count -eq 0) { 'none' } else { $plan.Actions -join ', ' })")
if (-not $functionWritten -and $appsWritten) { $lines += 'Function deploy skipped: app rollout failed' }
# FEAT-024 (BR-3): the schema is never rolled back; say which migrations this run applied. No record (no migration step ran) = no line.
if (-not [string]::IsNullOrEmpty($dir)) {
    $migrationRecord = Join-Path $dir 'migration-record.json'
    if (Test-Path -LiteralPath $migrationRecord) {
        try { $lines += Get-SchemaRollbackLine -Record (Get-Content -Raw -LiteralPath $migrationRecord | ConvertFrom-Json) } catch { }
    }
}
$recordDir = if ([string]::IsNullOrEmpty($env:RECORD_DIR)) { (Get-Location).Path } else { $env:RECORD_DIR }
New-Item -ItemType Directory -Force -Path $recordDir | Out-Null
$summary = Join-Path $recordDir 'rollback-summary.md'
Set-Content -LiteralPath $summary -Value ($lines -join "`n") -Encoding utf8NoBOM
Write-Output "##vso[task.uploadsummary]$summary"
Write-Output "rollback outcome: $($plan.Outcome) (actions: $($plan.Actions -join ', '))"
if ($plan.Red) {
    Write-Output "##vso[task.logissue type=error]$($plan.Label)"
    exit 1
}
exit 0
