# Tiered rollout, rollback and read-only verification of the four container apps (FEAT-020, ADR-0033, architecture 6.1).
# Parameters come from the environment (never from script text):
#   RESOURCE_GROUP, ACR_NAME, NAME_SUFFIX            where the apps live
#   MODE         Rollout | Redeploy | Rollback | VerifyOnly
#   TARGET_TAG   digits only; required for Rollout and Redeploy (the build id, or the redeployTag)
#   PREVIOUS_FILE  deploy-previous.json (Rollback only)       RECORD_DIR  where records are written (default: current directory)
#   CONTAINERAPP_EXTENSION_VERSION  pinned containerapp extension (set after the first successful dry run, check M3)
# -DryRun validates the parameters and prints the intended steps. It never calls az and needs no sign-in.
# Exit codes: 0 ok, 1 failed after a write may have started (rollback needed), 2 failed before any write (validation / preflight).
# The only change made to an app is its image: az containerapp update --image <registry image> --no-wait, nothing else is passed.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AzCli.ps1')

$script:PollSeconds = 15
$script:TierTimeout = [timespan]::FromMinutes(10)
$script:ExitValidation = 2

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$Message"
    exit $script:ExitValidation
}

# ---- parameters, validated before any az call ----
$mode = $env:MODE
if ($mode -cnotin @('Rollout', 'Redeploy', 'Rollback', 'VerifyOnly')) { Stop-Validation 'MODE must be Rollout, Redeploy, Rollback or VerifyOnly.' }
$resourceGroup = $env:RESOURCE_GROUP
if ([string]$resourceGroup -cnotmatch '^[A-Za-z0-9._()-]{1,90}$') { Stop-Validation 'RESOURCE_GROUP is not valid.' }
try {
    Assert-AcrName -AcrName $env:ACR_NAME
    $names = Get-CdNames -NameSuffix $env:NAME_SUFFIX
    if ($mode -in @('Rollout', 'Redeploy')) { Assert-Tag -Tag $env:TARGET_TAG -What 'TARGET_TAG' }
} catch {
    Stop-Validation $_.Exception.Message
}
$acr = $env:ACR_NAME
$targetTag = $env:TARGET_TAG
$recordDir = if ([string]::IsNullOrEmpty($env:RECORD_DIR)) { (Get-Location).Path } else { $env:RECORD_DIR }
$apps = $names.Apps

function Get-ImageReference($app, [string]$tag) { "$acr.azurecr.io/aianimalfind/$($app.Repository):$tag" }

if ($DryRun) {
    Write-Output "plan: mode=$mode target=$targetTag resourceGroup=$resourceGroup"
    Write-Output 'plan: preflight (read only): image, revision and configuration fingerprint of the four apps, target tag exists in the registry'
    Write-Output 'plan: write deploy-previous.json before the first update'
    foreach ($tier in 1, 2) {
        $keys = ($apps | Where-Object { $_.Tier -eq $tier } | ForEach-Object { $_.Key }) -join ', '
        Write-Output "plan: tier $tier $keys (image update, then verify up to 10 minutes)"
    }
    Write-Output 'plan: verify (latest revision ready, image = target, configuration unchanged, /alive = 200 for gateway and web)'
    Write-Output 'plan: rollback on failure (job Rollback, all apps back to the previous image)'
    exit 0
}

New-Item -ItemType Directory -Force -Path $recordDir | Out-Null
Initialize-AzCli

# ---- reading the apps ----
function Get-AppDocument($app) {
    Invoke-AzJson -Arguments @('containerapp', 'show', '--name', $app.Name, '--resource-group', $resourceGroup, '--output', 'json')
}

function Get-RevisionDocument($app, [string]$revision) {
    Invoke-AzJson -Arguments @('containerapp', 'revision', 'show', '--name', $app.Name, '--resource-group', $resourceGroup, '--revision', $revision, '--output', 'json')
}

function Get-AliveStatus($document) {
    $fqdn = [string](Get-CdProperty -Object $document -Path @('properties', 'configuration', 'ingress', 'fqdn'))
    if ($fqdn -cnotmatch '^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$') { return $null }
    try {
        $response = Invoke-WebRequest -Uri "https://$fqdn/alive" -Method Get -TimeoutSec 120 -SkipHttpErrorCheck -MaximumRedirection 0
        return [int]$response.StatusCode
    } catch {
        return 0
    }
}

