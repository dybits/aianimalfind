# Pure decision functions of the continuous deployment pipeline (FEAT-020, ADR-0033).
# Rules for this file: no az call, no network, no file write, no Write-Host of data. Input = strings / JSON, output = objects.
# The thin scripts next to it (Get-ChangedAreas.ps1, Get-LiveImageTag.ps1, Compare-WhatIf.ps1, Deploy-ContainerApps.ps1) call these functions;
# the unit tests (tests/Gateway.UnitTests/ContinuousDeployment) run them through pwsh.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:ImageRepositories = @{ auth = 'auth'; main = 'main'; gateway = 'gateway'; web = 'web' }

# ---------------------------------------------------------------------------------------------------------------------
# Part 1: names, tags, change detection, input validation
# ---------------------------------------------------------------------------------------------------------------------

function Get-CdNames {
    <# Derives the app names and the environment name from the name suffix (for example dev-sdc2). Same templates as infra/main.bicep. #>
    param([Parameter(Mandatory)][string]$NameSuffix)
    if ($NameSuffix -cnotmatch '^[a-z0-9][a-z0-9-]{0,28}[a-z0-9]$') {
        throw "NameSuffix '$NameSuffix' is not valid (lower-case letters, digits and hyphens, 2-30 characters)."
    }
    $apps = @(
        [pscustomobject]@{ Key = 'auth'; Name = "ca-aianimalfind-auth-$NameSuffix"; Repository = 'auth'; Tier = 1; NeedsAlive = $false }
        [pscustomobject]@{ Key = 'main'; Name = "ca-aianimalfind-main-$NameSuffix"; Repository = 'main'; Tier = 1; NeedsAlive = $false }
        [pscustomobject]@{ Key = 'gateway'; Name = "ca-aianimalfind-gw-$NameSuffix"; Repository = 'gateway'; Tier = 2; NeedsAlive = $true }
        [pscustomobject]@{ Key = 'web'; Name = "ca-aianimalfind-web-$NameSuffix"; Repository = 'web'; Tier = 2; NeedsAlive = $true }
    )
    return [pscustomobject]@{
        Environment = "cae-aianimalfind-$NameSuffix"
        Apps        = $apps
    }
}

function Test-ImageTag {
    param([AllowNull()][AllowEmptyString()][string]$Tag)
    return (-not [string]::IsNullOrEmpty($Tag)) -and ($Tag -cmatch '^[0-9]{1,10}$')
}

function Assert-Tag {
    param([AllowNull()][AllowEmptyString()][string]$Tag, [string]$What = 'Image tag')
    if (-not (Test-ImageTag -Tag $Tag)) {
        throw "$What is not valid: only 1 to 10 digits are allowed."
    }
}

function Assert-AcrName {
    param([AllowNull()][AllowEmptyString()][string]$AcrName)
    if ([string]::IsNullOrEmpty($AcrName) -or ($AcrName -cnotmatch '^[a-z0-9]{5,50}$')) {
        throw 'AcrName is not a valid registry name.'
    }
}

function Test-ImageReference {
    <# Accepts only <acr>.azurecr.io/aianimalfind/(auth|main|gateway|web):<digits>. The public placeholder image and any other image is rejected. #>
    param([AllowNull()][AllowEmptyString()][string]$Image, [Parameter(Mandatory)][string]$AcrName)
    Assert-AcrName -AcrName $AcrName
    $pattern = '^' + [regex]::Escape($AcrName) + '\.azurecr\.io/aianimalfind/(auth|main|gateway|web):([0-9]{1,10})$'
    $m = [regex]::Match([string]$Image, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $m.Success) {
        return [pscustomobject]@{ Valid = $false; Repository = $null; Tag = $null }
    }
    return [pscustomobject]@{ Valid = $true; Repository = $m.Groups[1].Value; Tag = $m.Groups[2].Value }
}

