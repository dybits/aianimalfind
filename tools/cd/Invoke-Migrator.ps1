# Runs the database migration tool (FEAT-024, ADR-0036) in one of four modes. The one wrapper keeps every $(...) and ${{ }} out of the inline pipeline text.
# Parameters come from the environment (never from script text):
#   MODE          Inspect | Report (CI, no Azure, no network)   Plan | Apply (AzureCLI@2 with sc-aianimalfind-dev-migrate)
#   SCHEMA_DIR    folder that holds migrator/AIAnimalFind.Migrator.dll (the published tool; CI publishes it, SchemaPlan and Rollout download it)
#   OUT_DIR       Inspect, Report, Plan: where the files go (migrations.json, review-<db>.sql, schema-plan.json, pending-<db>.sql, summaries). Default: SCHEMA_DIR
#   DATABASES     Plan, Apply: comma separated subset of auth,main,ai          NAME_SUFFIX  Plan, Apply: for example dev-sdc2 (environment-region+instance)
#   PLAN_FILE     Apply: schema-plan.json of the SchemaPlan stage              APPROVED     Apply: True | False (from the stage graph, not typed)
#   RECORD_DIR    Apply: where migration-record.json goes (default: current directory)
#   COLLECTION_URI, PROJECT_ID, BUILD_ID, SYSTEM_ACCESSTOKEN   Apply: read by the tool itself (run timeline, only when a destructive migration is pending)
# -DryRun validates the parameters and prints the intended steps. It never calls dotnet, git or az, opens no database and needs no sign-in.
# Exit codes are the tool's: 0 ok, 1 failed after a write may have started, 2 failed before any write (validation, guard, refusal).
# Nothing here prints a token, a header or an environment value; the tool signs in with the Azure CLI token of the migrator connection and keeps it in memory.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

$script:ExitValidation = 2

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$(Remove-CdLogCommands -Text $Message)"
    exit $script:ExitValidation
}

function Test-PathText([string]$Value) {
    # One line, no control characters, no wildcard that could widen a path: the value is only ever used as a literal path.
    return (-not [string]::IsNullOrWhiteSpace($Value)) -and ($Value -cnotmatch '[\x00-\x1f]') -and ($Value.Length -le 400)
}

# ---- parameters, validated before anything runs ----
$mode = $env:MODE
if ($mode -cnotin @('Inspect', 'Report', 'Plan', 'Apply')) { Stop-Validation 'MODE must be Inspect, Report, Plan or Apply.' }

$schemaDir = $env:SCHEMA_DIR
if (-not (Test-PathText $schemaDir)) { Stop-Validation 'SCHEMA_DIR is not valid.' }
$outDir = if ([string]::IsNullOrEmpty($env:OUT_DIR)) { $schemaDir } else { $env:OUT_DIR }
if (-not (Test-PathText $outDir)) { Stop-Validation 'OUT_DIR is not valid.' }
$dll = Join-Path (Join-Path $schemaDir 'migrator') 'AIAnimalFind.Migrator.dll'

$databases = ''
$environmentName = ''
$suffixPart = ''
if ($mode -cin @('Plan', 'Apply')) {
    $databases = [string]$env:DATABASES
    if ($databases -cnotmatch '^(auth|main|ai)(,(auth|main|ai))*$') { Stop-Validation 'DATABASES must be a comma separated list of auth, main and ai.' }
    $m = [regex]::Match([string]$env:NAME_SUFFIX, '^([a-z]{3,8})-([a-z]{3}[0-9]{0,2})$')
    if (-not $m.Success) { Stop-Validation 'NAME_SUFFIX is not valid (expected <environment>-<region><instance>, for example dev-sdc2).' }
    $environmentName = $m.Groups[1].Value
    $suffixPart = $m.Groups[2].Value
}

$planFile = ''
$approved = ''
$recordDir = if ([string]::IsNullOrEmpty($env:RECORD_DIR)) { (Get-Location).Path } else { $env:RECORD_DIR }
if ($mode -ceq 'Apply') {
    $planFile = $env:PLAN_FILE
    if (-not (Test-PathText $planFile)) { Stop-Validation 'PLAN_FILE is not valid.' }
    $approved = [string]$env:APPROVED
    if ($approved -cnotin @('True', 'False')) { Stop-Validation 'APPROVED must be True or False.' }
    if (-not (Test-PathText $recordDir)) { Stop-Validation 'RECORD_DIR is not valid.' }
}

# ---- the tool's argument list (an array: nothing is parsed from a string, nothing is evaluated) ----
$arguments = switch ($mode) {
    'Inspect' { @($dll, 'inspect', '--out', $outDir) }
    'Report' { @($dll, 'report', '--base-files', (Join-Path $outDir 'added-files.txt'), '--out', $outDir) }
    'Plan' { @($dll, 'plan', '--databases', $databases, '--out', $outDir, '--env', $environmentName, '--suffix', $suffixPart) }
    'Apply' { @($dll, 'apply', '--plan', $planFile, '--approved', $approved, '--databases', $databases, '--env', $environmentName, '--suffix', $suffixPart, '--record-dir', $recordDir) }
}

if ($DryRun) {
    Write-Output "plan: mode=$mode schemaDir=$schemaDir outDir=$outDir"
    switch ($mode) {
        'Inspect' {
            Write-Output 'plan: inspect (offline): migration ids, verdicts, review SQL, model drift check'
        }
        'Report' {
            Write-Output 'plan: list the files added by this change (git diff HEAD^1..HEAD; empty when there is no parent)'
            Write-Output 'plan: report (offline): new migrations and their verdicts'
        }
        'Plan' {
            Write-Output "plan: open databases $databases (wait up to 5 minutes for a paused database), read the history, write schema-plan.json and pending-<db>.sql"
            Write-Output 'plan: set outputs destructive and pendingCount'
        }
        'Apply' {
            Write-Output "plan: open databases $databases and read the history again, nothing is written yet"
            Write-Output "plan: gate before any write: every pending destructive migration must be in the plan, APPROVED=$approved and the run timeline must show the approval"
            Write-Output 'plan: apply per database in the order auth, main, ai; stop at the first failure; write migration-record.json'
        }
    }
    Write-Output "plan: dotnet $(($arguments | Select-Object -First 2) -join ' ') ..."
    exit 0
}

if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { Stop-Validation 'the migration tool was not found in SCHEMA_DIR (artifact schema).' }
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

if ($mode -ceq 'Report') {
    # A manual run or a commit without a parent still works: the list is empty.
    $added = @()
    git rev-parse --verify --quiet 'HEAD^1' *> $null
    if ($LASTEXITCODE -eq 0) {
        $added = @(git diff --name-only --diff-filter=A 'HEAD^1' 'HEAD')
        if ($LASTEXITCODE -ne 0) { Stop-Validation 'git diff failed.' }
    }
    Set-Content -LiteralPath (Join-Path $outDir 'added-files.txt') -Value $added
}
if ($mode -ceq 'Apply' -and -not (Test-Path -LiteralPath $planFile -PathType Leaf)) { Stop-Validation 'the schema plan (PLAN_FILE) was not found.' }

& dotnet @arguments
exit $LASTEXITCODE