function Measure-App($app, $state) {
    $document = Get-AppDocument $app
    $revisionName = [string](Get-CdProperty -Object $document -Path @('properties', 'latestRevisionName'))
    $revision = Get-RevisionDocument $app $revisionName
    $common = @{ App = $document; Revision = $revision; TargetImage = $state.TargetImage; Fingerprint = $state.Fingerprint; PreviousRevision = $state.PreviousRevision }
    $verdict = Get-RevisionVerdict @common
    $alive = $null
    if ($verdict.Verdict -eq 'Healthy' -and $app.NeedsAlive) {
        $alive = Get-AliveStatus $document
        $verdict = Get-RevisionVerdict @common -Alive $alive -RequireAlive
    }
    $state.Revision = $revisionName
    $state.ProvisioningState = [string](Get-CdProperty -Object $revision -Path @('properties', 'provisioningState'))
    $state.RunningState = [string](Get-CdProperty -Object $revision -Path @('properties', 'runningState'))
    $state.HealthState = [string](Get-CdProperty -Object $revision -Path @('properties', 'healthState'))
    $state.Verdict = $verdict.Verdict
    $state.Reason = $verdict.Reason
    $state.Alive = $alive
    $detail = Remove-CdLogCommands -Text ([string](Get-CdProperty -Object $revision -Path @('properties', 'runningStateDetails')))
    [Console]::Out.WriteLine(("{0}: revision={1} provisioning={2} running={3} health={4} alive={5} verdict={6} ({7}) {8}" -f $app.Key, $revisionName, $state.ProvisioningState, $state.RunningState, $state.HealthState, $alive, $verdict.Verdict, (Remove-CdLogCommands -Text $verdict.Reason), $detail))
}

function Wait-Apps($appList, $states) {
    $deadline = [DateTime]::UtcNow.Add($script:TierTimeout)
    while ($true) {
        foreach ($app in $appList) {
            $state = $states[$app.Key]
            if ($state.Verdict -eq 'Healthy') { continue }
            Measure-App $app $state
            if ($state.Verdict -eq 'Failed') { return $false }
        }
        if (@($appList | Where-Object { $states[$_.Key].Verdict -ne 'Healthy' }).Count -eq 0) { return $true }
        if ([DateTime]::UtcNow -ge $deadline) {
            [Console]::Out.WriteLine('##vso[task.logissue type=error]Timeout: not every app became healthy within 10 minutes.')
            return $false
        }
        Start-Sleep -Seconds $script:PollSeconds
    }
}

function Start-ImageUpdate($app, [string]$image) {
    # --image is the only changing argument: no env, scale, ingress or revision suffix (they would show up as Bicep drift).
    Invoke-AzJson -Arguments @('containerapp', 'update', '--name', $app.Name, '--resource-group', $resourceGroup, '--image', $image, '--no-wait', '--output', 'none') -Raw | Out-Null
}

function Write-JsonFile([string]$Name, $Value) {
    $path = Join-Path $recordDir $Name
    Set-Content -LiteralPath $path -Value ($Value | ConvertTo-Json -Depth 8) -Encoding utf8
}

function New-State($app, [string]$targetImage, [string]$fingerprint, [string]$previousRevision) {
    [pscustomobject]@{
        Key = $app.Key; TargetImage = $targetImage; Fingerprint = $fingerprint; PreviousRevision = $previousRevision
        Revision = ''; ProvisioningState = ''; RunningState = ''; HealthState = ''; Verdict = 'Pending'; Reason = ''; Alive = $null; Result = 'NotStarted'
    }
}

function Write-DeployRecords($states, $previous, [string]$startedAt, [string]$recordMode) {
    $prId = ([string]$env:PR_ID) -replace '[^0-9]', ''
    $context = @{
        runId = $env:BUILD_BUILDID; buildNumber = $env:BUILD_BUILDNUMBER; commit = $env:BUILD_SOURCEVERSION; prId = $prId
        requestedFor = $env:BUILD_REQUESTEDFOR; mode = $recordMode; startedAt = $startedAt; finishedAt = [DateTime]::UtcNow.ToString('o')
    }
    $records = foreach ($app in $apps) {
        $s = $states[$app.Key]
        $p = $previous[$app.Key]
        @{
            name = $app.Name; previousImage = $p.Image; targetImage = $s.TargetImage; previousRevision = $p.Revision; newRevision = $s.Revision
            provisioningState = $s.ProvisioningState; runningState = $s.RunningState; healthState = $s.HealthState; result = $s.Result
        }
    }
    $record = New-DeployRecord -Context $context -Apps @($records)
    Write-JsonFile 'deploy-record.json' $record
    $summaryPath = Join-Path $recordDir 'deploy-summary.md'
    Set-Content -LiteralPath $summaryPath -Value (ConvertTo-DeploySummary -Record $record) -Encoding utf8
    Write-Output "##vso[task.uploadsummary]$summaryPath"
}

