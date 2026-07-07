# Release Packaging

Use this packaging step after P5 release hardening passes.

The package script publishes the Windows host, stages a user-facing package, excludes PDB symbols and local/generated files, creates a zip, and writes SHA-256 checksums.

```cmd
cmd /c scripts\package-release.cmd -NoRestore -Version dev
```

Default output:

- `artifacts\release-package\WinAirReceiver-dev-win-x64.zip`
- `artifacts\release-package\WinAirReceiver-dev-win-x64-SHA256SUMS.txt`
- `artifacts\release-package\WinAirReceiver-dev-win-x64-manifest.txt`

Package contents:

- `WinAirReceiver.Windows.exe`
- `LICENSE.txt`
- `README.md`
- `README.zh-CN.md`
- `release-notes.md`

The public package intentionally excludes:

- `.secrets`
- logs and settings
- diagnostics exports
- PDB symbol files
- build output directories

Git tagging and committing are separate release-management steps and should be done only after the package contents and version name are approved.
