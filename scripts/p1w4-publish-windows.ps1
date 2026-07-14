param(
    [string]$PublishDir = "",
    [string]$Version = "",
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
if (-not $PublishDir) {
    $PublishDir = Join-Path $repo "artifacts\release\win-x64"
}

$dotnet = Join-Path $repo ".dotnet\dotnet.exe"
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = "dotnet"
}

$project = Join-Path $repo "src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj"
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

$argsList = @(
    "publish",
    $project,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-o", $PublishDir,
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true"
)

if ($NoRestore) {
    $argsList += "--no-restore"
}

if ($Version) {
    $argsList += "-p:Version=$Version"
}

Write-Host "Publishing WinAirReceiver.Windows..."
Write-Host "Output: $PublishDir"
& $dotnet @argsList
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$exe = Join-Path $PublishDir "WinAirReceiver.Windows.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Error "Published exe was not found: $exe"
}

$managedDlls = @(Get-ChildItem -LiteralPath $PublishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
if ($managedDlls.Count -gt 0) {
    Write-Error "Publish output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
}

Write-Host "Published exe: $exe"
