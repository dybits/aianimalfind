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
        Environment         = "cae-aianimalfind-$NameSuffix"
        Apps                = $apps
        # FEAT-023 (ADR-0035): same templates as infra/main.bicep (aiFunctionName, aiHostStorageName, aiSystemTopicName, subscriptionName)
        FunctionApp         = "func-aianimalfind-$NameSuffix"
        HostStorage         = 'stfnaianimalfind' + ($NameSuffix -replace '-', '')
        DeploymentContainer = 'deploymentpackage'
        SystemTopic         = "evgt-aianimalfind-st-$NameSuffix"
        EventSubscription   = "evgs-aianimalfind-listingstate-$NameSuffix"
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
       PipelineChanged, (FEAT-023) FunctionChanged, FunctionMode (Deploy | Redeploy | None) and (FEAT-024) MigrationDatabases.
       MigrationDatabases (string, comma separated, fixed order) = the databases whose migrations step 0 of the rollout applies: auth,main when the
       apps roll out (Mode = Rollout), plus ai when the function deploys (FunctionMode = Deploy). Empty for Redeploy, None and pull requests:
       a redeploy never moves the schema (ADR-0036, Gate 2 Q2 a).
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
        return [pscustomobject]@{ AppChanged = $false; InfraChanged = $false; Mode = 'None'; PipelineChanged = $false; FunctionChanged = $false; FunctionMode = 'None'; MigrationDatabases = '' }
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
        # FEAT-024 (SEC-020-05): the migration tool classifies what needs the schema gate, so a change to it is shown to the approver too.
        if ($file -ceq 'azure-pipelines.yml' -or $file -cmatch '^tools/cd/' -or $file -cmatch '^tools/AIAnimalFind\.Migrator/') {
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
    $migrationDatabases = @()
    if ($mode -eq 'Rollout') { $migrationDatabases += @('auth', 'main') }
    if ($functionMode -eq 'Deploy') { $migrationDatabases += 'ai' }
    return [pscustomobject]@{
        AppChanged = $appChanged; InfraChanged = $infraChanged; Mode = $mode; PipelineChanged = $pipelineChanged
        FunctionChanged = $functionChanged; FunctionMode = $functionMode; MigrationDatabases = ($migrationDatabases -join ',')
    }
}

