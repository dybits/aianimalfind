# The only place in tools/cd that calls the Azure CLI (FEAT-020). Dot-sourced by the scripts; not unit-tested (needs Azure), covered by
# structure tests (no bare az elsewhere) and the manual checks of the tech plan.
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

function Write-CdLog {
    <# Logs to stderr so that scripts whose stdout is a value (Get-LiveImageTag.ps1) stay clean. Never pass JSON or secrets here. #>
    param([Parameter(Mandatory)][string]$Message)
    [Console]::Error.WriteLine($Message)
}

function Invoke-AzJson {
    <# Runs az with the given arguments. Retries twice (10 s back-off) on 429/5xx/timeouts, never on 4xx. Returns parsed JSON, or text with -Raw. #>
    param(
        [Parameter(Mandatory)][string[]]$Arguments,
        [switch]$Raw,
        [int]$BackoffSeconds = 10
    )
    $attempt = 0
    while ($true) {
        $attempt++
        $output = & az @Arguments 2>&1
        $code = $LASTEXITCODE
        # stderr lines arrive as ErrorRecords (warnings such as "the behavior of this command has been altered by the following
        # extension"); the value is stdout only, the error text uses both.
        $stdout = (@($output) | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" }) -join "`n"
        $text = (@($output) | ForEach-Object { "$_" }) -join "`n"
        if ($code -eq 0) {
            if ($Raw) { return $stdout.Trim() }
            if ([string]::IsNullOrWhiteSpace($stdout)) { return $null }
            return ($stdout | ConvertFrom-Json)
        }
        if ($attempt -lt 3 -and (Test-AzErrorRetryable -Text $text)) {
            Write-CdLog "az $($Arguments[0]) $($Arguments[1]) failed (attempt $attempt of 3), retrying in $BackoffSeconds s"
            Start-Sleep -Seconds $BackoffSeconds
            continue
        }
        $first = ($text -split "`n" | Where-Object { $_.Trim() -ne '' } | Select-Object -First 1)
        if ($null -eq $first) { $first = 'no output' }
        $first = Remove-CdLogCommands -Text $first
        if ($first.Length -gt 300) { $first = $first.Substring(0, 300) }
        throw "az $($Arguments[0]) $($Arguments[1]) failed with exit code ${code}: $first"
    }
}

function Initialize-AzCli {
    <# Checks the CLI version and installs the containerapp extension. CONTAINERAPP_EXTENSION_VERSION pins it (set after the first successful dry run, M3). #>
    # No --query with a quoted key: az.cmd on Windows drops the quotes. The JSON is parsed here instead.
    $version = [string](Get-CdProperty -Object (Invoke-AzJson -Arguments @('version', '--output', 'json')) -Path @('azure-cli'))
    Test-AzCliVersion -Version $version | Out-Null
    $extensionArgs = @('extension', 'add', '--name', 'containerapp', '--upgrade', '--only-show-errors', '--yes')
    $pinned = $env:CONTAINERAPP_EXTENSION_VERSION
    if (-not [string]::IsNullOrEmpty($pinned)) {
        if ($pinned -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+(b[0-9]+)?$') { throw 'CONTAINERAPP_EXTENSION_VERSION is not a version.' }
        $extensionArgs += @('--version', $pinned)
    } else {
        Write-CdLog 'WARNING: CONTAINERAPP_EXTENSION_VERSION is not set, the containerapp extension is not pinned.'
    }
    Invoke-AzJson -Arguments $extensionArgs -Raw | Out-Null
}

# ---------------------------------------------------------------------------------------------------------------------
# FEAT-023 (ADR-0035): the three thin wrappers of the function deploy. Still the only file that talks to Azure or the network.
# ---------------------------------------------------------------------------------------------------------------------

function Get-AzSubscriptionId {
    <# The id of the subscription the service connection signed in to (needed for ARM paths; never printed). #>
    $id = [string](Get-CdProperty -Object (Invoke-AzJson -Arguments @('account', 'show', '--output', 'json')) -Path @('id'))
    if ($id -cnotmatch '^[0-9a-fA-F-]{36}$') { throw 'the subscription id could not be read' }
    return $id
}

function Invoke-AzRest {
    <# GET only (the method is hard-coded). Only the allow-listed read paths below, none of which reveals a key. Returns parsed JSON; a 404 returns $null with -NullOn404. #>
    param([Parameter(Mandatory)][string]$Url, [switch]$NullOn404)
    # Allow-list of the exact read paths of the function deploy: the site, its functions, its host status, a deployment status, the Event Grid topic and subscription.
    $allowed = '^https://management\.azure\.com/subscriptions/[0-9a-fA-F-]{36}/resourceGroups/[A-Za-z0-9._()-]{1,90}/providers/' +
        '(Microsoft\.Web/sites/[a-z0-9-]{2,60}(/functions|/host/default/properties/status|/deploymentStatus/[A-Za-z0-9-]{1,64})?|' +
        'Microsoft\.EventGrid/systemTopics/[a-z0-9-]{3,60}(/eventSubscriptions/[a-z0-9-]{3,60})?)\?api-version=[0-9a-z.-]{8,30}$'
    if ($Url -cnotmatch $allowed) { throw 'the ARM address is not on the allow-list of the function deploy' }
    try {
        return Invoke-AzJson -Arguments @('rest', '--method', 'get', '--url', $Url, '--output', 'json')
    } catch {
        if ($NullOn404 -and $_.Exception.Message -match '\b404\b|ResourceNotFound|NotFound') { return $null }
        throw
    }
}

function Get-AzAccessToken {
    <# Short-lived Entra token for one of two audiences. Registered as a secret first, never printed, never logged. #>
    param([Parameter(Mandatory)][ValidateSet('https://management.azure.com/', 'https://storage.azure.com/')][string]$Resource)
    $token = Invoke-AzJson -Arguments @('account', 'get-access-token', '--resource', $Resource, '--query', 'accessToken', '--output', 'tsv') -Raw
    if ([string]::IsNullOrWhiteSpace($token) -or $token -match '\s') { throw 'the access token could not be read' }
    [Console]::Out.WriteLine("##vso[task.setsecret]$token")
    return $token
}

function Invoke-BearerRequest {
    <# One HTTPS request with an Authorization: Bearer header, only to the allow-listed addresses (Test-AllowedHost). The header is built here
       and never logged or returned. 4xx/5xx answers are returned as data (the caller applies its retry rule); a network error throws. #>
    param(
        [Parameter(Mandatory)][ValidateSet('GET', 'HEAD', 'POST')][string]$Method,
        [Parameter(Mandatory)][string]$Uri,
        [Parameter(Mandatory)][string]$Token,
        [Parameter(Mandatory)][string]$NameSuffix,
        [string]$InFile = '',
        [string]$ContentType = '',
        [string]$OutFile = '',
        [int]$TimeoutSeconds = 600
    )
    if (-not (Test-AllowedHost -Uri $Uri -NameSuffix $NameSuffix -Method $Method)) { throw 'the address is not on the allow-list of the function deploy' }
    $headers = @{ Authorization = "Bearer $Token" }
    if ($Uri -match '^https://[a-z0-9]+\.blob\.core\.windows\.net/') { $headers['x-ms-version'] = '2023-11-03' }
    $request = @{ Method = $Method; Uri = $Uri; Headers = $headers; SkipHttpErrorCheck = $true; MaximumRedirection = 0; TimeoutSec = $TimeoutSeconds }
    if ($InFile -ne '') { $request['InFile'] = $InFile }
    if ($ContentType -ne '') { $request['ContentType'] = $ContentType }
    if ($OutFile -ne '') { $request['OutFile'] = $OutFile; $request['PassThru'] = $true }
    $response = Invoke-WebRequest @request
    $header = { param($n) if ($response.Headers.ContainsKey($n)) { [string](@($response.Headers[$n])[0]) } else { '' } }
    return [pscustomobject]@{
        StatusCode   = [int]$response.StatusCode
        ContentMd5   = (& $header 'Content-MD5')
        ContentLength = $(if ((& $header 'Content-Length') -match '^[0-9]{1,15}$') { [long](& $header 'Content-Length') } else { [long]-1 })
        Location     = (& $header 'Location')
        DeploymentId = (& $header 'x-ms-deployment-id')
        Body         = if ($OutFile -eq '') { ConvertTo-ResponseText -Content $response.Content } else { '' }
    }
}

function Get-AdoBuild {
    <# SEC-023-01: ONE GET of the build document of the requested run, with the pipeline's own System.AccessToken (passed in by the caller from an
       environment variable). The address is built and validated by New-AdoBuildUrl, so nothing else can be called with this token. The token is
       registered as a secret first and is never logged or returned. Returns the parsed JSON, or $null when the answer is not a JSON build document. #>
    param([Parameter(Mandatory)][string]$CollectionUri, [Parameter(Mandatory)][string]$ProjectId, [Parameter(Mandatory)][string]$BuildId, [Parameter(Mandatory)][string]$AccessToken)
    $uri = New-AdoBuildUrl -CollectionUri $CollectionUri -ProjectId $ProjectId -BuildId $BuildId
    if ([string]::IsNullOrWhiteSpace($AccessToken) -or $AccessToken -match '\s') { throw 'the pipeline access token is not available' }
    [Console]::Out.WriteLine("##vso[task.setsecret]$AccessToken")
    $headers = @{ Authorization = ('Bearer ' + $AccessToken) }
    $response = Invoke-WebRequest -Method GET -Uri $uri -Headers $headers -SkipHttpErrorCheck -MaximumRedirection 0 -TimeoutSec 60
    if ([int]$response.StatusCode -ne 200) { return $null }
    try { return ((ConvertTo-ResponseText -Content $response.Content) | ConvertFrom-Json) } catch { return $null }
}
