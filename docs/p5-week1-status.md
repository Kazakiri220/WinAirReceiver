# P5 Week 1 Status

## Scope

P5-W1 adds a repeatable release-candidate verification path after P4 network compatibility:

- Run Core smoke tests.
- Build the solution with a redirected `OutDir` to avoid locked default output files.
- Publish the Windows host as a self-contained single-file `win-x64` executable.
- Run smoke from the published executable path.
- Verify smoke diagnostics zip contents.
- Verify key smoke-result fields for settings migration/reset and network-change recovery self-checks.
- Verify release file shape.
- Run `git diff --check`.

## Implemented

- Added `scripts\p5w1-release-verify.ps1`.
- Added `scripts\p5w1-release-verify.cmd`.
- The script writes generated output under `artifacts\p5w1-release-verify\`.
- The script creates `release-verification.txt` on success.
- The script validates diagnostics zip entries exactly:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`
- The script validates release output remains single-file for `WinAirReceiver.Windows.exe` with no `WinAirReceiver*.dll` sidecars.

## Validation

- `cmd /c scripts\p5w1-release-verify.cmd -NoRestore`

## Result

- Result: PASS
- Manifest: `artifacts\p5w1-release-verify\release-verification.txt`
- Published exe: `artifacts\p5w1-release-verify\release\win-x64\WinAirReceiver.Windows.exe`
- Smoke result: `artifacts\p5w1-release-verify\smoke-config\smoke-result.txt`
- Diagnostics zip: `artifacts\p5w1-release-verify\smoke-config\winaireceiver-smoke-diagnostics.zip`
- `git diff --check` returned success with only existing LF/CRLF warnings.

## Current Boundary

- This is automated release-candidate verification, not a fresh-machine install test.
- The smoke run in this repository can still auto-detect local development RAOP key material, but it does not print or export key material.
- Fresh-machine release smoke without repository-local `.secrets` and a published-exe iPhone playback regression remain separate P5 tasks.