function Get-SchemaRollbackLine {
    <# FEAT-024 (BR-3): the line the rollback summary shows about the schema. Record = the parsed migration-record.json of the Rollout job (or $null).
       Named fields only (databases[].applied[]); an id that is not <14 digits>_<name> is dropped, so the line never carries free text. Logs nothing. #>
    param([AllowNull()]$Record)
    $ids = [System.Collections.Generic.List[string]]::new()
    foreach ($database in @(Get-CdProperty -Object $Record -Path @('databases'))) {
        foreach ($id in @(Get-CdProperty -Object $database -Path @('applied'))) {
            $text = [string]$id
            if ($text -cmatch '^[0-9]{14}_[A-Za-z0-9_]{1,100}$') { $ids.Add($text) }
        }
    }
    if ($ids.Count -eq 0) { return 'Schema: no migration was applied in this run' }
    return "Schema: not rolled back (BR-3); applied in this run: $($ids -join ', ')"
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

# ---------------------------------------------------------------------------------------------------------------------
# Part 5: Function App (FEAT-023, ADR-0035). Same rules as above: pure, no az, no network, no file write.
# ---------------------------------------------------------------------------------------------------------------------

$script:FunctionRequired = @('ListingStateTrigger', 'DailyMaintenance')
$script:FunctionResults = @('Deployed', 'AlreadyOnBuild', 'SkippedNewerLive', 'Skipped', 'RolledBack', 'RollbackFailed', 'Failed', 'NotStarted')
$script:ManualBaseline = 'manual-baseline'

function Assert-BuildId {
    param([AllowNull()][AllowEmptyString()][string]$BuildId, [string]$What = 'Build id')
    Assert-Tag -Tag $BuildId -What $What
}

function Remove-CdSensitiveText {
    <# Free text that reaches a record, summary or log: no logging command, no URL query, no token, no key=value secret. #>
    param([AllowNull()][AllowEmptyString()][string]$Text)
    $t = Remove-CdLogCommands -Text $Text
    $t = $t -replace '(?i)(https?://[^\s?"<>]*)\?[^\s"<>]*', '$1'
    $t = $t -replace 'eyJ[A-Za-z0-9_-]{8,}(\.[A-Za-z0-9_-]*){1,2}', '[token]'
    $t = $t -replace '(?i)\b(sig|token|key|password|secret|code|authorization)\s*[=:]\s*\S+', '$1=[removed]'
    $t = $t -replace '(?i)bearer\s+\S+', 'bearer [removed]'
    return $t
}

function Test-AllowedHost {
    <# The only requests the CD scripts may send with a bearer token, per method (SEC-023-03):
         POST      the SCM site: exactly /api/publish?RemoteBuild=false&Deployer=aianimalfind-cd
         GET/HEAD  the deploymentpackage container of the host storage: the container list (restype=container&comp=list&prefix=<safe>) and /<container>/<name>
       Everything else is refused (nothing is read from or posted to any other SCM path, no write to storage). https only, default port, no user info,
       no fragment, no dot segments, no SAS query. ARM reads go through Invoke-AzRest (GET, exact path list), not through here. #>
    param([AllowNull()][AllowEmptyString()][string]$Uri, [Parameter(Mandatory)][string]$NameSuffix, [Parameter(Mandatory)][ValidateSet('GET', 'HEAD', 'POST')][string]$Method)
    $names = Get-CdNames -NameSuffix $NameSuffix
    $raw = [string]$Uri
    if ([string]::IsNullOrEmpty($raw) -or $raw -match '[\s\\@#]' -or $raw -match '(?i)%2e|%2f|%5c|%00' -or $raw -match '(^|/)\.\.?(/|\?|$)') { return $false }
    $u = $null
    if (-not [uri]::TryCreate($raw, [System.UriKind]::Absolute, [ref]$u)) { return $false }
    if ($u.Scheme -ne 'https' -or -not $u.IsDefaultPort -or -not [string]::IsNullOrEmpty($u.UserInfo) -or -not [string]::IsNullOrEmpty($u.Fragment)) { return $false }
    if ($u.Query -match '(?i)(^|[?&])(sig|sv|se|sp|sr|sas|token|key|code)=') { return $false }
    # query as a map; a repeated key is refused
    $query = @{}
    foreach ($pair in @($u.Query.TrimStart('?') -split '&' | Where-Object { $_ -ne '' })) {
        $kv = $pair -split '=', 2
        if ($query.ContainsKey($kv[0])) { return $false }
        $query[$kv[0]] = if ($kv.Count -gt 1) { $kv[1] } else { '' }
    }
    $hostName = $u.Host.ToLowerInvariant()
    $scm = "$($names.FunctionApp).scm.azurewebsites.net"
    $blob = "$($names.HostStorage).blob.core.windows.net"
    if ($hostName -ceq $scm) {
        if ($Method -ne 'POST' -or $u.AbsolutePath -cne '/api/publish') { return $false }
        return ($query.Count -eq 2 -and $query['RemoteBuild'] -ceq 'false' -and $query['Deployer'] -ceq 'aianimalfind-cd')
    }
    if ($hostName -ceq $blob) {
        if ($Method -notin @('GET', 'HEAD')) { return $false }
        $container = [regex]::Escape($names.DeploymentContainer)
        if ($u.AbsolutePath -ceq "/$($names.DeploymentContainer)") {
            return ($Method -eq 'GET' -and $query.Count -eq 3 -and $query['restype'] -ceq 'container' -and $query['comp'] -ceq 'list' -and $query.ContainsKey('prefix') -and $query['prefix'] -cmatch '^[A-Za-z0-9._-]*$')
        }
        return ($query.Count -eq 0 -and $u.AbsolutePath -cmatch ('^/' + $container + '/[A-Za-z0-9._-]+$'))
    }
    return $false
}

function Test-ScmHost {
    <# Picks the Repository host from the site's hostNameSslStates and checks it belongs to this site. Returns the host name or throws. #>
    param([AllowNull()]$HostNameSslStates, [Parameter(Mandatory)][string]$SiteName)
    $candidates = @(@($HostNameSslStates) | Where-Object { $null -ne $_ -and [string](Get-CdProperty -Object $_ -Path @('hostType')) -eq 'Repository' })
    if ($candidates.Count -ne 1) { throw 'the SCM host of the function app could not be determined' }
    $name = ([string](Get-CdProperty -Object $candidates[0] -Path @('name'))).ToLowerInvariant()
    if ($name -cnotmatch ('^' + [regex]::Escape($SiteName.ToLowerInvariant()) + '\.scm\.azurewebsites\.net$')) {
        throw 'the SCM host of the function app is not the scm.azurewebsites.net host of this site'
    }
    return $name
}

function Get-KuduStateBlobName {
    <# Exactly one kudu-state-*.json in the container, else an error (the format is undocumented: doubt = red before any write). #>
    param([AllowEmptyCollection()][AllowNull()][string[]]$BlobNames)
    $found = @(@($BlobNames) | Where-Object { $_ -cmatch '^kudu-state-[A-Za-z0-9._-]+\.json$' })
    if ($found.Count -ne 1) { throw 'cannot find the active deployment (expected exactly one kudu-state file)' }
    return [string]$found[0]
}

function ConvertFrom-BlobListXml {
    <# Blob names of a List Blobs response (XML). DTD processing is prohibited. #>
    param([AllowNull()][AllowEmptyString()][string]$Xml)
    $text = ([string]$Xml).TrimStart([char]0xFEFF)
    if ([string]::IsNullOrWhiteSpace($text)) { return , @() }
    $settings = [System.Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $doc = [System.Xml.XmlDocument]::new()
    try {
        $reader = [System.Xml.XmlReader]::Create([System.IO.StringReader]::new($text), $settings)
        try { $doc.Load($reader) } finally { $reader.Dispose() }
    } catch {
        throw 'the blob list is not valid XML'
    }
    $names = @($doc.SelectNodes('//Blobs/Blob/Name') | ForEach-Object { [string]$_.InnerText })
    return , $names
}

function ConvertFrom-KuduState {
    <# ActiveDeploymentId, LatestDeploymentId and Status (case-insensitive); everything else is ignored. Missing field = ''. #>
    param([AllowNull()][AllowEmptyString()][string]$Json)
    $text = ([string]$Json).TrimStart([char]0xFEFF).Trim()
    if ([string]::IsNullOrEmpty($text)) { throw 'cannot read the active deployment (empty state)' }
    try { $doc = $text | ConvertFrom-Json } catch { throw 'cannot read the active deployment (state is not JSON)' }
    if ($null -eq $doc -or $doc -isnot [System.Management.Automation.PSCustomObject]) { throw 'cannot read the active deployment (state is not an object)' }
    $read = {
        param($name, [bool]$isId)
        $v = Get-CdProperty -Object $doc -Path @($name)
        $v = if ($null -eq $v) { '' } else { [string]$v }
        if ($isId -and $v -ne '' -and $v -cnotmatch '^[A-Za-z0-9-]{1,64}$') { throw "cannot read the active deployment ($name is not an id)" }
        if (-not $isId -and $v.Length -gt 64) { $v = $v.Substring(0, 64) }
        return $v
    }
    return [pscustomobject]@{
        ActiveDeploymentId = (& $read 'ActiveDeploymentId' $true)
        LatestDeploymentId = (& $read 'LatestDeploymentId' $true)
        Status             = (Remove-CdSensitiveText -Text (& $read 'Status' $false))
    }
}

function Get-PackageIdentity {
    <# aianimalfind-build.json text -> buildId, or manual-baseline when the marker is absent or not valid. #>
    param([AllowNull()][AllowEmptyString()][string]$MarkerText)
    $text = ([string]$MarkerText).TrimStart([char]0xFEFF).Trim()
    if ($text -eq '') { return $script:ManualBaseline }
    try { $doc = $text | ConvertFrom-Json } catch { return $script:ManualBaseline }
    if ($doc -isnot [System.Management.Automation.PSCustomObject]) { return $script:ManualBaseline }
    $id = Get-CdProperty -Object $doc -Path @('buildId')
    if ($null -eq $id -or -not (Test-ImageTag -Tag ([string]$id))) { return $script:ManualBaseline }
    return [string]$id
}

function Compare-PackageMd5 {
    <# Base64 Content-MD5 of the active blob against the expected one. Case-sensitive (base64 is). #>
    param([AllowNull()][AllowEmptyString()][string]$Actual, [AllowNull()][AllowEmptyString()][string]$Expected)
    $pattern = '^[A-Za-z0-9+/]{22}==$'
    if ([string]$Actual -cnotmatch $pattern -or [string]$Expected -cnotmatch $pattern) { return $false }
    return ([string]$Actual -ceq [string]$Expected)
}

function Compare-PackageSha256 {
    <# Lower-case hex SHA-256 of the zip against the recorded one (SEC-023-04: the release gate; MD5 stays only for the Content-MD5 comparison with the blob). #>
    param([AllowNull()][AllowEmptyString()][string]$Actual, [AllowNull()][AllowEmptyString()][string]$Expected)
    if ([string]$Actual -cnotmatch '^[0-9a-f]{64}$' -or [string]$Expected -cnotmatch '^[0-9a-f]{64}$') { return $false }
    return ([string]$Actual -ceq [string]$Expected)
}

function Read-BoundedText {
    <# SEC-023-05: reads at most MaxChars characters from a stream, whatever the stream says about its own length. Returns $null when there is more. #>
    param([Parameter(Mandatory)][System.IO.Stream]$Stream, [int]$MaxChars = 65536)
    $reader = [System.IO.StreamReader]::new($Stream)
    try {
        $buffer = [char[]]::new($MaxChars + 1)
        $total = 0
        while ($total -lt $buffer.Length) {
            $n = $reader.Read($buffer, $total, $buffer.Length - $total)
            if ($n -le 0) { break }
            $total += $n
        }
        if ($total -gt $MaxChars) { return $null }
        return [string]::new($buffer, 0, $total)
    } finally {
        $reader.Dispose()
    }
}

function Test-PackageSizeAllowed {
    <# SEC-023-05: a package download is refused when the size is unknown (-1 / empty), zero or above the cap (default 300 MB; the real package is about 38 MB). #>
    param([AllowNull()]$Length, [long]$MaxBytes = 314572800)
    $parsed = [long]0
    if ($null -eq $Length -or -not [long]::TryParse([string]$Length, [ref]$parsed)) { return $false }
    return ($parsed -gt 0 -and $parsed -le $MaxBytes)
}

function Test-FunctionPublishRetryable {
    <# 5xx, 429 and 409 "deployment in progress" are retried (twice); everything else is final. #>
    param([int]$StatusCode, [AllowNull()][AllowEmptyString()][string]$Body = '')
    if ($StatusCode -ge 500 -and $StatusCode -le 599) { return $true }
    if ($StatusCode -eq 429) { return $true }
    return ($StatusCode -eq 409 -and ([string]$Body) -match '(?i)in progress')
}

function New-BuildMarker {
    <# Content of aianimalfind-build.json at the package root (BR-5: no app setting is written, the version travels in the package). #>
    param([Parameter(Mandatory)][string]$BuildId, [Parameter(Mandatory)][string]$Commit, [Parameter(Mandatory)][string]$CreatedUtc)
    Assert-BuildId -BuildId $BuildId
    if ($Commit -cnotmatch '^[0-9a-f]{7,64}$') { throw 'Commit is not a hex commit id.' }
    if ($CreatedUtc -cnotmatch '^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]+Z$') { throw 'CreatedUtc is not a UTC timestamp.' }
    return ([ordered]@{ buildId = $BuildId; commit = $Commit; createdUtc = $CreatedUtc } | ConvertTo-Json -Compress)
}

function New-PackageInfo {
    <# function.json next to function.zip: what the deploy and the verify compare against. #>
    param([Parameter(Mandatory)][string]$BuildId, [Parameter(Mandatory)][string]$Commit, [Parameter(Mandatory)][string]$Sha256, [Parameter(Mandatory)][string]$Md5Base64, [Parameter(Mandatory)][long]$Size)
    Assert-BuildId -BuildId $BuildId
    if ($Commit -cnotmatch '^[0-9a-f]{7,64}$') { throw 'Commit is not a hex commit id.' }
    if ($Sha256 -cnotmatch '^[0-9a-f]{64}$') { throw 'Sha256 is not a lower-case hex hash.' }
    if ($Md5Base64 -cnotmatch '^[A-Za-z0-9+/]{22}==$') { throw 'Md5Base64 is not a base64 MD5.' }
    if ($Size -le 0) { throw 'Size must be positive.' }
    return [pscustomobject][ordered]@{ buildId = $BuildId; commit = $Commit; sha256 = $Sha256; md5Base64 = $Md5Base64; size = $Size }
}

function Get-FunctionDeployVerdict {
    <# Deploy | AlreadyOnBuild | SkippedNewerLive. ActiveBuildId may be a build id, manual-baseline or empty (then the package is replaced).
       Deploy mode never goes back to an older build; Redeploy (a human asked) may. #>
    param(
        [AllowNull()][AllowEmptyString()][string]$ActiveBuildId,
        [Parameter(Mandatory)][string]$TargetBuildId,
        [ValidateSet('Deploy', 'Redeploy')][string]$Mode = 'Deploy'
    )
    Assert-BuildId -BuildId $TargetBuildId -What 'Target build id'
    if (-not (Test-ImageTag -Tag $ActiveBuildId)) { return 'Deploy' }
    $active = [long]$ActiveBuildId
    $target = [long]$TargetBuildId
    if ($active -eq $target) { return 'AlreadyOnBuild' }
    if ($active -gt $target -and $Mode -ne 'Redeploy') { return 'SkippedNewerLive' }
    return 'Deploy'
}

function Get-FunctionVerifyVerdict {
    <# Healthy | Pending | Failed for the function app after a publish. Plain objects in, so the tests build them inline:
       Kudu {ActiveDeploymentId, Status}; DeploymentStatus = ARM deploymentStatus text or empty (best effort, never a failure when unreadable);
       HostStatus {State, Errors[]} or $null; Functions [{Name, IsDisabled}]; version = ActiveMd5 against ExpectedMd5, else ActiveBuildId against ExpectedBuildId.
       Pending = "not yet" (the script keeps polling until its deadline and then fails with the last reason). #>
    param(
        [Parameter(Mandatory)]$Kudu,
        [AllowNull()][AllowEmptyString()][string]$PreviousDeploymentId = '',
        [AllowNull()][AllowEmptyString()][string]$DeploymentId = '',
        [AllowNull()][AllowEmptyString()][string]$DeploymentStatus = '',
        [AllowNull()]$HostStatus = $null,
        [AllowNull()][AllowEmptyCollection()]$Functions = @(),
        [AllowNull()][AllowEmptyString()][string]$ExpectedMd5 = '',
        [AllowNull()][AllowEmptyString()][string]$ActiveMd5 = '',
        [AllowNull()][AllowEmptyString()][string]$ExpectedBuildId = '',
        [AllowNull()][AllowEmptyString()][string]$ActiveBuildId = ''
    )
    $checks = [ordered]@{ deploy = 'Pending'; host = 'Pending'; functions = 'Pending'; version = 'NotChecked' }
    $reasons = [ordered]@{}

    # --- deploy: the new package is the active one and complete ---
    $active = [string](Get-CdProperty -Object $Kudu -Path @('ActiveDeploymentId'))
    $status = [string](Get-CdProperty -Object $Kudu -Path @('Status'))
    $armStatus = [string]$DeploymentStatus
    if ($armStatus -match '(?i)failed$') {
        $checks.deploy = 'Failed'; $reasons.deploy = "deployment status $(Remove-CdSensitiveText -Text $armStatus)"
    } elseif ($status -match '(?i)fail') {
        $checks.deploy = 'Failed'; $reasons.deploy = "deployment state $(Remove-CdSensitiveText -Text $status)"
    } elseif ([string]::IsNullOrEmpty($active)) {
        $reasons.deploy = 'no active deployment is named yet'
    } elseif (-not [string]::IsNullOrEmpty($DeploymentId) -and $active -cne $DeploymentId) {
        $reasons.deploy = 'the new deployment is not the active one yet'
    } elseif ([string]::IsNullOrEmpty($DeploymentId) -and $active -ceq [string]$PreviousDeploymentId) {
        $reasons.deploy = 'the active deployment has not changed yet'
    } elseif ($status -match '(?i)(progress|pending|building|deploying|starting|queued)') {
        $reasons.deploy = "deployment state $(Remove-CdSensitiveText -Text $status)"
    } elseif ($armStatus -ne '' -and $armStatus -cne 'RuntimeSuccessful') {
        $reasons.deploy = "deployment status $(Remove-CdSensitiveText -Text $armStatus)"
    } else {
        $checks.deploy = 'Passed'
    }

    # --- version: only meaningful once the new package is the active one ---
    if ($checks.deploy -eq 'Passed') {
        # Equal Content-MD5 = the package that was built. Absent or different MD5 is not a failure by itself (the platform may re-pack the zip):
        # then the build marker inside the active package decides; it fails only when it is missing or names another build.
        $md5Equal = (-not [string]::IsNullOrEmpty($ExpectedMd5)) -and (-not [string]::IsNullOrEmpty($ActiveMd5)) -and (Compare-PackageMd5 -Actual $ActiveMd5 -Expected $ExpectedMd5)
        $md5Known = (-not [string]::IsNullOrEmpty($ExpectedMd5)) -and (-not [string]::IsNullOrEmpty($ActiveMd5))
        if ($md5Equal) {
            $checks.version = 'Passed'
        } elseif ([string]::IsNullOrEmpty($ExpectedBuildId)) {
            $checks.version = 'Failed'
            $reasons.version = if ($md5Known) { 'deployed version mismatch (package hash differs)' } else { 'deployed version cannot be read' }
        } elseif ([string]::IsNullOrEmpty($ActiveBuildId)) {
            $checks.version = 'Failed'; $reasons.version = 'deployed version cannot be read'
        } elseif ($ActiveBuildId -ceq $script:ManualBaseline) {
            $checks.version = 'Failed'; $reasons.version = 'deployed version mismatch (the active package has no build marker)'
        } elseif ($ActiveBuildId -ceq $ExpectedBuildId) {
            $checks.version = 'Passed'
        } else {
            $checks.version = 'Failed'; $reasons.version = "deployed version mismatch (expected build $(Remove-CdSensitiveText -Text $ExpectedBuildId), found $(Remove-CdSensitiveText -Text $ActiveBuildId))"
        }
    }

    # --- host ---
    $state = [string](Get-CdProperty -Object $HostStatus -Path @('State'))
    $errors = @(@(Get-CdProperty -Object $HostStatus -Path @('Errors')) | Where-Object { $null -ne $_ -and [string]$_ -ne '' })
    if ($null -eq $HostStatus -or $state -eq '') {
        $reasons.host = 'host not running (state unknown)'
    } elseif ($state -eq 'Error') {
        $checks.host = 'Failed'; $reasons.host = 'host not running (state Error)'
    } elseif ($state -ne 'Running') {
        $reasons.host = "host not running (state $(Remove-CdSensitiveText -Text $state))"
    } elseif ($errors.Count -gt 0) {
        $first = Remove-CdSensitiveText -Text ([string]$errors[0])
        if ($first.Length -gt 200) { $first = $first.Substring(0, 200) }
        $checks.host = 'Failed'; $reasons.host = "host reports $($errors.Count) error(s): $first"
    } else {
        $checks.host = 'Passed'
    }

    # --- functions: listed and enabled ---
    $list = @(@($Functions) | Where-Object { $null -ne $_ })
    $missing = @()
    $disabled = @()
    foreach ($name in $script:FunctionRequired) {
        $match = @($list | Where-Object { [string](Get-CdProperty -Object $_ -Path @('Name')) -ceq $name })
        if ($match.Count -eq 0) { $missing += $name; continue }
        $isDisabled = Get-CdProperty -Object $match[0] -Path @('IsDisabled')
        if ($isDisabled -eq $true -or [string]$isDisabled -eq 'True') { $disabled += $name }
    }
    if ($disabled.Count -gt 0) {
        $checks.functions = 'Failed'; $reasons.functions = "function disabled: $($disabled -join ', ')"
    } elseif ($missing.Count -gt 0) {
        $reasons.functions = "function missing: $($missing -join ', ')"
    } else {
        $checks.functions = 'Passed'
    }

    $verdict = 'Healthy'
    $reason = 'deployed, host running, functions listed and enabled, version matches'
    $failed = @($checks.Keys | Where-Object { $checks[$_] -eq 'Failed' })
    $pending = @($checks.Keys | Where-Object { $checks[$_] -eq 'Pending' })
    if ($failed.Count -gt 0) {
        $verdict = 'Failed'; $reason = [string]$reasons[$failed[0]]
    } elseif ($pending.Count -gt 0) {
        $verdict = 'Pending'; $reason = [string]$reasons[$pending[0]]
    }
    return [pscustomobject]@{ Verdict = $verdict; Reason = $reason; Checks = [pscustomobject]$checks }
}

function Test-EventGridVerdict {
    <# Ok / Reason for the blob-created event subscription (read only, never the key-revealing getFullUrl). Subscription = the ARM GET document or $null. #>
    param([AllowNull()]$Subscription, [Parameter(Mandatory)][string]$DefaultHostName)
    function New-EgResult([bool]$Ok, [string]$Reason) { [pscustomobject]@{ Ok = $Ok; Reason = $Reason } }
    if ($null -eq $Subscription) { return New-EgResult $false 'the event subscription does not exist' }
    $prov = [string](Get-CdProperty -Object $Subscription -Path @('properties', 'provisioningState'))
    if ($prov -ne 'Succeeded') {
        $hint = if ($prov -eq 'AwaitingManualAction') { ' (the validation handshake is not completed)' } else { '' }
        return New-EgResult $false ("provisioningState is '$(Remove-CdSensitiveText -Text $prov)', expected Succeeded$hint")
    }
    $type = [string](Get-CdProperty -Object $Subscription -Path @('properties', 'destination', 'endpointType'))
    if ($type -ne 'WebHook') { return New-EgResult $false "endpoint type is '$(Remove-CdSensitiveText -Text $type)', expected WebHook" }
    $base = ([string](Get-CdProperty -Object $Subscription -Path @('properties', 'destination', 'properties', 'endpointBaseUrl')))
    $base = ($base -split '\?')[0]
    $expected = "https://$($DefaultHostName.ToLowerInvariant())/runtime/webhooks/blobs"
    if ($base.ToLowerInvariant() -cne $expected) { return New-EgResult $false 'the webhook base URL is not the function app blob webhook' }
    $prefix = [string](Get-CdProperty -Object $Subscription -Path @('properties', 'filter', 'subjectBeginsWith'))
    if (-not $prefix.EndsWith('/containers/listing-state/blobs/', [StringComparison]::Ordinal)) {
        return New-EgResult $false 'the subject filter does not end with /containers/listing-state/blobs/'
    }
    return New-EgResult $true 'subscription is Succeeded, WebHook, targets the function app blob webhook and the listing-state container'
}

function Get-FunctionRollbackPlan {
    <# What the Rollback job does and how the run ends (architecture 1.6). Order: function back, apps back, Event Grid re-check.
       The apps always go back when this run wrote them, even if the function rollback failed (Q2). The result inputs are
       Succeeded | Failed | NotRun and only matter for the outcome. #>
    param(
        [bool]$FunctionWriteStarted,
        [bool]$AppsWritten,
        [ValidateSet('Succeeded', 'Failed', 'NotRun')][string]$FunctionBack = 'NotRun',
        [ValidateSet('Succeeded', 'Failed', 'NotRun')][string]$AppsBack = 'NotRun',
        [ValidateSet('Succeeded', 'Failed', 'NotRun')][string]$EventGridRecheck = 'NotRun'
    )
    $actions = @()
    if ($FunctionWriteStarted) { $actions += 'FunctionBack' }
    if ($AppsWritten) { $actions += 'AppsBack' }
    if ($FunctionWriteStarted) { $actions += 'EventGridRecheck' }
    $results = @{ FunctionBack = $FunctionBack; AppsBack = $AppsBack; EventGridRecheck = $EventGridRecheck }
    $outcome = 'RolledBack'
    $label = 'ROLLED BACK'
    if ($actions.Count -eq 0) {
        $outcome = 'NothingToRollBack'; $label = 'NOTHING TO ROLL BACK'
    } else {
        $failedActions = @($actions | Where-Object { $results[$_] -ne 'Succeeded' })
        if ($failedActions -contains 'FunctionBack') {
            $outcome = 'ROLLBACK FAILED'
        } elseif ($failedActions -contains 'AppsBack') {
            $outcome = if ($actions -contains 'FunctionBack') { 'ROLLBACK INCOMPLETE' } else { 'ROLLBACK FAILED' }
        } elseif ($failedActions.Count -gt 0) {
            $outcome = 'ROLLBACK INCOMPLETE'
        }
        if ($outcome -ne 'RolledBack') { $label = "$outcome - manual action needed" }
    }
    return [pscustomobject]@{ Actions = $actions; Outcome = $outcome; Label = $label; Red = ($outcome -notin @('RolledBack', 'NothingToRollBack')) }
}

function Get-RollbackOutcome {
    <# Maps the raw step results of the Rollback job (step output variables; an unresolved macro or an empty text counts as "did not report") to the plan.
       A step that was planned and did not report RolledBack/Succeeded counts as failed. #>
    param(
        [bool]$FunctionWriteStarted,
        [bool]$AppsWritten,
        [AllowNull()][AllowEmptyString()][string]$FunctionStep = '',
        [AllowNull()][AllowEmptyString()][string]$AppsStep = '',
        [AllowNull()][AllowEmptyString()][string]$EventGridStep = ''
    )
    $map = {
        param([bool]$planned, [string]$value)
        if (-not $planned) { return 'NotRun' }
        if ($value -ceq 'RolledBack' -or $value -ceq 'Succeeded') { return 'Succeeded' }
        return 'Failed'
    }
    $function = & $map $FunctionWriteStarted $FunctionStep
    $apps = & $map $AppsWritten $AppsStep
    $eventGrid = & $map $FunctionWriteStarted $EventGridStep
    return Get-FunctionRollbackPlan -FunctionWriteStarted $FunctionWriteStarted -AppsWritten $AppsWritten -FunctionBack $function -AppsBack $apps -EventGridRecheck $eventGrid
}

function New-FunctionRecord {
    <# Builds the function record from NAMED fields only (same rule as New-DeployRecord). Every free-text field is cleaned. #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)]$Function)
    function Field($o, [string]$n) { $v = Get-CdProperty -Object $o -Path @($n); if ($null -eq $v) { '' } else { Remove-CdSensitiveText -Text ([string]$v) } }
    $result = Field $Function 'result'
    if ($result -cnotin $script:FunctionResults) { throw "result '$result' is not allowed" }
    $checks = Get-CdProperty -Object $Function -Path @('checks')
    $writeStarted = Get-CdProperty -Object $Function -Path @('writeStarted')
    return [pscustomobject][ordered]@{
        runId        = Field $Context 'runId'
        buildNumber  = Field $Context 'buildNumber'
        commit       = Field $Context 'commit'
        prId         = (([string](Get-CdProperty -Object $Context -Path @('prId'))) -replace '[^0-9]', '')
        requestedFor = Field $Context 'requestedFor'
        function     = [ordered]@{
            mode                 = Field $Function 'mode'
            previousDeploymentId = Field $Function 'previousDeploymentId'
            previousBuildId      = Field $Function 'previousBuildId'
            previousMd5          = Field $Function 'previousMd5'
            targetBuildId        = Field $Function 'targetBuildId'
            targetCommit         = Field $Function 'targetCommit'
            targetSha256         = Field $Function 'targetSha256'
            deploymentId         = Field $Function 'deploymentId'
            writeStarted         = ($writeStarted -eq $true -or [string]$writeStarted -eq 'True')
            start                = Field $Function 'start'
            end                  = Field $Function 'end'
            checks               = [ordered]@{
                deploy    = Field $checks 'deploy'
                host      = Field $checks 'host'
                functions = Field $checks 'functions'
                version   = Field $checks 'version'
                eventGrid = Field $checks 'eventGrid'
            }
            result       = $result
            skipReason   = Field $Function 'skipReason'
        }
    }
}

function ConvertTo-FunctionSummary {
    param([Parameter(Mandatory)]$Record)
    $f = $Record.function
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("## Function app $($f.mode) - run $($Record.runId)")
    $lines.Add('')
    $lines.Add("Commit $($Record.commit), PR $($Record.prId), requested by $($Record.requestedFor)")
    $lines.Add('')
    if ($f.result -eq 'Skipped') {
        $lines.Add("Function deploy skipped: $($f.skipReason)")
        return ($lines -join "`n")
    }
    $lines.Add("Build before: $($f.previousBuildId), build after: $($f.targetBuildId), result: $($f.result)")
    if ($f.result -eq 'SkippedNewerLive') { $lines.Add('Superseded by a newer build: nothing was written.') }
    if ($f.result -eq 'AlreadyOnBuild') { $lines.Add('The target build is already live: nothing was written.') }
    $lines.Add('')
    $lines.Add('| Check | Result |')
    $lines.Add('|---|---|')
    foreach ($name in 'deploy', 'host', 'functions', 'version', 'eventGrid') {
        $lines.Add("| $name | $($f.checks.$name) |")
    }
    if ($f.skipReason -ne '') { $lines.Add(''); $lines.Add("Note: $($f.skipReason)") }
    return ($lines -join "`n")
}

function New-AdoBuildUrl {
    <# The one address the provenance check may call: GET <collection>/<project id>/_apis/build/builds/<id>. Everything is validated, nothing is trusted. #>
    param([AllowNull()][AllowEmptyString()][string]$CollectionUri, [AllowNull()][AllowEmptyString()][string]$ProjectId, [AllowNull()][AllowEmptyString()][string]$BuildId)
    if ([string]$CollectionUri -cnotmatch '^https://dev\.azure\.com/[A-Za-z0-9][A-Za-z0-9._-]{0,63}/$') { throw 'the collection address is not an Azure DevOps organisation address' }
    if ([string]$ProjectId -cnotmatch '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$') { throw 'the project id is not valid' }
    Assert-BuildId -BuildId $BuildId -What 'The build id'
    return "$CollectionUri$ProjectId/_apis/build/builds/${BuildId}?api-version=7.1"
}

function Get-FunctionBuildSourceVerdict {
    <# SEC-023-01: a function package may be redeployed only from a finished, successful run of THIS pipeline on main that was not a pull request.
       Build = the ADO build document (parsed JSON). The reason never echoes a value taken from the document. #>
    param([AllowNull()]$Build, [Parameter(Mandatory)][string]$DefinitionId, [Parameter(Mandatory)][string]$BuildId)
    function New-Source([bool]$Ok, [string]$Reason, [string]$Commit = '') { [pscustomobject]@{ Ok = $Ok; Reason = $Reason; SourceVersion = $Commit } }
    Assert-Tag -Tag $DefinitionId -What 'DefinitionId'
    Assert-BuildId -BuildId $BuildId
    if ($null -eq $Build) { return New-Source $false 'the requested build could not be read' }
    if ([string](Get-CdProperty -Object $Build -Path @('id')) -cne $BuildId) { return New-Source $false 'the answer is not the requested build' }
    if ([string](Get-CdProperty -Object $Build -Path @('definition', 'id')) -cne $DefinitionId) { return New-Source $false 'the requested build belongs to another pipeline' }
    if ([string](Get-CdProperty -Object $Build -Path @('sourceBranch')) -cne 'refs/heads/main') { return New-Source $false 'the requested build did not run on main' }
    if ([string](Get-CdProperty -Object $Build -Path @('reason')) -ieq 'pullRequest') { return New-Source $false 'the requested build is a pull request build' }
    if ([string](Get-CdProperty -Object $Build -Path @('status')) -cne 'completed') { return New-Source $false 'the requested build is not completed' }
    if ([string](Get-CdProperty -Object $Build -Path @('result')) -cne 'succeeded') { return New-Source $false 'the requested build did not succeed' }
    $commit = ([string](Get-CdProperty -Object $Build -Path @('sourceVersion'))).ToLowerInvariant()
    if ($commit -cnotmatch '^[0-9a-f]{40}$') { return New-Source $false 'the requested build has no valid commit' }
    return New-Source $true 'the requested build is a successful main build of this pipeline' $commit
}

function Compare-PackageCommit {
    <# The commit inside function.json must be the commit of the verified source run (case-insensitive hex, 40 characters). #>
    param([AllowNull()][AllowEmptyString()][string]$InfoCommit, [AllowNull()][AllowEmptyString()][string]$SourceVersion)
    $a = ([string]$InfoCommit).ToLowerInvariant()
    $b = ([string]$SourceVersion).ToLowerInvariant()
    if ($a -cnotmatch '^[0-9a-f]{40}$' -or $b -cnotmatch '^[0-9a-f]{40}$') { return $false }
    return ($a -ceq $b)
}

function ConvertTo-ResponseText {
    <# The body of an Invoke-WebRequest answer as text. PowerShell gives byte[] (not a string) when the content type is not text, e.g. the
       application/octet-stream of the kudu-state JSON blob; [string] of a byte[] is "123 34 ...", so bytes are decoded as UTF-8 (BOM dropped). #>
    param([AllowNull()]$Content)
    if ($null -eq $Content) { return '' }
    if ($Content -is [byte[]]) { return ([System.Text.Encoding]::UTF8.GetString($Content)).TrimStart([char]0xFEFF) }
    return [string]$Content
}
