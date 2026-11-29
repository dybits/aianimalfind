# Packs the published AiAnalysis Function App into one deployable zip (FEAT-023, ADR-0035). No Azure call, no secret, no service connection.
# Parameters come from the environment:
#   PACKAGE_DIR  the dotnet publish output (its contents become the zip root)
#   OUT_DIR      where function.zip and function.json are written (must not be inside PACKAGE_DIR)
#   BUILD_ID     digits (Build.BuildId, the same id as the image tag)       COMMIT  hex commit id (Build.SourceVersion)
# The marker aianimalfind-build.json is written into PACKAGE_DIR BEFORE zipping, so the version travels inside the package (BR-5).
# The zip is built with ZipFile.CreateFromDirectory: it keeps the hidden .azurefunctions folder that the function host needs (Compress-Archive can drop it).
# Exit codes: 0 ok, 2 invalid input or an incomplete package.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CdCommon.ps1')

function Stop-Validation([string]$Message) {
    Write-Output "##vso[task.logissue type=error]$Message"
    exit 2
}

$packageDir = $env:PACKAGE_DIR
$outDir = $env:OUT_DIR
if ([string]::IsNullOrEmpty($packageDir) -or -not (Test-Path -LiteralPath $packageDir -PathType Container)) { Stop-Validation 'PACKAGE_DIR does not exist.' }
if ([string]::IsNullOrEmpty($outDir)) { Stop-Validation 'OUT_DIR is not set.' }
$packageFull = [IO.Path]::GetFullPath($packageDir).TrimEnd('/', '\') + [IO.Path]::DirectorySeparatorChar
$outFull = [IO.Path]::GetFullPath($outDir).TrimEnd('/', '\') + [IO.Path]::DirectorySeparatorChar
if ($outFull.StartsWith($packageFull, [StringComparison]::Ordinal)) { Stop-Validation 'OUT_DIR must not be inside PACKAGE_DIR.' }
if (-not (Test-Path -LiteralPath (Join-Path $packageDir 'host.json'))) { Stop-Validation 'host.json is missing in PACKAGE_DIR: this is not a function app publish output.' }

try {
    $marker = New-BuildMarker -BuildId $env:BUILD_ID -Commit $env:COMMIT -CreatedUtc ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))
} catch {
    Stop-Validation $_.Exception.Message
}
Set-Content -LiteralPath (Join-Path $packageDir 'aianimalfind-build.json') -Value $marker -Encoding utf8NoBOM -NoNewline

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$zip = Join-Path $outDir 'function.zip'
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($packageDir, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# The zip must hold the files the host needs, at its root.
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = @($archive.Entries | ForEach-Object { $_.FullName })
} finally {
    $archive.Dispose()
}
if ('host.json' -notin $entries) { Stop-Validation 'The zip has no host.json at its root.' }
if ('aianimalfind-build.json' -notin $entries) { Stop-Validation 'The zip has no build marker at its root.' }
if (@($entries | Where-Object { $_.StartsWith('.azurefunctions/', [StringComparison]::Ordinal) }).Count -eq 0) {
    Stop-Validation 'The zip has no .azurefunctions folder: the functions would not be indexed.'
}

$bytes = [IO.File]::ReadAllBytes($zip)
$sha256 = ([System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::HashData($bytes)) -replace '-', '').ToLowerInvariant()
$md5 = [Convert]::ToBase64String([System.Security.Cryptography.MD5]::HashData($bytes))
$info = New-PackageInfo -BuildId $env:BUILD_ID -Commit $env:COMMIT -Sha256 $sha256 -Md5Base64 $md5 -Size $bytes.Length
Set-Content -LiteralPath (Join-Path $outDir 'function.json') -Value ($info | ConvertTo-Json) -Encoding utf8NoBOM
Write-Output "function package: build $($env:BUILD_ID), $($bytes.Length) bytes, $($entries.Count) files, sha256 $sha256"
exit 0
