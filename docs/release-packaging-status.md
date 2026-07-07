# Release Packaging Status

## Scope

This step creates a repeatable public release-package assembly path after P5 release hardening.

## Implemented

- Added `scripts\package-release.cmd`.
- Added `scripts\package-release.ps1`.
- Added `docs\release-packaging.md`.
- The packaging script:
  - publishes `WinAirReceiver.Windows.exe` unless `-SkipPublish` is used,
  - verifies no `WinAirReceiver*.dll` sidecars exist,
  - stages only user-facing files,
  - excludes PDB symbols from the public package,
  - creates a zip under `artifacts\release-package`,
  - writes SHA-256 checksums,
  - writes a packaging manifest.

## Validation

- `cmd /c scripts\package-release.cmd -NoRestore -Version dev`
- `cmd /c git diff --check`

## Result

- Result: PASS
- Package: `artifacts\release-package\WinAirReceiver-dev-win-x64.zip`
- SHA-256: `artifacts\release-package\WinAirReceiver-dev-win-x64-SHA256SUMS.txt`
- Manifest: `artifacts\release-package\WinAirReceiver-dev-win-x64-manifest.txt`
