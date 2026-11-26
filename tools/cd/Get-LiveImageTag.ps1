# Prints the image tag the four container apps run now (stdout = the tag only), so a human or the pipeline can pass it to Bicep:
#   AAF_IMAGE_TAG=$(pwsh tools/cd/Get-LiveImageTag.ps1 -ResourceGroup <rg> -AcrName <acr> -NameSuffix <suffix>)
# Stops when the apps run different tags ("apps on mixed tags") or are not bootstrapped. With -AsPipelineVariable the tag is also set as a pipeline variable.
param(
    [Parameter(Mandatory)][string]$ResourceGroup,
    [Parameter(Mandatory)][string]$AcrName,
    [Parameter(Mandatory)][string]$NameSuffix,
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_]{0,40}$')][string]$AsPipelineVariable = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AzCli.ps1')

if ($ResourceGroup -cnotmatch '^[A-Za-z0-9._()-]{1,90}$') { throw 'ResourceGroup is not valid.' }
Assert-AcrName -AcrName $AcrName
$names = Get-CdNames -NameSuffix $NameSuffix

Initialize-AzCli
$images = @()
foreach ($app in $names.Apps) {
    $images += Invoke-AzJson -Arguments @('containerapp', 'show', '--name', $app.Name, '--resource-group', $ResourceGroup, '--query', 'properties.template.containers[0].image', '--output', 'tsv') -Raw
}
$tag = Resolve-LiveTag -Images $images -AcrName $AcrName
if ($AsPipelineVariable -ne '') {
    Write-Output "##vso[task.setvariable variable=$AsPipelineVariable]$tag"
}
Write-Output $tag
