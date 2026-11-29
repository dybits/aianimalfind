# Deploys, rolls back and verifies the AiAnalysis Function App by one-deploy (FEAT-023, ADR-0035, architecture 1.4).
# Parameters come from the environment (never from script text):
#   RESOURCE_GROUP, NAME_SUFFIX     where the function app lives (the names are derived from the suffix)
#   MODE         Deploy | Redeploy | Rollback | VerifyOnly
#   TARGET_BUILD_ID  digits only; required for Deploy, Redeploy and VerifyOnly (the build id of the package, or redeployFunctionBuild)
#   PACKAGE_DIR  folder with function.zip and function.json (Deploy, Redeploy)       RECORD_DIR  where records are written (default: current directory)
#   PREVIOUS_FILE  function-previous.json of the Rollout job, next to function-previous.zip and function-record.json (Rollback only)
#   EXPECTED_COMMIT  verified commit of the requested build (Redeploy only, from Test-FunctionBuildSource.ps1)
#   BUILD_BUILDID, BUILD_BUILDNUMBER, BUILD_SOURCEVERSION, BUILD_REQUESTEDFOR, PR_ID   audit context
# -DryRun validates the parameters and prints the intended steps. It never calls az and needs no sign-in.
# Exit codes: 0 ok, 1 failed after a write may have started (rollback needed), 2 failed before any write (validation / preflight / refused by the SCM).
# Only the code package of the function app is written. No setting, key, route, restart or Event Grid change is made, and no function URL is called.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AzCli.ps1')

$script:PollSeconds = 15
$script:VerifyTimeout = [timespan]::FromMinutes(10)
$script:ExitValidation = 2
$script:ArmApiVersion = '2023-12-01'

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$(Remove-CdSensitiveText -Text $Message)"
    exit $script:ExitValidation
}

function Set-StepOutput([string]$Name, [string]$Value) {
    Write-Output "##vso[task.setvariable variable=$Name;isOutput=true]$Value"
}

# ---- parameters, validated before any az call ----
$mode = $env:MODE
if ($mode -cnotin @('Deploy', 'Redeploy', 'Rollback', 'VerifyOnly')) { Stop-Validation 'MODE must be Deploy, Redeploy, Rollback or VerifyOnly.' }
$resourceGroup = $env:RESOURCE_GROUP
if ([string]$resourceGroup -cnotmatch '^[A-Za-z0-9._()-]{1,90}$') { Stop-Validation 'RESOURCE_GROUP is not valid.' }
try {
    $names = Get-CdNames -NameSuffix $env:NAME_SUFFIX
    if ($mode -ne 'Rollback') { Assert-BuildId -BuildId $env:TARGET_BUILD_ID -What 'TARGET_BUILD_ID' }
} catch {
    Stop-Validation $_.Exception.Message
}
$suffix = $env:NAME_SUFFIX
$targetBuildId = [string]$env:TARGET_BUILD_ID
$recordDir = if ([string]::IsNullOrEmpty($env:RECORD_DIR)) { (Get-Location).Path } else { $env:RECORD_DIR }
$packageDir = $env:PACKAGE_DIR
$previousFile = $env:PREVIOUS_FILE

if ($DryRun) {
    Write-Output "plan: mode=$mode target=$targetBuildId resourceGroup=$resourceGroup site=$($names.FunctionApp)"
    switch ($mode) {
        'VerifyOnly' {
            Write-Output 'plan: preflight (read only): site state and SCM host'
            Write-Output 'plan: verify (deployment, host running, functions listed and enabled, deployed build = target) up to 10 minutes'
        }
        'Rollback' {
            Write-Output 'plan: read function-record.json: nothing to do unless this run started a write'
            Write-Output 'plan: preflight (read only): site state and SCM host'
            Write-Output 'plan: publish function-previous.zip (same one-deploy call, retries on transient errors)'
            Write-Output 'plan: verify (previous package is the active one, host running, functions listed and enabled) up to 10 minutes'
            Write-Output 'plan: print the manual hint when the rollback fails'
        }
        default {
            Write-Output 'plan: preflight (read only): site state, SCM host, read rights (403 = deploy role missing, nothing written)'
            Write-Output 'plan: capture previous package (kudu-state, active zip, md5) into function-previous.zip'
            Write-Output 'plan: decide (AlreadyOnBuild and SkippedNewerLive write nothing)'
            Write-Output 'plan: record before upload (functionWriteStarted = true)'
            Write-Output 'plan: publish function.zip (one-deploy, RemoteBuild=false, transient errors retried twice)'
            Write-Output 'plan: verify (deployment, host running, functions listed and enabled, deployed build = target) up to 10 minutes'
            Write-Output 'plan: rollback on failure (job Rollback: previous package first, then the four apps)'
        }
    }
    exit 0
}

