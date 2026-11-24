<#
.SYNOPSIS
  Runs every unit test with code coverage and writes an HTML report and a summary (ReportGenerator).

.DESCRIPTION
  1. dotnet test on the solution with coverage.runsettings (coverlet, Cobertura; EF migrations and generated code excluded).
     The browser tests (AIAnimalFind.Web.E2ETests) are skipped without E2E_BASE_URL and add nothing.
  2. ReportGenerator (local tool, .config/dotnet-tools.json) merges the reports of all test projects into one:
     <Output>/index.html (browse by assembly, class and line), <Output>/Summary.md and Summary.txt, and badges.
  3. Prints the line coverage of the business-logic assemblies and fails when one is below -Minimum (default 70 %).

.EXAMPLE
  pwsh tools/coverage.ps1
  pwsh tools/coverage.ps1 -Output artifacts/coverage -Minimum 80
#>
[CmdletBinding()]
param(
    [string] $Output = 'artifacts/coverage-report',
    [int] $Minimum = 70,
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $results = Join-Path $root 'artifacts/coverage-results'
    if (Test-Path $results) { Remove-Item -Recurse -Force $results }

    $testArgs = @('test', 'AIAnimalFind.slnx', '--settings', 'coverage.runsettings', '--collect', 'XPlat Code Coverage', '--results-directory', $results)
    if ($NoBuild) { $testArgs += '--no-build' }
    & dotnet @testArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed ($LASTEXITCODE)." }

    & dotnet tool restore | Out-Null
    & dotnet tool run reportgenerator "-reports:$results/**/coverage.cobertura.xml" "-targetdir:$Output" `
        '-reporttypes:Html;MarkdownSummaryGithub;TextSummary;Badges' '-filefilters:-*\obj\*;-*/obj/*;-*\Migrations\*;-*/Migrations/*' '-title:AIAnimalFind unit-test coverage' '-verbosity:Warning'
    if ($LASTEXITCODE -ne 0) { throw "reportgenerator failed ($LASTEXITCODE)." }

    # Business logic: the Domain and Application layers of Main and AiAnalysis, and Auth's feature handlers (Auth.Api).
    $businessLogic = 'Main.Domain', 'Main.Application', 'AiAnalysis.Domain', 'AiAnalysis.Application', 'Auth.Api'
    $summary = Get-Content (Join-Path $Output 'Summary.txt')
    $failed = @()
    Write-Host ''
    Write-Host 'Business-logic line coverage:'
    foreach ($assembly in $businessLogic) {
        $line = $summary | Where-Object { $_ -match "^$([regex]::Escape($assembly))\s+(\d+(\.\d+)?)%" } | Select-Object -First 1
        if (-not $line) { $failed += "$assembly (not in the report)"; continue }
        $percent = [double]([regex]::Match($line, '(\d+(\.\d+)?)%').Groups[1].Value)
        Write-Host ('  {0,-24} {1,6:N1} %' -f $assembly, $percent)
        if ($percent -lt $Minimum) { $failed += "$assembly ($percent %)" }
    }

    Write-Host ''
    Write-Host "Report: $(Join-Path $Output 'index.html')"
    if ($failed.Count -gt 0) { throw "Below $Minimum %: $($failed -join ', ')" }
}
finally {
    Pop-Location
}
