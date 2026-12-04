# Release Packaging

Use this packaging step after P5 release hardening passes.

The package script publishes the Windows host, stages a user-facing package, excludes PDB symbols and local/generated files, creates a zip, and writes SHA-256 checksums.
When `-Version` is a numeric release version such as `0.3.0`, the publish step also passes it to MSBuild so the executable's informational/file version matches the package version.

Before treating a package as a P9 candidate, run the P9 preflight:

```cmd
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore
```

The safe manifest is written to
`artifacts\p9-file-exchange-evidence\p9-file-exchange-smoke.txt`. `-PrepareOnly` proves only the
automated checks. If the full command skips device acceptance, its `manualAcceptance=NOT_RUN`
result is not PASS and the package must not be called P9 release-qualified.

```cmd
cmd /c scripts\package-release.cmd -NoRestore -Version 0.3.0
```

Default output:

- `artifacts\release-package\WinAirReceiver-0.3.0-win-x64.zip`
- `artifacts\release-package\WinAirReceiver-0.3.0-win-x64-SHA256SUMS.txt`
- `artifacts\release-package\WinAirReceiver-0.3.0-win-x64-manifest.txt`

Package contents:

- `WinAirReceiver.Windows.exe`
- `LICENSE.txt`
- `README.md`
- `README.zh-CN.md`
- `release-notes.md`

The public package intentionally excludes:

- `.secrets`
- `settings.json` and other configuration/state files
- logs, fatal-error files, and diagnostics exports
- `shared`, `received`, and `.incoming` folders or their fixtures
- `artifacts` and P9 evidence manifests
- PDB symbol files
- build output directories

The package manifest includes `bundledCompatKey=True`. `secretsExcluded=True` means user secrets, configuration, logs, and diagnostics are excluded from the zip; it does not mean the binary lacks the public RAOP compatibility material compiled into the application.

Git tagging and committing are separate release-management steps and should be done only after the package contents and version name are approved.