New-Item -ItemType Directory -Force -Path $recordDir | Out-Null

# SEC-023-01: a redeploy by hand needs the commit of the verified source run (Test-FunctionBuildSource.ps1); the package must carry exactly that commit.
$expectedCommit = ([string]$env:EXPECTED_COMMIT).ToLowerInvariant()
if ($mode -eq 'Redeploy' -and $expectedCommit -cnotmatch '^[0-9a-f]{40}$') { Stop-Validation 'EXPECTED_COMMIT (the verified commit of the requested build) is missing. Nothing was changed.' }

# ---- state and records ----
$state = @{
    mode = $mode; previousDeploymentId = ''; previousBuildId = ''; previousMd5 = ''; targetBuildId = $targetBuildId; targetCommit = ''; targetSha256 = ''
    deploymentId = ''; writeStarted = $false; start = [DateTime]::UtcNow.ToString('o'); end = ''
    checks = @{ deploy = ''; host = ''; functions = ''; version = ''; eventGrid = '' }; result = 'NotStarted'; skipReason = ''
}

function Write-JsonFile([string]$Name, $Value) {
    Set-Content -LiteralPath (Join-Path $recordDir $Name) -Value ($Value | ConvertTo-Json -Depth 8) -Encoding utf8NoBOM
}

function Write-FunctionRecords {
    $prId = ([string]$env:PR_ID) -replace '[^0-9]', ''
    $context = @{ runId = $env:BUILD_BUILDID; buildNumber = $env:BUILD_BUILDNUMBER; commit = $env:BUILD_SOURCEVERSION; prId = $prId; requestedFor = $env:BUILD_REQUESTEDFOR }
    $state.end = [DateTime]::UtcNow.ToString('o')
    $record = New-FunctionRecord -Context $context -Function $state
    Write-JsonFile 'function-record.json' $record
    $summaryPath = Join-Path $recordDir 'function-summary.md'
    Set-Content -LiteralPath $summaryPath -Value (ConvertTo-FunctionSummary -Record $record) -Encoding utf8NoBOM
    Write-Output "##vso[task.uploadsummary]$summaryPath"
}

# Rollback: decide first whether this run started a function write. If not, nothing is read from Azure at all.
if ($mode -eq 'Rollback') {
    $recordFile = if ([string]::IsNullOrEmpty($previousFile)) { '' } else { Join-Path (Split-Path -Parent $previousFile) 'function-record.json' }
    $saved = $null
    if ($recordFile -ne '' -and (Test-Path -LiteralPath $recordFile)) {
        try { $saved = Get-Content -Raw -LiteralPath $recordFile | ConvertFrom-Json } catch { $saved = $null }
    }
    $wrote = ($null -ne $saved) -and ([string](Get-CdProperty -Object $saved -Path @('function', 'writeStarted')) -eq 'True')
    if (-not $wrote) {
        # The Rollout stopped before its first function write (or the record is missing): the function was not touched.
        Write-Output 'function-record.json does not say that a function write started: the function app was not changed, nothing to roll back.'
        Set-StepOutput 'result' 'NothingToRollBack'
        Set-StepOutput 'executed' 'False'
        exit 0
    }
}

# ---- Azure reads (all through AzCli.ps1) ----
$subscriptionId = Get-AzSubscriptionId
$siteUrl = "https://management.azure.com/subscriptions/$subscriptionId/resourceGroups/$resourceGroup/providers/Microsoft.Web/sites/$($names.FunctionApp)"
$blobBase = "https://$($names.HostStorage).blob.core.windows.net/$($names.DeploymentContainer)"

function Get-Arm([string]$Path) { Invoke-AzRest -Url "${siteUrl}${Path}?api-version=$($script:ArmApiVersion)" }

