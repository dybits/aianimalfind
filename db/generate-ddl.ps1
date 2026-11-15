# Regenerates db/ddl/auth.sql, db/ddl/main.sql and db/ddl/ai.sql from the EF Core migrations.
# Run from the repository root:  pwsh db/generate-ddl.ps1
# No database and no Azure access are needed: the design-time factories use a placeholder connection string.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Export-Ddl([string]$service, [string]$startup = "$service.Api", [string]$name = $service.ToLowerInvariant()) {
    $infra = Join-Path $root "src/Services/$service/$service.Infrastructure"
    $api = Join-Path $root "src/Services/$service/$startup"
    $out = Join-Path $PSScriptRoot "ddl/$name.sql"

    dotnet ef migrations script -p $infra -s $api -o $out
    if ($LASTEXITCODE -ne 0) { throw "dotnet ef failed for $service" }

    # EF Core runs every statement as its own command. In a script file, a statement that uses a
    # column added earlier in the same batch does not compile, so each statement gets its own batch.
    $text = (Get-Content $out -Raw).TrimStart([char]0xFEFF) -replace "`r`n", "`n"
    $parts = $text -split "\n\s*\n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }
    $lines = foreach ($part in $parts) {
        if ($part -eq 'GO') { continue }
        $body = ($part -replace "\nGO$", '').Trim()
        # EF Core writes BEGIN TRANSACTION directly above the first statement of a migration. CREATE VIEW and
        # CREATE TRIGGER must be first in their batch, so the transaction start gets a batch of its own.
        if ($body.StartsWith("BEGIN TRANSACTION;`n")) {
            'BEGIN TRANSACTION;'
            'GO'
            ''
            $body = $body.Substring("BEGIN TRANSACTION;`n".Length).Trim()
        }
        $body
        'GO'
        ''
    }
    $header = @(
        "-- $service service database: full schema, generated from the EF Core migrations."
        "-- Do not edit by hand. Regenerate with: pwsh db/generate-ddl.ps1"
        "-- Apply to an empty database: sqlcmd -I -b -d <database> -i db/ddl/$name.sql"
        ''
    )
    Set-Content -Path $out -Value ($header + $lines) -Encoding utf8NoBOM
    Write-Host "written $out"
}

Export-Ddl 'Auth'
Export-Ddl 'Main'
Export-Ddl 'AiAnalysis' 'AiAnalysis.Functions' 'ai'