function Resolve-LiveTag {
    <# The four apps must run the same registry tag. Returns that tag. #>
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Images, [Parameter(Mandatory)][string]$AcrName)
    if ($Images.Count -ne 4) {
        throw "expected the images of 4 apps, got $($Images.Count)"
    }
    $tags = @()
    foreach ($image in $Images) {
        $ref = Test-ImageReference -Image $image -AcrName $AcrName
        if (-not $ref.Valid) {
            throw 'not bootstrapped: run Bicep run C (an app does not run a registry image of this project)'
        }
        $tags += $ref.Tag
    }
    $distinct = @($tags | Select-Object -Unique)
    if ($distinct.Count -ne 1) {
        throw 'apps on mixed tags: redeploy one tag first'
    }
    return [string]$distinct[0]
}

function Get-ChangedAreas {
    <# Decides what the merge touched. Files = changed paths; Reason = Build.Reason. Returns AppChanged, InfraChanged, Mode (Rollout | Redeploy | None),
       PipelineChanged and (FEAT-023) FunctionChanged, FunctionMode (Deploy | Redeploy | None).
       The four apps do not depend on src/Services/AiAnalysis/ (a test pins that no app project references it); the function does not depend on the rest of src/
       except BuildingBlocks/Contracts. #>
    param(
        [AllowEmptyCollection()][string[]]$Files = @(),
        [Parameter(Mandatory)][string]$Reason,
        [AllowNull()][AllowEmptyString()][string]$RedeployTag = '',
        [bool]$ForceInfra = $false,
        [AllowNull()][AllowEmptyString()][string]$RedeployFunctionBuild = ''
    )
    if (-not [string]::IsNullOrEmpty($RedeployTag)) {
        Assert-Tag -Tag $RedeployTag -What 'redeployTag'
    }
    if (-not [string]::IsNullOrEmpty($RedeployFunctionBuild)) {
        Assert-Tag -Tag $RedeployFunctionBuild -What 'redeployFunctionBuild'
    }
    if ($Reason -eq 'PullRequest') {
        return [pscustomobject]@{ AppChanged = $false; InfraChanged = $false; Mode = 'None'; PipelineChanged = $false; FunctionChanged = $false; FunctionMode = 'None' }
    }
    $appChanged = $false
    $functionChanged = $false
    $infraChanged = $false
    $pipelineChanged = $false
    $rootInputs = @('Directory.Packages.props', 'Directory.Build.props', 'global.json', 'NuGet.config')
    foreach ($raw in $Files) {
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        $file = $raw.Trim().Replace('\', '/')
        $isAiAnalysis = $file -cmatch '^src/Services/AiAnalysis/'
        $isRootInput = $file -cin $rootInputs
        if (($file -cmatch '^src/' -and -not $isAiAnalysis) -or $isRootInput) {
            $appChanged = $true
        }
        if ($isAiAnalysis -or $file -cmatch '^src/BuildingBlocks/Contracts/' -or $isRootInput) {
            $functionChanged = $true
        }
        if ($file -cmatch '^infra/') {
            $infraChanged = $true
        }
        # SEC-020-05: the approver's context (summary, compare step) comes from these files, so a change to them is shown to the approver.
        if ($file -ceq 'azure-pipelines.yml' -or $file -cmatch '^tools/cd/') {
            $pipelineChanged = $true
        }
    }
    $mode = 'None'
    $functionMode = 'None'
    if ($Reason -eq 'Manual') {
        # A manual run deploys only what a parameter names; the two parameters are independent (apps only, function only, or both).
        $appChanged = -not [string]::IsNullOrEmpty($RedeployTag)
        if ($appChanged) { $mode = 'Redeploy' }
        $functionChanged = -not [string]::IsNullOrEmpty($RedeployFunctionBuild)
        if ($functionChanged) { $functionMode = 'Redeploy' }
    } else {
        if ($appChanged) { $mode = 'Rollout' }
        if ($functionChanged) { $functionMode = 'Deploy' }
    }
    if ($ForceInfra) { $infraChanged = $true }
    return [pscustomobject]@{
        AppChanged = $appChanged; InfraChanged = $infraChanged; Mode = $mode; PipelineChanged = $pipelineChanged
        FunctionChanged = $functionChanged; FunctionMode = $functionMode
    }
}

function Get-InfraRequest {
    <# The change-request marker must be one line INFRA-nnn. Unchanged = the marker is not part of the changed files. #>
    param([AllowNull()][AllowEmptyString()][string]$Text, [AllowEmptyCollection()][string[]]$ChangedFiles = @())
    $lines = @(([string]$Text) -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
    if ($lines.Count -ne 1 -or $lines[0] -cnotmatch '^INFRA-[0-9]{3}$') {
        throw 'infra/change-request.txt must hold exactly one line of the form INFRA-nnn.'
    }
    $unchanged = -not (@($ChangedFiles | ForEach-Object { $_.Replace('\', '/') }) -contains 'infra/change-request.txt')
    return [pscustomobject]@{ Id = $lines[0]; Unchanged = $unchanged }
}

function Get-PullRequestId {
    <# Digits only, so the value is safe to print and to use as a file name part. #>
    param([AllowNull()][AllowEmptyString()][string]$Subject)
    $m = [regex]::Match([string]$Subject, '(?:Merge pull request|Merged PR)\s+([0-9]+)')
    if ($m.Success) { return $m.Groups[1].Value }
    return ''
}

function Test-AzCliVersion {
    param([AllowNull()][AllowEmptyString()][string]$Version, [version]$Minimum = [version]'2.76.0')
    $m = [regex]::Match([string]$Version, '^([0-9]+)\.([0-9]+)\.([0-9]+)$')
    if (-not $m.Success) {
        throw 'Azure CLI version could not be read.'
    }
    $v = [version]::new([int]$m.Groups[1].Value, [int]$m.Groups[2].Value, [int]$m.Groups[3].Value)
    if ($v -lt $Minimum) {
        throw "Azure CLI $Version is older than the required $Minimum."
    }
    return $true
}

function Test-AzErrorRetryable {
    <# 429, 5xx, timeouts and transient network errors are retried; 4xx (authorization, validation, not found) never. #>
    param([AllowNull()][AllowEmptyString()][string]$Text)
    $t = [string]$Text
    if ($t -match '(?i)(\b(401|403|404|400|409)\b|AuthorizationFailed|Forbidden|Unauthorized|ResourceNotFound|InvalidTemplate|InvalidParameter|BadRequest)') {
        return $false
    }
    return [bool]($t -match '(?i)(\b429\b|\b5[0-9]{2}\b|too many requests|bad gateway|service unavailable|gateway timeout|timed out|timeout|temporary failure|connection reset|connection aborted)')
}

# ---------------------------------------------------------------------------------------------------------------------
# Part 2: rollout decisions
# ---------------------------------------------------------------------------------------------------------------------

function Compare-ImageTag {
    <# Update | AlreadyOnTag | SkippedNewerLive. Integer comparison (build ids grow); Redeploy bypasses the newer guard. #>
    param(
        [Parameter(Mandatory)][string]$Live,
        [Parameter(Mandatory)][string]$Target,
        [ValidateSet('Rollout', 'Redeploy')][string]$Mode = 'Rollout'
    )
    Assert-Tag -Tag $Live -What 'Live tag'
    Assert-Tag -Tag $Target -What 'Target tag'
    $l = [long]$Live
    $t = [long]$Target
    if ($l -eq $t) { return 'AlreadyOnTag' }
    if ($l -gt $t -and $Mode -ne 'Redeploy') { return 'SkippedNewerLive' }
    return 'Update'
}

function Remove-CdLogCommands {
    <# SEC-020-06: text that comes from Azure is printed to the build log; it must never be read as an Azure Pipelines logging command. #>
    param([AllowNull()][AllowEmptyString()][string]$Text)
    # Repeated until nothing changes, so a marker split around another one ("##vs##vso[o[") cannot re-form (SEC-020-10).
    $current = [string]$Text
    do {
        $previous = $current
        $current = $current -replace '(?i)##\s*(vso)?\s*\[', ''
    } while ($current -ne $previous)
    return $current
}

function Get-CdProperty {
    <# Null-safe property path walk (strict mode throws on missing properties). Array index as [int]. #>
    param($Object, [object[]]$Path)
    $current = $Object
    foreach ($step in $Path) {
        if ($null -eq $current) { return $null }
        if ($step -is [int]) {
            $arr = @($current)
            if ($step -ge $arr.Count) { return $null }
            $current = $arr[$step]
        } elseif ($current -is [System.Collections.IDictionary]) {
            # The scripts build records as hashtables (@{...}); their keys are not PSObject properties (M3 run 20261128.2).
            if (-not $current.Contains([string]$step)) { return $null }
            $current = $current[[string]$step]
        } else {
            $prop = $current.PSObject.Properties[[string]$step]
            if ($null -eq $prop) { return $null }
            $current = $prop.Value
        }
    }
    return $current
}

function ConvertTo-CdCanonical {
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [System.Management.Automation.PSCustomObject]) {
        $names = [string[]]@($Value.PSObject.Properties.Name)
        [Array]::Sort($names, [StringComparer]::Ordinal)
        $o = [ordered]@{}
        foreach ($n in $names) { $o[$n] = ConvertTo-CdCanonical -Value $Value.PSObject.Properties[$n].Value }
        return $o
    }
    if ($Value -is [System.Collections.IEnumerable] -and $Value -isnot [string]) {
        $list = [System.Collections.Generic.List[object]]::new()
        foreach ($item in $Value) { $list.Add((ConvertTo-CdCanonical -Value $item)) }
        return , $list.ToArray()
    }
    return $Value
}

function Get-ConfigFingerprint {
    <# SHA-256 (hex) over the app definition without the image and the revision suffix, so only a configuration change moves it. #>
    param([Parameter(Mandatory)]$AppJson)
    $app = if ($AppJson -is [string]) { $AppJson | ConvertFrom-Json } else { $AppJson | ConvertTo-Json -Depth 40 | ConvertFrom-Json }
    $template = Get-CdProperty -Object $app -Path @('properties', 'template')
    if ($null -ne $template) {
        $template = $template | ConvertTo-Json -Depth 40 | ConvertFrom-Json
        $firstContainer = Get-CdProperty -Object $template -Path @('containers', 0)
        if ($null -ne $firstContainer -and $null -ne $firstContainer.PSObject.Properties['image']) {
            $firstContainer.PSObject.Properties.Remove('image')
        }
        if ($null -ne $template.PSObject.Properties['revisionSuffix']) {
            $template.PSObject.Properties.Remove('revisionSuffix')
        }
    }
    $subject = [pscustomobject]@{
        template   = $template
        ingress    = Get-CdProperty -Object $app -Path @('properties', 'configuration', 'ingress')
        registries = Get-CdProperty -Object $app -Path @('properties', 'configuration', 'registries')
        identity   = Get-CdProperty -Object $app -Path @('identity')
        scale      = Get-CdProperty -Object $app -Path @('properties', 'template', 'scale')
    }
    $json = ConvertTo-CdCanonical -Value $subject | ConvertTo-Json -Depth 40 -Compress
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
    $hash = [System.Security.Cryptography.SHA256]::HashData($bytes)
    return ([System.BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
}

function Get-RevisionVerdict {
    <# Deterministic verdict for one app after an update. Healthy | Pending | Failed, with a reason (no secret, no JSON dump).
       App = az containerapp show (JSON object), Revision = az containerapp revision show of the app's latest revision,
       Fingerprint = value taken before the first write, Alive = last /alive HTTP status of gateway/Web (null = not probed yet). #>
    param(
        [Parameter(Mandatory)]$App,
        [Parameter(Mandatory)]$Revision,
        [Parameter(Mandatory)][string]$TargetImage,
        [Parameter(Mandatory)][string]$Fingerprint,
        [AllowNull()][Nullable[int]]$Alive = $null,
        [switch]$RequireAlive,
        [AllowNull()][AllowEmptyString()][string]$PreviousRevision = ''
    )
    function New-Verdict([string]$Verdict, [string]$Reason) { [pscustomobject]@{ Verdict = $Verdict; Reason = $Reason } }

    $revName = [string](Get-CdProperty -Object $Revision -Path @('name'))
    $prov = [string](Get-CdProperty -Object $Revision -Path @('properties', 'provisioningState'))
    $running = [string](Get-CdProperty -Object $Revision -Path @('properties', 'runningState'))
    $health = [string](Get-CdProperty -Object $Revision -Path @('properties', 'healthState'))
    $image = [string](Get-CdProperty -Object $Revision -Path @('properties', 'template', 'containers', 0, 'image'))
    $latest = [string](Get-CdProperty -Object $App -Path @('properties', 'latestRevisionName'))
    $latestReady = [string](Get-CdProperty -Object $App -Path @('properties', 'latestReadyRevisionName'))

    if ((Get-ConfigFingerprint -AppJson $App) -ne $Fingerprint) {
        return New-Verdict 'Failed' 'configuration changed during the rollout (fingerprint differs)'
    }
    if ($prov -in @('ProvisioningFailed', 'Failed')) {
        return New-Verdict 'Failed' "revision $revName provisioningState=$prov"
    }
    if ($running -in @('ActivationFailed', 'Failed', 'Degraded')) {
        return New-Verdict 'Failed' "revision $revName runningState=$running"
    }
    if (-not [string]::IsNullOrEmpty($PreviousRevision) -and $revName -eq $PreviousRevision) {
        return New-Verdict 'Pending' 'the new revision has not been created yet'
    }
    if ($image -ne $TargetImage) {
        return New-Verdict 'Failed' "revision $revName does not run the target image"
    }
    if ($prov -ne 'Provisioned') {
        return New-Verdict 'Pending' "revision $revName provisioningState=$prov"
    }
    if ($latest -ne $revName -or $latestReady -ne $revName) {
        return New-Verdict 'Pending' "latestReadyRevisionName is $latestReady, waiting for $revName"
    }
    $ready = ($health -eq 'Healthy') -or ($running -in @('Running', 'RunningAtMaxScale', 'ScaledToZero'))
    if (-not $ready) {
        return New-Verdict 'Pending' "revision $revName runningState=$running healthState=$health"
    }
    if ($RequireAlive) {
        if ($null -eq $Alive) { return New-Verdict 'Pending' '/alive not probed yet' }
        if ($Alive -ne 200) { return New-Verdict 'Pending' "/alive answered $Alive" }
    }
    return New-Verdict 'Healthy' "revision $revName is ready"
}

$script:AllowedResults = @('Updated', 'AlreadyOnTag', 'SkippedNewerLive', 'RolledBack', 'RollbackFailed', 'Failed', 'NotStarted')

function New-DeployRecord {
    <# Builds the record from NAMED fields only: nothing else of the input is copied (no secret can leak through an unrelated property). #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)]$Apps, $Infra = $null)
    function Field($o, [string]$n) { $v = Get-CdProperty -Object $o -Path @($n); if ($null -eq $v) { '' } else { [string]$v } }
    $appRecords = @()
    foreach ($a in @($Apps)) {
        $result = Field $a 'result'
        if ($result -notin $script:AllowedResults) { throw "result '$result' is not allowed" }
        $appRecords += [ordered]@{
            name             = Field $a 'name'
            previousImage    = Field $a 'previousImage'
            targetImage      = Field $a 'targetImage'
            previousRevision = Field $a 'previousRevision'
            newRevision      = Field $a 'newRevision'
            provisioningState = Field $a 'provisioningState'
            runningState     = Field $a 'runningState'
            healthState      = Field $a 'healthState'
            result           = $result
        }
    }
    $record = [ordered]@{
        runId        = Field $Context 'runId'
        buildNumber  = Field $Context 'buildNumber'
        commit       = Field $Context 'commit'
        prId         = Field $Context 'prId'
        requestedFor = Field $Context 'requestedFor'
        mode         = Field $Context 'mode'
        startedAt    = Field $Context 'startedAt'
        finishedAt   = Field $Context 'finishedAt'
        apps         = $appRecords
    }
    if ($null -ne $Infra) {
        $record['infraRequest'] = Field $Infra 'infraRequest'
        $record['whatIfSummary'] = Field $Infra 'whatIfSummary'
        $record['deploymentName'] = Field $Infra 'deploymentName'
    }
    return [pscustomobject]$record
}

function ConvertTo-DeploySummary {
    param([Parameter(Mandatory)]$Record)
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("## Deploy $($Record.mode) - run $($Record.runId)")
    $lines.Add('')
    $lines.Add("Commit $($Record.commit), PR $($Record.prId), requested by $($Record.requestedFor)")
    $lines.Add('')
    $lines.Add('| App | Old tag | New tag | Revision | Result |')
    $lines.Add('|---|---|---|---|---|')
    foreach ($a in @($Record.apps)) {
        $old = ([string]$a.previousImage -split ':')[-1]
        $new = ([string]$a.targetImage -split ':')[-1]
        $lines.Add("| $($a.name) | $old | $new | $($a.newRevision) | $($a.result) |")
    }
    if ($null -ne $Record.PSObject.Properties['infraRequest']) {
        $lines.Add('')
        $lines.Add("Infrastructure: $($Record.infraRequest), deployment $($Record.deploymentName), what-if $($Record.whatIfSummary)")
    }
    return ($lines -join "`n")
}

# ---------------------------------------------------------------------------------------------------------------------
# Part 3: what-if
# ---------------------------------------------------------------------------------------------------------------------

function Get-WhatIfChanges {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Json)
    try { $doc = $Json | ConvertFrom-Json } catch { throw 'what-if output is not valid JSON' }
    if ($null -eq $doc -or $doc -isnot [System.Management.Automation.PSCustomObject]) { throw 'what-if output has no object root' }
    $changes = Get-CdProperty -Object $doc -Path @('changes')
    if ($null -eq $changes) { return , @() }
    $result = @()
    foreach ($c in @($changes)) {
        $result += [pscustomobject]@{
            ResourceId = [string](Get-CdProperty -Object $c -Path @('resourceId'))
            ChangeType = [string](Get-CdProperty -Object $c -Path @('changeType'))
            After      = [string](ConvertTo-Json -InputObject (Get-CdProperty -Object $c -Path @('after')) -Depth 30 -Compress)
        }
    }
    return , $result
}

function Get-WhatIfSummary {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Json)
    $changes = Get-WhatIfChanges -Json $Json
    $count = { param($t) @($changes | Where-Object { $_.ChangeType -eq $t }).Count }
    return [pscustomobject]@{
        Create   = & $count 'Create'
        Modify   = & $count 'Modify'
        Delete   = & $count 'Delete'
        NoChange = & $count 'NoChange'
        Ignore   = & $count 'Ignore'
        Deploy   = & $count 'Deploy'
        Deletes  = @($changes | Where-Object { $_.ChangeType -eq 'Delete' } | ForEach-Object { $_.ResourceId })
    }
}

function Get-WhatIfSensitiveChanges {
    <# Changes the approver must see (S2, SEC-020-02): a change of a federated credential, role definition, role assignment or lock; any change whose
       after-state names one of the pipeline identities (attaching it to new compute); and any Create of an identity, a federated credential or a deployment script. #>
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Json)
    $changes = Get-WhatIfChanges -Json $Json
    return , @($changes | Where-Object {
            $_.ChangeType -notin @('NoChange', 'Ignore') -and (
                $_.ResourceId -match '(?i)/(federatedIdentityCredentials|roleDefinitions|roleAssignments|locks)/' -or
                $_.After -match '(?i)id-aianimalfind-pipeline-' -or
                ($_.ChangeType -eq 'Create' -and $_.ResourceId -match '(?i)/(userAssignedIdentities|federatedIdentityCredentials|deploymentScripts)/')
            )
        })
}

function Compare-WhatIfPlan {
    <# Equal when the sets of (resourceId lower-cased, changeType) over Create/Modify/Delete/Deploy are equal. NoChange and Ignore are noise. #>
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Plan, [Parameter(Mandatory)][AllowEmptyString()][string]$Current)
    $toSet = {
        param($json)
        $all = Get-WhatIfChanges -Json $json
        @($all | Where-Object { $_.ChangeType -in @('Create', 'Modify', 'Delete', 'Deploy') } |
                ForEach-Object { '{0} {1}' -f $_.ChangeType, $_.ResourceId.ToLowerInvariant() } | Sort-Object -Unique)
    }
    $a = @(& $toSet $Plan)
    $b = @(& $toSet $Current)
    $differences = @()
    foreach ($x in $a) { if ($x -notin $b) { $differences += "- in plan only: $x" } }
    foreach ($x in $b) { if ($x -notin $a) { $differences += "+ in current only: $x" } }
    return [pscustomobject]@{ Equal = ($differences.Count -eq 0); Differences = $differences }
}