function Test-Forbidden([string]$Text) { $Text -match '(?i)\b403\b|AuthorizationFailed|Forbidden|does not have authorization' }

# preflight: reads only
try {
    $site = Get-Arm ''
} catch {
    if (Test-Forbidden $_.Exception.Message) { Stop-Validation 'deploy role missing (INFRA-016): the pipeline identity may not read the function app. Nothing was changed.' }
    Stop-Validation "cannot read the function app: $($_.Exception.Message) Nothing was changed."
}
if ([string](Get-CdProperty -Object $site -Path @('properties', 'state')) -ne 'Running') { Stop-Validation 'The function app is not in state Running. Nothing was changed.' }
try {
    $scmHost = Test-ScmHost -HostNameSslStates (Get-CdProperty -Object $site -Path @('properties', 'hostNameSslStates')) -SiteName $names.FunctionApp
} catch {
    Stop-Validation "$($_.Exception.Message). Nothing was changed."
}
$armToken = Get-AzAccessToken -Resource 'https://management.azure.com/'
$blobToken = Get-AzAccessToken -Resource 'https://storage.azure.com/'

function Get-Blob([string]$Name, [string]$OutFile = '', [string]$Method = 'GET') {
    $uri = if ($Name -eq '') { "${blobBase}?restype=container&comp=list&prefix=" } else { "$blobBase/$Name" }
    $args2 = @{ Method = $Method; Uri = $uri; Token = $blobToken; NameSuffix = $suffix }
    if ($OutFile -ne '') { $args2['OutFile'] = $OutFile }
    Invoke-BearerRequest @args2
}

function Get-KuduState {
    $list = Get-Blob ''
    if ($list.StatusCode -in 401, 403) { Stop-Validation 'deploy role missing (INFRA-016): the pipeline identity may not read the deployment container. Nothing was changed.' }
    if ($list.StatusCode -ne 200) { Stop-Validation "cannot read the deployment container (HTTP $($list.StatusCode)). Nothing was changed." }
    $blobNames = ConvertFrom-BlobListXml -Xml $list.Body
    $stateBlob = Get-KuduStateBlobName -BlobNames $blobNames
    $stateResponse = Get-Blob $stateBlob
    if ($stateResponse.StatusCode -ne 200) { throw "cannot read $stateBlob (HTTP $($stateResponse.StatusCode))" }
    $parsed = ConvertFrom-KuduState -Json $stateResponse.Body
    return [pscustomobject]@{ BlobNames = $blobNames; StateBlob = $stateBlob; State = $parsed }
}

# SEC-023-05: a package is downloaded only after a HEAD showed a known size of at most 300 MB, and the file is checked again afterwards.
function Get-PackageBlob([string]$Name, [string]$OutFile) {
    $head = Get-Blob $Name '' 'HEAD'
    if ($head.StatusCode -ne 200) { return $head }
    if (-not (Test-PackageSizeAllowed -Length $head.ContentLength)) { throw 'the package in the deployment container has an unexpected size and is not downloaded' }
    $download = Get-Blob $Name $OutFile
    if ($download.StatusCode -eq 200 -and -not (Test-PackageSizeAllowed -Length (Get-Item -LiteralPath $OutFile).Length)) { Remove-Item -LiteralPath $OutFile -Force; throw 'the downloaded package has an unexpected size' }
    return $download
}

function Get-Md5OfFile([string]$Path) { [Convert]::ToBase64String([System.Security.Cryptography.MD5]::HashData([IO.File]::ReadAllBytes($Path))) }

function Get-Sha256OfFile([string]$Path) { ([System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($Path))) -replace '-', '').ToLowerInvariant() }

function Read-MarkerFromZip([string]$ZipPath) {
    $archive = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $entry = $archive.GetEntry('aianimalfind-build.json')
        if ($null -eq $entry -or $entry.Length -gt 65536) { return Get-PackageIdentity -MarkerText '' }
        # bounded read, whatever the entry header says; more than the cap = no marker
        $text = Read-BoundedText -Stream $entry.Open() -MaxChars 65536
        return Get-PackageIdentity -MarkerText $(if ($null -eq $text) { '' } else { $text })
    } finally {
        $archive.Dispose()
    }
}

