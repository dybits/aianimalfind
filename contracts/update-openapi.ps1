# Downloads the OpenAPI documents from the locally running services (Development) into contracts/openapi.
# Usage: start Auth.Api and Main.Api, then run: pwsh contracts/update-openapi.ps1
param(
    [string]$AuthUrl = 'https://localhost:7101',
    [string]$MainUrl = 'https://localhost:7301'
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot 'openapi'

foreach ($service in @(@{ Name = 'auth'; Url = $AuthUrl }, @{ Name = 'main'; Url = $MainUrl })) {
    $file = Join-Path $target "$($service.Name).v1.json"
    Invoke-WebRequest -Uri "$($service.Url)/openapi/v1.json" -OutFile $file
    $document = Get-Content $file -Raw | ConvertFrom-Json
    Write-Host "$($service.Name): OpenAPI $($document.openapi), $(@($document.paths.PSObject.Properties).Count) paths -> $file"
}
