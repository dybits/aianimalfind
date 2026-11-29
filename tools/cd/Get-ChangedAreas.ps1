# Decides which stages of the CD pipeline run (FEAT-020). Reads only the environment and the checked-out git history (fetchDepth 2).
# Outputs (isOutput): appChanged, infraChanged, infraRequest, prId, deployMode, pipelineChanged, functionChanged, functionMode (FEAT-023), migrationDatabases (FEAT-024).
# Values: BUILD_REASON, REDEPLOY_TAG, REDEPLOY_FUNCTION_BUILD, FORCE_INFRA.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

function Set-StageOutput([string]$Name, [string]$Value) {
    Write-Output "##vso[task.setvariable variable=$Name;isOutput=true]$Value"
}

$reason = $env:BUILD_REASON
if ([string]::IsNullOrEmpty($reason)) { $reason = 'Manual' }
$redeployTag = $env:REDEPLOY_TAG
$redeployFunctionBuild = $env:REDEPLOY_FUNCTION_BUILD
$forceInfra = ($env:FORCE_INFRA -eq 'True' -or $env:FORCE_INFRA -eq 'true')

# A manual run on a commit with no parent still works: the list is empty.
$files = @()
git rev-parse --verify --quiet 'HEAD^1' *> $null
if ($LASTEXITCODE -eq 0) {
    $files = @(git diff --name-only 'HEAD^1' 'HEAD')
    if ($LASTEXITCODE -ne 0) { throw 'git diff failed' }
}

try {
    $areas = Get-ChangedAreas -Files $files -Reason $reason -RedeployTag $redeployTag -ForceInfra $forceInfra -RedeployFunctionBuild $redeployFunctionBuild
} catch {
    Write-Output "##vso[task.logissue type=error]$($_.Exception.Message)"
    exit 1
}

$infraRequest = ''
if ($areas.InfraChanged) {
    try {
        $text = Get-Content -Raw -LiteralPath 'infra/change-request.txt'
        $request = Get-InfraRequest -Text $text -ChangedFiles $files
    } catch {
        Write-Output "##vso[task.logissue type=error]$($_.Exception.Message)"
        exit 1
    }
    $infraRequest = $request.Id
    if ($request.Unchanged) {
        Write-Output '##vso[task.logissue type=warning]infra/change-request.txt was not changed in this merge: the approval text will name an older change request.'
    }
}

$subject = (git log -1 --pretty=%s)
$prId = Get-PullRequestId -Subject $subject

Set-StageOutput 'appChanged' ([string]$areas.AppChanged)
Set-StageOutput 'infraChanged' ([string]$areas.InfraChanged)
Set-StageOutput 'infraRequest' $infraRequest
Set-StageOutput 'prId' $prId
Set-StageOutput 'deployMode' $areas.Mode
Set-StageOutput 'pipelineChanged' ([string]$areas.PipelineChanged)
Set-StageOutput 'functionChanged' ([string]$areas.FunctionChanged)
Set-StageOutput 'functionMode' $areas.FunctionMode
Set-StageOutput 'migrationDatabases' $areas.MigrationDatabases
Write-Output "areas: app=$($areas.AppChanged) infra=$($areas.InfraChanged) mode=$($areas.Mode) function=$($areas.FunctionChanged) functionMode=$($areas.FunctionMode) migrationDatabases=$($areas.MigrationDatabases) reason=$reason"

if (-not $areas.AppChanged -and -not $areas.InfraChanged -and -not $areas.FunctionChanged) {
    $summary = Join-Path ([IO.Path]::GetTempPath()) 'deploy-skipped.md'
    Set-Content -LiteralPath $summary -Value 'Deploy skipped: no application change'
    Write-Output "##vso[task.uploadsummary]$summary"
}
elseif ($areas.AppChanged -and -not $areas.FunctionChanged) {
    # Run-level line for the audit (FEAT-023, US-6): the apps are deployed, the function is not.
    $summary = Join-Path ([IO.Path]::GetTempPath()) 'function-skipped.md'
    Set-Content -LiteralPath $summary -Value 'Function deploy skipped: no function change'
    Write-Output "##vso[task.uploadsummary]$summary"
}
