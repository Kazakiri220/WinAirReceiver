# P5 Week 2 Status

## Scope

P5-W2 adds a fresh-machine-style release smoke path for the Windows published executable:

- Publish the Windows host as a self-contained single-file `win-x64` executable.
- Copy only `WinAirReceiver.Windows.exe` into an isolated `%TEMP%` stage outside the repository tree.
- Run the published executable from that isolated stage with a new `--require-no-raop-key` smoke assertion.
- Copy smoke artifacts back under `artifacts\p5w2-fresh-machine-smoke\`.
- Verify the smoke result proves no RAOP key was configured.
- Verify diagnostics zip contents and exported text do not reference repository-local `.secrets` or `raop-key.b64`.

## Implemented

- Added `scripts\p5w2-fresh-machine-smoke.ps1`.
- Added `scripts\p5w2-fresh-machine-smoke.cmd`.
- Extended `WinAirReceiver.Windows.exe --smoke` with `--require-no-raop-key`.
- The smoke result now includes:
  - `raopKeyConfigured`
  - `requireNoRaopKey`
  - `requireNoRaopKeySatisfied`
- The script writes generated output under `artifacts\p5w2-fresh-machine-smoke\`.
- The script creates `fresh-machine-smoke.txt` on success.

## Validation

- `cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore`

## Result

- Result: PASS
- Manifest: `artifacts\p5w2-fresh-machine-smoke\fresh-machine-smoke.txt`
- Published exe: `artifacts\p5w2-fresh-machine-smoke\release\win-x64\WinAirReceiver.Windows.exe`
- Smoke result: `artifacts\p5w2-fresh-machine-smoke\smoke-config\smoke-result.txt`
- Diagnostics zip: `artifacts\p5w2-fresh-machine-smoke\smoke-config\winaireceiver-smoke-diagnostics.zip`
- Key smoke fields:
  - `settingsCreated=True`
  - `raopKeyConfigured=False`
  - `requireNoRaopKey=True`
  - `requireNoRaopKeySatisfied=True`
  - `settingsMigrationSmoke=True`
  - `settingsResetClearedRaopKey=True`
  - `networkChangeRecoverySmoke=True`
  - `networkChangeRecoveryPolicySmoke=True`
- Diagnostics zip contains only:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`

## Current Boundary

- This validates release smoke behavior without repository-local `.secrets` dependency.
- This does not validate real iPhone playback from the published executable.
- Published-exe iPhone playback regression and release notes / known issues review remain separate P5 tasks.
