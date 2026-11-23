# Validates the OpenAPI contracts and builds the developer documentation from them.
#
#   1. lint      openapi/*.v1.json against redocly.yaml (the recommended rule set; exceptions are documented there)
#   2. YAML      writes openapi/*.v1.yaml next to the JSON files (the same documents in YAML)
#   3. HTML      builds reference/auth.html and reference/main.html (Redoc); they use the local copy of the Redoc
#                script in reference/ (redoc.standalone.js, MIT), so they open offline from the file system
#
# Usage:  pwsh contracts/build-docs.ps1
# Needs:  Node.js 20+ (npx downloads @redocly/cli on first use). Refresh the JSON first with update-openapi.ps1.
param(
    [string]$RedoclyVersion = '2.11.1'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$cli = "@redocly/cli@$RedoclyVersion"

Write-Host '1/3 Lint'
npx --yes $cli lint --config redocly.yaml
if ($LASTEXITCODE -ne 0) { throw 'The OpenAPI contracts are not valid; see the problems above.' }

Write-Host '2/3 YAML copies'
foreach ($name in 'auth', 'main') {
    npx --yes $cli bundle "openapi/$name.v1.json" --output "openapi/$name.v1.yaml" --ext yaml
    if ($LASTEXITCODE -ne 0) { throw "Writing openapi/$name.v1.yaml failed." }
}

Write-Host '3/3 HTML reference'
New-Item -ItemType Directory -Force 'reference' | Out-Null
foreach ($name in 'auth', 'main') {
    $page = "reference/$name.html"
    npx --yes $cli build-docs "openapi/$name.v1.json" --output $page --title "AIAnimalFind $name API"
    if ($LASTEXITCODE -ne 0) { throw "Building $page failed." }

    # Offline: use the Redoc script stored next to the pages (reference/redoc.standalone.js, MIT) instead of the CDN.
    $html = Get-Content $page -Raw
    $html = [regex]::Replace($html, 'src="https://cdn\.redocly\.com/redoc/v[0-9.]+/bundles/redoc\.standalone\.js"', 'src="redoc.standalone.js"')
    Set-Content $page $html -NoNewline -Encoding utf8
}

Write-Host 'Done: openapi/*.v1.yaml and reference/*.html are up to date.'
