param(
    [string]$ArtifactsDir = "",
    [string]$PublishDir = "",
    [string]$Version = "dev",
    [switch]$NoRestore,
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

function Assert-UnderDirectory {
    param(
        [string]$Parent,
        [string]$Child
    )

    $parentFull = [System.IO.Path]::GetFullPath($Parent).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $childFull = [System.IO.Path]::GetFullPath($Child).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (-not $childFull.StartsWith($parentFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use path outside expected directory. Parent=$parentFull Child=$childFull"
    }
}

function Invoke-Process {
    param(
        [string]$FilePath,
        [string[]]$ArgumentList
    )

    Write-Host "$FilePath $($ArgumentList -join ' ')"
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $FilePath $($ArgumentList -join ' ')"
    }
}

function Copy-ReleaseFile {
    param(
        [string]$Source,
        [string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source)) {
        throw "Required release input was not found: $Source"
    }

    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}

function Get-Sha256Hex {
    param([string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hash = $sha256.ComputeHash($stream)
            return [System.BitConverter]::ToString($hash).Replace("-", "").ToLowerInvariant()
        }
        finally {
            $sha256.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifactsRoot = Join-Path $repo "artifacts"

if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "release-package"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir

if (-not $PublishDir) {
    $PublishDir = Join-Path $ArtifactsDir "publish\win-x64"
}

Assert-UnderDirectory -Parent $ArtifactsDir -Child $PublishDir

$packageName = "WinAirReceiver-$Version-win-x64"
$stageDir = Join-Path $ArtifactsDir $packageName
$zipPath = Join-Path $ArtifactsDir "$packageName.zip"
$manifestPath = Join-Path $ArtifactsDir "$packageName-manifest.txt"
$shaPath = Join-Path $ArtifactsDir "$packageName-SHA256SUMS.txt"
$exe = Join-Path $PublishDir "WinAirReceiver.Windows.exe"

if (Test-Path -LiteralPath $stageDir) {
    Remove-Item -LiteralPath $stageDir -Recurse -Force
}

if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

if (-not $SkipPublish) {
    $publishArgs = @{
        PublishDir = $PublishDir
    }

    if ($Version -match '^[0-9]+(\.[0-9]+){1,3}([-+][A-Za-z0-9.-]+)?$') {
        $publishArgs.Version = $Version
    }

    if ($NoRestore) {
        $publishArgs.NoRestore = $true
    }

    & (Join-Path $PSScriptRoot "p1w4-publish-windows.ps1") @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Publish script failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath $exe)) {
    throw "Published exe was not found: $exe"
}

$managedDlls = @(Get-ChildItem -LiteralPath $PublishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
if ($managedDlls.Count -gt 0) {
    throw "Release output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
}

New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
Copy-ReleaseFile -Source $exe -Destination (Join-Path $stageDir "WinAirReceiver.Windows.exe")
Copy-ReleaseFile -Source (Join-Path $repo "LICENSE") -Destination (Join-Path $stageDir "LICENSE.txt")
Copy-ReleaseFile -Source (Join-Path $repo "README.md") -Destination (Join-Path $stageDir "README.md")
Copy-ReleaseFile -Source (Join-Path $repo "README.zh-CN.md") -Destination (Join-Path $stageDir "README.zh-CN.md")
Copy-ReleaseFile -Source (Join-Path $repo "docs\release-notes.md") -Destination (Join-Path $stageDir "release-notes.md")

$forbidden = @(
    ".secrets",
    "raop-key.b64",
    ".jsonl",
    "settings.json"
)

$stagedFiles = @(Get-ChildItem -LiteralPath $stageDir -Recurse -File)
foreach ($file in $stagedFiles) {
    foreach ($token in $forbidden) {
        if ($file.FullName.IndexOf($token, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "Forbidden release package path token '$token' found in staged file path: $($file.FullName)"
        }
    }
}

$stageItems = @(Get-ChildItem -LiteralPath $stageDir | Select-Object -ExpandProperty FullName)
if ($stageItems.Count -eq 0) {
    throw "No files were staged for release packaging: $stageDir"
}

Compress-Archive -LiteralPath $stageItems -DestinationPath $zipPath -CompressionLevel Optimal

$zipHash = Get-Sha256Hex -Path $zipPath
$exeHash = Get-Sha256Hex -Path (Join-Path $stageDir "WinAirReceiver.Windows.exe")

@(
    "$zipHash  $(Split-Path -Leaf $zipPath)",
    "$exeHash  $packageName/WinAirReceiver.Windows.exe"
) | Set-Content -LiteralPath $shaPath -Encoding ASCII

@(
    "PASS",
    "capturedAt=$([DateTimeOffset]::Now.ToString('O'))",
    "version=$Version",
    "packageName=$packageName",
    "zip=$zipPath",
    "sha256=$shaPath",
    "publishDir=$PublishDir",
    "stagedDir=$stageDir",
    "zipSha256=$zipHash",
    "exeSha256=$exeHash",
    "contents=WinAirReceiver.Windows.exe, LICENSE.txt, README.md, README.zh-CN.md, release-notes.md",
    "symbolsExcluded=True",
    "bundledCompatKey=True",
    "secretsExcluded=True"
) | Set-Content -LiteralPath $manifestPath -Encoding ASCII

Write-Host ""
Write-Host "Release package PASS"
Write-Host "Zip: $zipPath"
Write-Host "SHA256: $shaPath"
Write-Host "Manifest: $manifestPath"
