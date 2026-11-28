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