function Get-TagOf([string]$image) { ([string]$image -split ':')[-1] }

$startedAt = [DateTime]::UtcNow.ToString('o')

# =====================================================================================================================
if ($mode -eq 'VerifyOnly') {
    $states = @{}
    foreach ($app in $apps) {
        $document = Get-AppDocument $app
        $image = [string](Get-CdProperty -Object $document -Path @('properties', 'template', 'containers', 0, 'image'))
        if (-not (Test-ImageReference -Image $image -AcrName $acr).Valid) { Stop-Validation "$($app.Key) does not run a registry image: not bootstrapped, run Bicep run C." }
        $states[$app.Key] = New-State $app $image (Get-ConfigFingerprint -AppJson $document) ''
    }
    if (-not (Wait-Apps $apps $states)) { Write-Output '##vso[task.logissue type=error]VerifyOnly: an app is not healthy.'; exit 1 }
    Write-Output 'VerifyOnly: all four apps are healthy.'
    exit 0
}

# =====================================================================================================================
if ($mode -eq 'Rollback') {
    $previousFile = $env:PREVIOUS_FILE
    if ([string]::IsNullOrEmpty($previousFile) -or -not (Test-Path -LiteralPath $previousFile)) {
        # The Rollout stopped before its first write (exit code 2): there is nothing to put back.
        Write-Output 'deploy-previous.json not found: the rollout changed nothing, nothing to roll back.'
        Write-Output '##vso[task.setvariable variable=result;isOutput=true]NotStarted'
        exit 0
    }
    $saved = Get-Content -Raw -LiteralPath $previousFile | ConvertFrom-Json
    if ([string](Get-CdProperty -Object $saved -Path @('appsWritten')) -eq 'False') {
        Write-Output 'deploy-previous.json says no app was written: nothing to roll back.'
        Write-Output '##vso[task.setvariable variable=result;isOutput=true]NotStarted'
        exit 0
    }
    $previous = @{}
    $states = @{}
    foreach ($app in $apps) {
        $entry = @($saved.apps | Where-Object { $_.key -eq $app.Key })
        if ($entry.Count -ne 1) { Stop-Validation "deploy-previous.json has no entry for $($app.Key)." }
        if (-not (Test-ImageReference -Image ([string]$entry[0].image) -AcrName $acr).Valid) { Stop-Validation "deploy-previous.json: image of $($app.Key) is not a registry image." }
        if ([string]$entry[0].fingerprint -cnotmatch '^[0-9a-f]{64}$') { Stop-Validation "deploy-previous.json: fingerprint of $($app.Key) is not valid." }
        $previous[$app.Key] = @{ Image = [string]$entry[0].image; Revision = [string]$entry[0].revision }
        $states[$app.Key] = New-State $app ([string]$entry[0].image) ([string]$entry[0].fingerprint) ''
    }
    $toRevert = @()
    foreach ($app in $apps) {
        $document = Get-AppDocument $app
        $current = [string](Get-CdProperty -Object $document -Path @('properties', 'template', 'containers', 0, 'image'))
        if ($current -ne $previous[$app.Key].Image) {
            $toRevert += $app
            $states[$app.Key].PreviousRevision = [string](Get-CdProperty -Object $document -Path @('properties', 'latestRevisionName'))
        } else {
            $states[$app.Key].Result = 'AlreadyOnTag'
        }
    }
    foreach ($app in $toRevert) { Start-ImageUpdate $app $previous[$app.Key].Image }
    $ok = ($toRevert.Count -eq 0) -or (Wait-Apps $toRevert $states)
    foreach ($app in $toRevert) { $states[$app.Key].Result = if ($states[$app.Key].Verdict -eq 'Healthy') { 'RolledBack' } else { 'RollbackFailed' } }
    Write-DeployRecords $states $previous $startedAt 'Rollback'
    Write-Output "##vso[task.setvariable variable=result;isOutput=true]$(if ($ok) { 'RolledBack' } else { 'RollbackFailed' })"
    if ($ok) { Write-Output 'Rollback finished: all four apps are on their previous image.'; exit 0 }
    $hint = Get-TagOf $previous['auth'].Image
    Write-Output '##vso[task.logissue type=error]ROLLBACK FAILED'
    foreach ($app in $apps) { Write-Output ("  {0}: result={1} revision={2} running={3} health={4} reason={5}" -f $app.Key, $states[$app.Key].Result, $states[$app.Key].Revision, $states[$app.Key].RunningState, $states[$app.Key].HealthState, $states[$app.Key].Reason) }
    Write-Output "  fix by hand: run the pipeline with redeployTag = $hint"
    exit 1
}

