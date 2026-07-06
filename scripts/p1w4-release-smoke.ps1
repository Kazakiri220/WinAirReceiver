param(
    [string]$PublishDir = "",
    [string]$ConfigDir = ""
)

$ErrorActionPreference = "Stop"

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
if (-not $PublishDir) {
    $PublishDir = Join-Path $repo "artifacts\release\win-x64"
}

if (-not $ConfigDir) {
    $ConfigDir = Join-Path $repo "artifacts\release-smoke\config"
}

$exe = Join-Path $PublishDir "WinAirReceiver.Windows.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Error "Published exe was not found: $exe"
}

if (Test-Path -LiteralPath $ConfigDir) {
    Remove-Item -LiteralPath $ConfigDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null

Write-Host "Running release smoke test..."
Write-Host "Exe: $exe"
Write-Host "ConfigDir: $ConfigDir"

$argumentList = @(
    "--smoke",
    "--config-dir",
    "`"$ConfigDir`""
)
$process = Start-Process -FilePath $exe -ArgumentList $argumentList -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode -ne 0) {
    Write-Error "Release smoke failed with exit code $($process.ExitCode)."
}

$resultPath = Join-Path $ConfigDir "smoke-result.txt"
if (-not (Test-Path -LiteralPath $resultPath)) {
    Write-Error "Smoke result file was not created: $resultPath"
}

$result = Get-Content -LiteralPath $resultPath -Raw
if (-not $result.StartsWith("PASS")) {
    Write-Error "Smoke result did not pass: $result"
}

$zipPath = Join-Path $ConfigDir "winaireceiver-smoke-diagnostics.zip"
if (-not (Test-Path -LiteralPath $zipPath)) {
    Write-Error "Smoke diagnostics zip was not created: $zipPath"
}

$managedDlls = @(Get-ChildItem -LiteralPath $PublishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
if ($managedDlls.Count -gt 0) {
    Write-Error "Release output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
}

Write-Host $result
Write-Host "Release smoke PASS"
