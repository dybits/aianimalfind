<#
.SYNOPSIS
  Fails when any NuGet package of the solution (direct or transitive) has a known vulnerability.

.DESCRIPTION
  Runs `dotnet list package --vulnerable --include-transitive --format json` and evaluates the JSON, so the gate does
  not depend on the language or wording of the console output. The step also fails closed: a non-zero exit code of
  `dotnet list`, output that is not valid JSON, or any problem reported by the tool (for example an unreachable
  vulnerability feed) is a failure, never a pass.

.PARAMETER Solution
  Solution or project to check.

.PARAMETER JsonFile
  Evaluate an existing report instead of running `dotnet list` (used to test this script, not by CI).
#>
[CmdletBinding()]
param(
    [string] $Solution = 'AIAnimalFind.slnx',
    [string] $JsonFile
)

$ErrorActionPreference = 'Stop'

function Write-PipelineError([string] $message) {
    # Azure Pipelines turns this logging command into an error annotation; elsewhere it is plain text.
    Write-Host "##vso[task.logissue type=error]$message"
}

if ($JsonFile) {
    $raw = Get-Content -Raw -LiteralPath $JsonFile
}
else {
    $raw = (dotnet list $Solution package --vulnerable --include-transitive --format json | Out-String)
    if ($LASTEXITCODE -ne 0) {
        Write-PipelineError "Vulnerability check failed to run (exit code $LASTEXITCODE)."
        exit 1
    }
}

try {
    $report = $raw | ConvertFrom-Json
}
catch {
    Write-PipelineError 'Vulnerability check produced output that is not valid JSON.'
    exit 1
}

$problems = [System.Collections.Generic.List[string]]::new()
$findings = [System.Collections.Generic.List[string]]::new()

foreach ($problem in @($report.problems)) {
    if ($problem) { $problems.Add("$($problem.level): $($problem.text)") }
}

foreach ($project in @($report.projects)) {
    foreach ($problem in @($project.problems)) {
        if ($problem) { $problems.Add("$($project.path): $($problem.level): $($problem.text)") }
    }

    foreach ($framework in @($project.frameworks)) {
        $packages = @($framework.topLevelPackages) + @($framework.transitivePackages)
        foreach ($package in $packages) {
            if ($package -and $package.vulnerabilities) {
                foreach ($vulnerability in @($package.vulnerabilities)) {
                    $findings.Add("$($package.id) $($package.resolvedVersion) [$($vulnerability.severity)] $($vulnerability.advisoryurl)")
                }
            }
        }
    }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host $_ }
    Write-PipelineError 'Vulnerability check reported problems; the result cannot be trusted.'
    exit 1
}

if ($findings.Count -gt 0) {
    $findings | ForEach-Object { Write-Host $_ }
    Write-PipelineError "Vulnerable NuGet packages found ($($findings.Count))."
    exit 1
}

Write-Host 'No vulnerable NuGet packages found.'