function Get-ActivePackageIdentity([string]$DeploymentId) {
    # Content-MD5 of the active blob (HEAD, no download). Without it the package is downloaded and read.
    $head = Get-Blob "$DeploymentId.zip" '' 'HEAD'
    $md5 = ''
    if ($head.StatusCode -eq 200 -and $head.ContentMd5 -cmatch '^[A-Za-z0-9+/]{22}==$') { $md5 = $head.ContentMd5 }
    return [pscustomobject]@{ Md5 = $md5; BuildId = '' }
}

# ---- the publish call, with the retry rule ----
function Send-Package([string]$ZipPath) {
    $uri = "https://$scmHost/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd"
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $response = Invoke-BearerRequest -Method POST -Uri $uri -Token $armToken -NameSuffix $suffix -InFile $ZipPath -ContentType 'application/zip'
        if ($response.StatusCode -in 200, 201, 202) { return $response }
        $line = ([string]$response.Body -split "`n" | Where-Object { $_.Trim() -ne '' } | Select-Object -First 1)
        $detail = Remove-CdSensitiveText -Text $line
        if ($detail.Length -gt 200) { $detail = $detail.Substring(0, 200) }
        if ((Test-FunctionPublishRetryable -StatusCode $response.StatusCode -Body $response.Body) -and $attempt -lt 3) {
            [Console]::Out.WriteLine("publish answered HTTP $($response.StatusCode), retrying (attempt $attempt of 3)")
            Start-Sleep -Seconds $script:PollSeconds
            continue
        }
        return [pscustomobject]@{ StatusCode = $response.StatusCode; Failed = $true; Detail = $detail; DeploymentId = ''; Location = '' }
    }
}

function Get-DeploymentIdFromResponse($response) {
    $id = [string]$response.DeploymentId
    if ($id -cmatch '^[A-Za-z0-9-]{1,64}$') { return $id }
    $m = [regex]::Match([string]$response.Location, '/deployments/([A-Za-z0-9-]{1,64})(\?|$)')
    if ($m.Success) { return $m.Groups[1].Value }
    return ''
}

