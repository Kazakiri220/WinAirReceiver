param(
    [string]$ArtifactsDir = "",
    [switch]$NoRestore,
    [switch]$SkipGitDiffCheck
)

$ErrorActionPreference = "Stop"

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action
    )

    Write-Host ""
    Write-Host "==> $Name"
    & $Action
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

function Assert-PublishContentSafe {
    param(
        [string]$Path
    )

    $pathFull = [System.IO.Path]::GetFullPath($Path).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File)
    $unexpected = @($files | Where-Object {
        $relativePath = $_.FullName.Substring($pathFull.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
        $_.Extension -notin @(".exe", ".pdb") -or
        $relativePath -match '(?i)(fixtures?|received|shared|settings|logs?|evidence|\.secrets|token|code|sidecars?)'
    })
    if ($unexpected.Count -gt 0) {
        throw "Published package contains unexpected or sensitive files: $($unexpected.FullName -join ', ')"
    }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifactsRoot = Join-Path $repo "artifacts"
if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "p5w1-release-verify"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir

$dotnet = Join-Path $repo ".dotnet\dotnet.exe"
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = "dotnet"
}

$coreTestsProject = Join-Path $repo "tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj"
$solution = Join-Path $repo "WinAirReceiver.sln"
$solutionOutDir = Join-Path $ArtifactsDir "solution\"
$publishDir = Join-Path $ArtifactsDir "release\win-x64"
$smokeConfigDir = Join-Path $ArtifactsDir "smoke-config"
$resultPath = Join-Path $smokeConfigDir "smoke-result.txt"
$diagnosticsZip = Join-Path $smokeConfigDir "winaireceiver-smoke-diagnostics.zip"
$manifestPath = Join-Path $ArtifactsDir "release-verification.txt"

if (Test-Path -LiteralPath $ArtifactsDir) {
    Remove-Item -LiteralPath $ArtifactsDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

$commonNoRestore = @()
if ($NoRestore) {
    $commonNoRestore += "--no-restore"
}

Invoke-Step "Core smoke tests" {
    Invoke-Process -FilePath $dotnet -ArgumentList (@(
        "run",
        "--project",
        $coreTestsProject
    ) + $commonNoRestore)
}

Invoke-Step "Solution build" {
    Invoke-Process -FilePath $dotnet -ArgumentList (@(
        "build",
        $solution
    ) + $commonNoRestore + @(
        "-p:OutDir=$solutionOutDir"
    ))
}

Invoke-Step "Publish Windows single-file release" {
    $publishArgs = @{
        PublishDir = $publishDir
    }

    if ($NoRestore) {
        $publishArgs.NoRestore = $true
    }

    & (Join-Path $PSScriptRoot "p1w4-publish-windows.ps1") @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Publish script failed with exit code $LASTEXITCODE."
    }
}

Invoke-Step "Published exe smoke" {
    & (Join-Path $PSScriptRoot "p1w4-release-smoke.ps1") -PublishDir $publishDir -ConfigDir $smokeConfigDir
    if ($LASTEXITCODE -ne 0) {
        throw "Release smoke script failed with exit code $LASTEXITCODE."
    }
}

Invoke-Step "Validate smoke diagnostics zip" {
    if (-not (Test-Path -LiteralPath $diagnosticsZip)) {
        throw "Smoke diagnostics zip was not created: $diagnosticsZip"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($diagnosticsZip)
    try {
        $actualEntries = @($zip.Entries | ForEach-Object { $_.FullName } | Sort-Object)
    }
    finally {
        $zip.Dispose()
    }

    $expectedEntries = @(
        "diagnostics-summary.txt",
        "pipeline-metrics.json",
        "now-playing.json",
        "remote-control.json",
        "settings-redacted.json",
        "discovery-diagnosis.json",
        "troubleshooting-hints.txt"
    ) | Sort-Object

    $unexpected = @($actualEntries | Where-Object { $_ -notin $expectedEntries })
    $missing = @($expectedEntries | Where-Object { $_ -notin $actualEntries })
    if ($unexpected.Count -gt 0 -or $missing.Count -gt 0) {
        throw "Unexpected diagnostics zip contents. Missing=$($missing -join ', ') Unexpected=$($unexpected -join ', ')"
    }

    Write-Host "Diagnostics zip entries: $($actualEntries -join ', ')"
}

Invoke-Step "Validate smoke result fields" {
    if (-not (Test-Path -LiteralPath $resultPath)) {
        throw "Smoke result file was not created: $resultPath"
    }

    $result = Get-Content -LiteralPath $resultPath -Raw
    $requiredFragments = @(
        "PASS",
        "settingsVersion=6",
        "settingsMigrationSmoke=True",
        "settingsValidationSmoke=True",
        "fileUploadSmoke=True",
        "fileUploadBrowserMultipartStored=True",
        "fileExchangeSmoke=True",
        "fileExchangeUploadHandlerGate=True",
        "statusPageSmoke=True",
        "discoveryDiagnosisSmoke=True",
        "settingsResetClearedPassword=True",
        "settingsResetClearedRaopKey=True",
        "networkChangeRecoverySmoke=True",
        "networkChangeRecoveryPolicySmoke=True",
        "fatalErrorSmoke=True",
        "versionStampSmoke=True",
        "receiverUiStateSmoke=True",
        "systemMediaProjectionSmoke=True",
        "toastNotificationGateSmoke=True",
        "nativeIntegrationSmoke=True",
        "notificationRegistrationSmoke=True",
        "notificationFaultEnabled=True",
        "notificationUnexpectedDisconnectEnabled=True",
        "notificationSenderConnectedEnabled=False"
    )

    foreach ($fragment in $requiredFragments) {
        if ($result.IndexOf($fragment, [System.StringComparison]::Ordinal) -lt 0) {
            throw "Smoke result is missing required fragment: $fragment"
        }
    }

    Write-Host $result
}

Invoke-Step "Validate release file shape" {
    $exe = Join-Path $publishDir "WinAirReceiver.Windows.exe"
    if (-not (Test-Path -LiteralPath $exe)) {
        throw "Published exe was not found: $exe"
    }

    $managedDlls = @(Get-ChildItem -LiteralPath $publishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
    if ($managedDlls.Count -gt 0) {
        throw "Release output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
    }

    Assert-PublishContentSafe -Path $publishDir

    Write-Host "Published exe: $exe"
}

if (-not $SkipGitDiffCheck) {
    Invoke-Step "Git diff whitespace check" {
        Push-Location $repo
        try {
            Invoke-Process -FilePath "git" -ArgumentList @("diff", "--check")
        }
        finally {
            Pop-Location
        }
    }
}

$manifest = @(
    "PASS",
    "capturedAt=$([DateTimeOffset]::Now.ToString('O'))",
    "artifactsDir=$ArtifactsDir",
    "solutionOutDir=$solutionOutDir",
    "publishDir=$publishDir",
    "smokeConfigDir=$smokeConfigDir",
    "smokeResult=$resultPath",
    "diagnosticsZip=$diagnosticsZip",
    "noRestore=$NoRestore",
    "skipGitDiffCheck=$SkipGitDiffCheck"
)
$manifest | Set-Content -LiteralPath $manifestPath -Encoding ASCII

Write-Host ""
Write-Host "Release verification PASS"
Write-Host "Manifest: $manifestPath"
