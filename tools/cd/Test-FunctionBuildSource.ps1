# Provenance check of a function package that is redeployed by hand (FEAT-023, SEC-023-01). It runs BEFORE the artifact download of redeployFunctionBuild.
# A pull request build or a run of another branch can publish an artifact named function-package, so the requested run id is accepted only when
# Azure DevOps says: it is a run of THIS pipeline definition, on refs/heads/main, not a pull request, completed and succeeded.
# Environment: BUILD_ID (the requested run id, digits), COLLECTION_URI, PROJECT_ID, DEFINITION_ID (System.* values) and SYSTEM_ACCESSTOKEN
# (System.AccessToken, passed through env only: never on a command line, never logged).
# Output: step variable sourceVersion (the commit of that run); Deploy-FunctionApp.ps1 compares function.json with it after the download.
# Exit codes: 0 verified, 2 refused or not verifiable (nothing is written anywhere). The messages never echo a value taken from the answer.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AzCli.ps1')

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$Message"
    exit 2
}

try {
    $url = New-AdoBuildUrl -CollectionUri $env:COLLECTION_URI -ProjectId $env:PROJECT_ID -BuildId $env:BUILD_ID
    Assert-Tag -Tag $env:DEFINITION_ID -What 'DEFINITION_ID'
} catch {
    Stop-Validation "The provenance check input is not valid: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
}

if ($DryRun) {
    Write-Output "plan: GET the build document of run $($env:BUILD_ID) (one call, System.AccessToken from the environment)"
    Write-Output 'plan: require the same pipeline definition, refs/heads/main, not a pull request, completed, succeeded'
    Write-Output 'plan: output sourceVersion for the commit comparison after the download'
    exit 0
}

try {
    $build = Get-AdoBuild -CollectionUri $env:COLLECTION_URI -ProjectId $env:PROJECT_ID -BuildId $env:BUILD_ID -AccessToken $env:SYSTEM_ACCESSTOKEN
    $verdict = Get-FunctionBuildSourceVerdict -Build $build -DefinitionId $env:DEFINITION_ID -BuildId $env:BUILD_ID
} catch {
    Stop-Validation "The requested build could not be verified: $(Remove-CdSensitiveText -Text $_.Exception.Message)"
}
if (-not $verdict.Ok) {
    Stop-Validation "redeployFunctionBuild refused: $($verdict.Reason). Nothing was changed."
}
Write-Output "provenance: run $($env:BUILD_ID) is a successful main build of this pipeline"
Write-Output "##vso[task.setvariable variable=sourceVersion;isOutput=true]$($verdict.SourceVersion)"
exit 0