# ---- the verify loop ----
function Wait-Function([string]$PreviousDeploymentId, [string]$DeploymentId, [string]$ExpectedMd5, [string]$ExpectedBuildId, [string]$StateBlob) {
    $deadline = [DateTime]::UtcNow.Add($script:VerifyTimeout)
    $last = $null
    while ($true) {
        try {
            $kudu = ConvertFrom-KuduState -Json (Get-Blob $StateBlob).Body
            $hostDoc = Get-Arm '/host/default/properties/status'
            $hostStatus = @{ State = [string](Get-CdProperty -Object $hostDoc -Path @('properties', 'state')); Errors = @(@(Get-CdProperty -Object $hostDoc -Path @('properties', 'errors')) | Where-Object { $null -ne $_ }) }
            $functionDoc = Get-Arm '/functions'
            $functions = @(@(Get-CdProperty -Object $functionDoc -Path @('value')) | Where-Object { $null -ne $_ } | ForEach-Object {
                    @{ Name = [string](Get-CdProperty -Object $_ -Path @('properties', 'name')); IsDisabled = (Get-CdProperty -Object $_ -Path @('properties', 'isDisabled')) }
                })
            $activeMd5 = ''
            $activeBuild = ''
            if ($kudu.ActiveDeploymentId -ne '' -and $kudu.ActiveDeploymentId -cne $PreviousDeploymentId -and ($DeploymentId -eq '' -or $kudu.ActiveDeploymentId -ceq $DeploymentId)) {
                $identity = Get-ActivePackageIdentity $kudu.ActiveDeploymentId
                $activeMd5 = $identity.Md5
                if ($activeMd5 -eq '' -or $ExpectedMd5 -eq '' -or -not (Compare-PackageMd5 -Actual $activeMd5 -Expected $ExpectedMd5)) {
                    # No Content-MD5, none to compare, or it differs (the platform may re-pack): download the active package and decide on its build marker.
                    $temp = Join-Path ([IO.Path]::GetTempPath()) ("aaf-active-" + [guid]::NewGuid().ToString('N') + '.zip')
                    try {
                        $download = Get-PackageBlob "$($kudu.ActiveDeploymentId).zip" $temp
                        if ($download.StatusCode -eq 200) { $activeMd5 = Get-Md5OfFile $temp; $activeBuild = Read-MarkerFromZip $temp }
                    } finally {
                        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
                    }
                }
            }
            $verdict = Get-FunctionVerifyVerdict -Kudu $kudu -PreviousDeploymentId $PreviousDeploymentId -DeploymentId $DeploymentId `
                -HostStatus $hostStatus -Functions $functions -ExpectedMd5 $ExpectedMd5 -ActiveMd5 $activeMd5 -ExpectedBuildId $ExpectedBuildId -ActiveBuildId $activeBuild
        } catch {
            $verdict = [pscustomobject]@{ Verdict = 'Pending'; Reason = "read failed: $(Remove-CdSensitiveText -Text $_.Exception.Message)"; Checks = $null }
        }
        $last = $verdict
        [Console]::Out.WriteLine(("verify: verdict={0} ({1})" -f $verdict.Verdict, (Remove-CdSensitiveText -Text $verdict.Reason)))
        if ($null -ne $verdict.Checks) {
            foreach ($name in 'deploy', 'host', 'functions', 'version') { $state.checks[$name] = [string]$verdict.Checks.$name }
        }
        if ($verdict.Verdict -in 'Healthy', 'Failed') { return $verdict }
        if ([DateTime]::UtcNow -ge $deadline) {
            [Console]::Out.WriteLine('##vso[task.logissue type=error]Timeout: the function app was not healthy within 10 minutes.')
            return [pscustomobject]@{ Verdict = 'Failed'; Reason = $last.Reason; Checks = $last.Checks }
        }
        Start-Sleep -Seconds $script:PollSeconds
    }
}

# =====================================================================================================================
if ($mode -eq 'VerifyOnly') {
    try {
        $kuduNow = Get-KuduState
        if ($kuduNow.State.ActiveDeploymentId -eq '') { Stop-Validation 'no active deployment is named.' }
        $verdict = Wait-Function '' $kuduNow.State.ActiveDeploymentId '' $targetBuildId $kuduNow.StateBlob
    } catch {
        Stop-Validation "VerifyOnly could not read the function app: $($_.Exception.Message)"
    }
    if ($verdict.Verdict -ne 'Healthy') { Write-Output "##vso[task.logissue type=error]VerifyOnly: $(Remove-CdSensitiveText -Text $verdict.Reason)"; exit 1 }
    Write-Output "VerifyOnly: the function app runs build $targetBuildId and is healthy."
    exit 0
}

# =====================================================================================================================
if ($mode -eq 'Rollback') {
    $previousZip = Join-Path (Split-Path -Parent $previousFile) 'function-previous.zip'
    try {
        $previousInfo = Get-Content -Raw -LiteralPath $previousFile | ConvertFrom-Json
        $expectedMd5 = [string](Get-CdProperty -Object $previousInfo -Path @('md5Base64'))
        $previousBuild = [string](Get-CdProperty -Object $previousInfo -Path @('buildId'))
        $expectedSha = [string](Get-CdProperty -Object $previousInfo -Path @('sha256'))
        if (-not (Test-Path -LiteralPath $previousZip)) { throw 'function-previous.zip is missing' }
        if (-not (Compare-PackageMd5 -Actual (Get-Md5OfFile $previousZip) -Expected $expectedMd5)) { throw 'function-previous.zip does not match its recorded hash' }
        if (-not (Compare-PackageSha256 -Actual (Get-Sha256OfFile $previousZip) -Expected $expectedSha)) { throw 'function-previous.zip does not match its recorded SHA-256' }
    } catch {
        Write-Output "##vso[task.logissue type=error]ROLLBACK FAILED: the previous package cannot be used: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
        $state.result = 'RollbackFailed'; $state.writeStarted = $true
        Write-FunctionRecords
        Set-StepOutput 'result' 'RollbackFailed'
        exit 1
    }
    $state.previousBuildId = $previousBuild
    $state.previousMd5 = $expectedMd5
    $state.writeStarted = $true
    $ok = $false
    try {
        $kuduNow = Get-KuduState
        $before = $kuduNow.State.ActiveDeploymentId
        $state.previousDeploymentId = $before
        Write-Output "rollback: publishing the previous package (build $previousBuild)"
        $response = Send-Package $previousZip
        if ($response.PSObject.Properties['Failed'] -and $response.Failed) { throw "publish answered HTTP $($response.StatusCode): $($response.Detail)" }
        $deploymentId = Get-DeploymentIdFromResponse $response
        $state.deploymentId = $deploymentId
        $expectedBuild = if ($previousBuild -ceq 'manual-baseline') { '' } else { $previousBuild }
        $verdict = Wait-Function $before '' $expectedMd5 $expectedBuild $kuduNow.StateBlob
        $ok = ($verdict.Verdict -eq 'Healthy')
        if (-not $ok) { Write-Output "rollback verify failed: $(Remove-CdSensitiveText -Text $verdict.Reason)" }
    } catch {
        Write-Output "##vso[task.logissue type=error]rollback stopped by an error: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
    }
    $state.result = if ($ok) { 'RolledBack' } else { 'RollbackFailed' }
    Write-FunctionRecords
    Set-StepOutput 'result' $state.result
    Set-StepOutput 'executed' 'True'
    if ($ok) { Write-Output "Rollback finished: the function app runs the previous package (build $previousBuild)."; exit 0 }
    Write-Output '##vso[task.logissue type=error]ROLLBACK FAILED'
    Write-Output "  function app state: checks deploy=$($state.checks.deploy) host=$($state.checks.host) functions=$($state.checks.functions) version=$($state.checks.version)"
    if ($previousBuild -ceq 'manual-baseline') {
        Write-Output '  fix by hand: the previous package was a manual deploy; restore the last manual zip by hand (the pipeline has no build id for it)'
    } else {
        Write-Output "  fix by hand: run the pipeline with redeployFunctionBuild = $previousBuild"
    }
    exit 1
}

# =====================================================================================================================
# Deploy / Redeploy. 1. Preflight (done above), 2. capture the previous package, 3. decide. Everything up to here reads only.
$zipPath = if ([string]::IsNullOrEmpty($packageDir)) { '' } else { Join-Path $packageDir 'function.zip' }
$infoPath = if ([string]::IsNullOrEmpty($packageDir)) { '' } else { Join-Path $packageDir 'function.json' }
if ($zipPath -eq '' -or -not (Test-Path -LiteralPath $zipPath) -or -not (Test-Path -LiteralPath $infoPath)) { Stop-Validation 'PACKAGE_DIR must hold function.zip and function.json. Nothing was changed.' }
try {
    $infoRaw = Get-Content -Raw -LiteralPath $infoPath | ConvertFrom-Json
    $info = New-PackageInfo -BuildId ([string]$infoRaw.buildId) -Commit ([string]$infoRaw.commit) -Sha256 ([string]$infoRaw.sha256) -Md5Base64 ([string]$infoRaw.md5Base64) -Size ([long]$infoRaw.size)
    if ($info.buildId -cne $targetBuildId) { throw "function.json is for build $($info.buildId), not for $targetBuildId" }
    if (-not (Compare-PackageMd5 -Actual (Get-Md5OfFile $zipPath) -Expected $info.md5Base64)) { throw 'function.zip does not match function.json' }
    if (-not (Compare-PackageSha256 -Actual (Get-Sha256OfFile $zipPath) -Expected $info.sha256)) { throw 'function.zip does not match the SHA-256 of function.json' }
    if ($mode -eq 'Redeploy' -and -not (Compare-PackageCommit -InfoCommit $info.commit -SourceVersion $expectedCommit)) { throw 'the package is not built from the commit of the requested build' }
} catch {
    Stop-Validation "$($_.Exception.Message). Nothing was changed."
}
$state.targetCommit = $info.commit
$state.targetSha256 = $info.sha256

try {
    $kuduNow = Get-KuduState
    $activeId = $kuduNow.State.ActiveDeploymentId
    if ($activeId -eq '' -or "$activeId.zip" -cnotin $kuduNow.BlobNames) { Stop-Validation 'no previous package, manual restore needed. Nothing was changed.' }
    $previousZip = Join-Path $recordDir 'function-previous.zip'
    $download = Get-PackageBlob "$activeId.zip" $previousZip
    if ($download.StatusCode -ne 200) { Stop-Validation "no previous package, manual restore needed (download answered HTTP $($download.StatusCode)). Nothing was changed." }
    $previousMd5 = Get-Md5OfFile $previousZip
    $previousSha = Get-Sha256OfFile $previousZip
    if ($download.ContentMd5 -ne '' -and -not (Compare-PackageMd5 -Actual $download.ContentMd5 -Expected $previousMd5)) { Stop-Validation 'The downloaded previous package does not match its stored hash. Nothing was changed.' }
    $previousBuild = Read-MarkerFromZip $previousZip
} catch {
    Stop-Validation "cannot capture the previous package: $($_.Exception.Message). Nothing was changed."
}
$state.previousDeploymentId = $activeId
$state.previousBuildId = $previousBuild
$state.previousMd5 = $previousMd5
Write-JsonFile 'function-previous.json' ([ordered]@{ deploymentId = $activeId; buildId = $previousBuild; md5Base64 = $previousMd5; sha256 = $previousSha; size = (Get-Item -LiteralPath $previousZip).Length })
Write-Output "previous package: deployment $activeId, build $previousBuild"

$decision = Get-FunctionDeployVerdict -ActiveBuildId $previousBuild -TargetBuildId $targetBuildId -Mode $(if ($mode -eq 'Redeploy') { 'Redeploy' } else { 'Deploy' })
if ($decision -ne 'Deploy') {
    $state.result = $decision
    $state.skipReason = if ($decision -eq 'AlreadyOnBuild') { 'the target build is already live' } else { 'superseded by a newer build' }
    Write-Output "decision: $decision (live build $previousBuild, target $targetBuildId): nothing is written."
    Write-FunctionRecords
    Set-StepOutput 'result' $decision
    Set-StepOutput 'executed' $(if ($decision -eq 'AlreadyOnBuild') { 'True' } else { 'False' })
    exit 0
}

# 4. The record says "write started" BEFORE the upload, so the Rollback job can always find it (the job also publishes it on failure).
$state.writeStarted = $true
$state.result = 'Failed'
Write-JsonFile 'function-record.json' (New-FunctionRecord -Context @{ runId = $env:BUILD_BUILDID; buildNumber = $env:BUILD_BUILDNUMBER; commit = $env:BUILD_SOURCEVERSION; prId = (([string]$env:PR_ID) -replace '[^0-9]', ''); requestedFor = $env:BUILD_REQUESTEDFOR } -Function $state)

$failed = $true
$exitCode = 1
try {
    Write-Output "publish: build $targetBuildId over build $previousBuild"
    $response = Send-Package $zipPath
    if ($response.PSObject.Properties['Failed'] -and $response.Failed) {
        if ($response.StatusCode -in 400, 401, 403) {
            # The SCM refused the call: nothing was written, so there is nothing to roll back (the role or the token audience is wrong, risk R1).
            $state.writeStarted = $false
            $exitCode = 2
            throw "the SCM refused the publish (HTTP $($response.StatusCode)): $($response.Detail). If this is the first deploy check the role Function Code Deployer (INFRA-016)."
        }
        throw "publish answered HTTP $($response.StatusCode): $($response.Detail)"
    }
    $deploymentId = Get-DeploymentIdFromResponse $response
    $state.deploymentId = $deploymentId
    $verdict = Wait-Function $activeId $deploymentId $info.md5Base64 $targetBuildId $kuduNow.StateBlob
    if ($verdict.Verdict -eq 'Healthy') {
        $state.result = 'Deployed'
        $failed = $false
    } else {
        Write-Output "##vso[task.logissue type=error]Function deploy failed: $(Remove-CdSensitiveText -Text $verdict.Reason)"
    }
} catch {
    Write-Output "##vso[task.logissue type=error]Function deploy stopped: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
} finally {
    Write-FunctionRecords
    Set-StepOutput 'result' $state.result
    Set-StepOutput 'executed' $(if ($failed) { 'False' } else { 'True' })
}
if ($failed) {
    Write-Output '##vso[task.logissue type=error]Function deploy failed. The Rollback job puts the previous package back, then the four apps.'
    exit $exitCode
}
Write-Output "Function deploy finished: the function app runs build $targetBuildId."
exit 0