# =====================================================================================================================
# Rollout / Redeploy. 1. Preflight: reads only.
$previous = @{}
$states = @{}
$decisions = @{}
foreach ($app in $apps) {
    $document = Get-AppDocument $app
    $image = [string](Get-CdProperty -Object $document -Path @('properties', 'template', 'containers', 0, 'image'))
    $reference = Test-ImageReference -Image $image -AcrName $acr
    if (-not $reference.Valid) { Stop-Validation "$($app.Key) does not run a registry image: not bootstrapped, run Bicep run C. Nothing was changed." }
    $revision = [string](Get-CdProperty -Object $document -Path @('properties', 'latestRevisionName'))
    $fingerprint = Get-ConfigFingerprint -AppJson $document
    $target = Get-ImageReference $app $targetTag
    try {
        Invoke-AzJson -Arguments @('acr', 'repository', 'show', '--name', $acr, '--image', "aianimalfind/$($app.Repository):$targetTag", '--query', 'name', '--output', 'tsv') -Raw | Out-Null
    } catch {
        Stop-Validation "Tag $targetTag does not exist in the registry repository aianimalfind/$($app.Repository). Nothing was changed."
    }
    $previous[$app.Key] = @{ Image = $image; Revision = $revision }
    $states[$app.Key] = New-State $app $target $fingerprint $revision
    $decisions[$app.Key] = Compare-ImageTag -Live $reference.Tag -Target $targetTag -Mode $(if ($mode -eq 'Redeploy') { 'Redeploy' } else { 'Rollout' })
}

# The previous state is written BEFORE the first update, so the Rollback job can always find it.
# appsWritten (FEAT-023): the file exists exactly when this run may have changed an app, so the joint rollback knows the apps must go back.
Write-JsonFile 'deploy-previous.json' @{
    appsWritten = $true
    apps = @(foreach ($app in $apps) { @{ key = $app.Key; name = $app.Name; image = $previous[$app.Key].Image; revision = $previous[$app.Key].Revision; fingerprint = $states[$app.Key].Fingerprint } })
}

$failed = $false
# The record is written in finally: an az error after the first update must not lose the audit record (the previous state is already on disk).
try {
    foreach ($tier in 1, 2) {
        $tierApps = @($apps | Where-Object { $_.Tier -eq $tier })
        $toUpdate = @($tierApps | Where-Object { $decisions[$_.Key] -eq 'Update' })
        foreach ($app in $tierApps) {
            switch ($decisions[$app.Key]) {
                'AlreadyOnTag' { $states[$app.Key].Result = 'AlreadyOnTag'; $states[$app.Key].PreviousRevision = '' }
                'SkippedNewerLive' { $states[$app.Key].Result = 'SkippedNewerLive'; $states[$app.Key].TargetImage = $previous[$app.Key].Image; $states[$app.Key].PreviousRevision = '' }
                default { $states[$app.Key].Result = 'Updated' }
            }
        }
        foreach ($app in $toUpdate) {
            Write-Output "update $($app.Key): $(Get-TagOf $previous[$app.Key].Image) -> $targetTag"
            Start-ImageUpdate $app $states[$app.Key].TargetImage
        }
        if (-not (Wait-Apps $tierApps $states)) { $failed = $true; break }
    }
} catch {
    $failed = $true
    Write-Output "##vso[task.logissue type=error]Rollout stopped by an error: $(Remove-CdLogCommands -Text $_.Exception.Message)"
} finally {
    foreach ($app in $apps) { if ($states[$app.Key].Result -eq 'Updated' -and $states[$app.Key].Verdict -ne 'Healthy') { $states[$app.Key].Result = 'Failed' } }
    Write-DeployRecords $states $previous $startedAt $mode
}
if ($failed) {
    Write-Output '##vso[task.logissue type=error]Rollout failed. The Rollback job puts every app back on its previous image.'
    foreach ($app in $apps) { Write-Output ("  {0}: revision={1} running={2} health={3} reason={4}" -f $app.Key, $states[$app.Key].Revision, $states[$app.Key].RunningState, $states[$app.Key].HealthState, $states[$app.Key].Reason) }
    exit 1
}
Write-Output "##vso[build.addbuildtag]release-$targetTag"
Write-Output "Rollout finished: all four apps run tag $targetTag (or were skipped by the ordering guard)."
exit 0
