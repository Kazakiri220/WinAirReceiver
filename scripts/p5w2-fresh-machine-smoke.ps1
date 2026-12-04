param(
    [string]$ArtifactsDir = "",
    [string]$PublishDir = "",
    [switch]$NoRestore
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

function Assert-IsFreshMachineStage {
    param(
        [string]$TempRoot,
        [string]$StageRoot
    )

    $tempFull = [System.IO.Path]::GetFullPath($TempRoot).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $stageFull = [System.IO.Path]::GetFullPath($StageRoot).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (-not $stageFull.StartsWith($tempFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use fresh-machine stage outside temp. Temp=$tempFull Stage=$stageFull"
    }

    if (-not ([System.IO.Path]::GetFileName($stageFull)).StartsWith("WinAirReceiver-p5w2-fresh-machine-smoke-", [System.StringComparison]::Ordinal)) {
        throw "Refusing to use unexpected fresh-machine stage path: $stageFull"
    }
}

function Assert-TextDoesNotContain {
    param(
        [string]$Name,
        [string]$Text,
        [string[]]$ForbiddenFragments
    )

    foreach ($fragment in $ForbiddenFragments) {
        if (-not $fragment) {
            continue
        }

        if ($Text.IndexOf($fragment, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "$Name contains forbidden fragment: $fragment"
        }
    }
}

function Remove-FreshMachineStage {
    param(
        [string]$TempRoot,
        [string]$StageRoot
    )

    if (-not (Test-Path -LiteralPath $StageRoot)) {
        return
    }

    Assert-IsFreshMachineStage -TempRoot $TempRoot -StageRoot $StageRoot

    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            Remove-Item -LiteralPath $StageRoot -Recurse -Force
            return
        }
        catch [System.UnauthorizedAccessException] {
            if ($attempt -eq 5) {
                Write-Warning "Could not remove fresh-machine temp stage after smoke validation: $StageRoot"
                return
            }

            Start-Sleep -Milliseconds (200 * $attempt)
        }
        catch [System.IO.IOException] {
            if ($attempt -eq 5) {
                Write-Warning "Could not remove fresh-machine temp stage after smoke validation: $StageRoot"
                return
            }

            Start-Sleep -Milliseconds (200 * $attempt)
        }
    }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$repoFull = [System.IO.Path]::GetFullPath($repo).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
$artifactsRoot = Join-Path $repo "artifacts"
if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "p5w2-fresh-machine-smoke"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir

if (-not $PublishDir) {
    $PublishDir = Join-Path $ArtifactsDir "release\win-x64"
}

if (Test-Path -LiteralPath $ArtifactsDir) {
    Remove-Item -LiteralPath $ArtifactsDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

$publishArgs = @{
    PublishDir = $PublishDir
}

if ($NoRestore) {
    $publishArgs.NoRestore = $true
}

Invoke-Step "Publish Windows single-file release" {
    & (Join-Path $PSScriptRoot "p1w4-publish-windows.ps1") @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Publish script failed with exit code $LASTEXITCODE."
    }
}

$publishedExe = Join-Path $PublishDir "WinAirReceiver.Windows.exe"
if (-not (Test-Path -LiteralPath $publishedExe)) {
    throw "Published exe was not found: $publishedExe"
}

$managedDlls = @(Get-ChildItem -LiteralPath $PublishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
if ($managedDlls.Count -gt 0) {
    throw "Release output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
}
Assert-PublishContentSafe -Path $PublishDir

$tempRoot = [System.IO.Path]::GetTempPath()
$stageRoot = Join-Path $tempRoot "WinAirReceiver-p5w2-fresh-machine-smoke-$([Guid]::NewGuid().ToString('N'))"
Assert-IsFreshMachineStage -TempRoot $tempRoot -StageRoot $stageRoot

$isolatedReleaseDir = Join-Path $stageRoot "release"
$isolatedConfigDir = Join-Path $stageRoot "config"
$isolatedExe = Join-Path $isolatedReleaseDir "WinAirReceiver.Windows.exe"
$isolatedResultPath = Join-Path $isolatedConfigDir "smoke-result.txt"
$isolatedDiagnosticsZip = Join-Path $isolatedConfigDir "winaireceiver-smoke-diagnostics.zip"
$artifactSmokeConfigDir = Join-Path $ArtifactsDir "smoke-config"
$artifactResultPath = Join-Path $artifactSmokeConfigDir "smoke-result.txt"
$artifactDiagnosticsZip = Join-Path $artifactSmokeConfigDir "winaireceiver-smoke-diagnostics.zip"
$manifestPath = Join-Path $ArtifactsDir "fresh-machine-smoke.txt"
$script:SmokeExitCode = $null

try {
    Invoke-Step "Prepare isolated fresh-machine stage" {
        New-Item -ItemType Directory -Force -Path $isolatedReleaseDir | Out-Null
        New-Item -ItemType Directory -Force -Path $isolatedConfigDir | Out-Null
        Copy-Item -LiteralPath $publishedExe -Destination $isolatedExe

        Write-Host "Source exe: $publishedExe"
        Write-Host "Isolated exe: $isolatedExe"
        Write-Host "Isolated config: $isolatedConfigDir"
    }

    Invoke-Step "Run isolated published exe smoke without RAOP key" {
        $argumentList = @(
            "--smoke",
            "--config-dir",
            "`"$isolatedConfigDir`"",
            "--require-no-raop-key"
        )

        $process = Start-Process -FilePath $isolatedExe -ArgumentList $argumentList -WorkingDirectory $stageRoot -Wait -PassThru -WindowStyle Hidden
        try {
            $script:SmokeExitCode = $process.ExitCode
        }
        finally {
            $process.Dispose()
        }
    }

    Invoke-Step "Copy smoke artifacts back to repository artifacts" {
        New-Item -ItemType Directory -Force -Path $artifactSmokeConfigDir | Out-Null
        if (Test-Path -LiteralPath $isolatedResultPath) {
            Copy-Item -LiteralPath $isolatedResultPath -Destination $artifactResultPath -Force
        }

        if (Test-Path -LiteralPath $isolatedDiagnosticsZip) {
            Copy-Item -LiteralPath $isolatedDiagnosticsZip -Destination $artifactDiagnosticsZip -Force
        }
    }

    if ($script:SmokeExitCode -ne 0) {
        throw "Fresh-machine smoke failed with exit code $script:SmokeExitCode."
    }

    Invoke-Step "Validate fresh-machine smoke result" {
        if (-not (Test-Path -LiteralPath $artifactResultPath)) {
            throw "Smoke result file was not created: $artifactResultPath"
        }

        $result = Get-Content -LiteralPath $artifactResultPath -Raw
        $requiredFragments = @(
            "PASS",
            "settingsCreated=True",
            "raopKeyConfigured=False",
            "bundledRaopCompatibilityKey=True",
            "requireNoRaopKey=True",
            "requireNoRaopKeySatisfied=True",
            "settingsMigrationSmoke=True",
            "settingsValidationSmoke=True",
            "fileUploadSmoke=True",
            "fileExchangeSmoke=True",
            "fileExchangeUploadHandlerGate=True",
            "statusPageSmoke=True",
            "discoveryDiagnosisSmoke=True",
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

        Assert-TextDoesNotContain -Name "smoke-result.txt" -Text $result -ForbiddenFragments @($repoFull, ".secrets", "raop-key.b64")
        Write-Host $result
    }

    Invoke-Step "Validate fresh-machine diagnostics zip" {
        if (-not (Test-Path -LiteralPath $artifactDiagnosticsZip)) {
            throw "Smoke diagnostics zip was not created: $artifactDiagnosticsZip"
        }

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($artifactDiagnosticsZip)
        try {
            $actualEntries = @($zip.Entries | ForEach-Object { $_.FullName } | Sort-Object)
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

            foreach ($entry in $zip.Entries) {
                $stream = $entry.Open()
                $reader = New-Object System.IO.StreamReader -ArgumentList $stream
                try {
                    $text = $reader.ReadToEnd()
                    Assert-TextDoesNotContain -Name $entry.FullName -Text $text -ForbiddenFragments @($repoFull, ".secrets", "raop-key.b64")

                    $settingsShowsNoRaopKey = $entry.FullName -ne "settings-redacted.json" `
                        -or $text.IndexOf('"raopKeyConfigured": false', [System.StringComparison]::OrdinalIgnoreCase) -ge 0
                    if (-not $settingsShowsNoRaopKey) {
                        throw "settings-redacted.json does not show raopKeyConfigured=false."
                    }

                    $settingsShowsBundledKey = $entry.FullName -ne "settings-redacted.json" `
                        -or $text.IndexOf('"bundledRaopCompatibilityKey": true', [System.StringComparison]::OrdinalIgnoreCase) -ge 0
                    if (-not $settingsShowsBundledKey) {
                        throw "settings-redacted.json does not show bundledRaopCompatibilityKey=true."
                    }
                }
                finally {
                    $reader.Dispose()
                    $stream.Dispose()
                }
            }
        }
        finally {
            $zip.Dispose()
        }

        Write-Host "Diagnostics zip entries: $($actualEntries -join ', ')"
    }

    $manifest = @(
        "PASS",
        "capturedAt=$([DateTimeOffset]::Now.ToString('O'))",
        "artifactsDir=$ArtifactsDir",
        "publishDir=$PublishDir",
        "sourceExe=$publishedExe",
        "isolatedStageRoot=$stageRoot",
        "smokeExitCode=$script:SmokeExitCode",
        "smokeConfigDir=$artifactSmokeConfigDir",
        "smokeResult=$artifactResultPath",
        "diagnosticsZip=$artifactDiagnosticsZip",
        "requireNoRaopKey=True",
        "noRestore=$NoRestore"
    )
    $manifest | Set-Content -LiteralPath $manifestPath -Encoding ASCII

    Write-Host ""
    Write-Host "Fresh-machine smoke PASS"
    Write-Host "Manifest: $manifestPath"
}
finally {
    Remove-FreshMachineStage -TempRoot $tempRoot -StageRoot $stageRoot
}
