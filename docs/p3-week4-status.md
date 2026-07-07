# P3 Week 4 Status

## Scope

P3-W4 completes configuration reset and settings migration:

- Add a Windows tray reset action for local receiver settings.
- Add settings schema versioning.
- Migrate legacy plaintext AirPlay passwords to a protected at-rest representation.
- Keep diagnostics exports limited to redacted settings summaries.
- Validate migration and reset through Windows smoke coverage.

## Implemented

- Windows settings now carry `SettingsVersion = 2`.
- `AirPlayPassword` is a runtime-only property and is no longer serialized to `settings.json`.
- Settings JSON now stores `ProtectedAirPlayPassword`, protected with Windows DPAPI for the current user/machine.
- `WindowsReceiverSettingsStore.LoadOrCreate()` migrates legacy settings that contain plaintext `airPlayPassword`:
  - reads the legacy value for runtime use,
  - writes a DPAPI-protected `protectedAirPlayPassword`,
  - removes the legacy plaintext `airPlayPassword` field on save.
- Existing protected passwords reload back into the runtime `AirPlayPassword` field so AirPlay password authentication keeps working.
- Clearing the AirPlay password removes both runtime and protected password state.
- The tray menu now includes `Reset settings...`.
- Reset keeps the current data folder and existing logs, but restores default receiver settings and clears:
  - receiver name customization,
  - AirPlay password,
  - selected output device,
  - selected RAOP key path,
  - development RAOP key auto-detection.
- Added `DevelopmentRaopKeyAutoDetect`; default first-run behavior can still auto-detect the local development key, while reset disables that fallback so a reset stays clean.
- Diagnostics summary/export now include safe settings evidence:
  - settings version,
  - whether AirPlay password is configured,
  - whether AirPlay password is protected at rest,
  - whether development RAOP key auto-detect is enabled.
- Diagnostics export still does not include the raw protected password blob or RAOP key path.

## Smoke Coverage

Windows smoke now includes a settings migration/reset self-check:

- Creates a synthetic legacy `settings.json` containing a fake plaintext `airPlayPassword`.
- Loads it through `WindowsReceiverSettingsStore`.
- Verifies the runtime password is restored.
- Verifies the saved file no longer contains the fake plaintext password or legacy `airPlayPassword` field.
- Verifies `protectedAirPlayPassword` is written and can be reloaded.
- Runs reset and verifies password state is cleared.
- Verifies reset clears RAOP key path tokens and disables development key auto-detection.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w4-settings-verify2\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w4-settings-verify2\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w4-settings-smoke2`
- `cmd /c tar -tf artifacts\p3w4-settings-smoke2\winaireceiver-smoke-diagnostics.zip`
- `cmd /c findstr ... artifacts\p3w4-settings-smoke2\settings-migration-smoke\settings.json`
  - Passed: reset settings file had no fake plaintext password or RAOP key path tokens.
- `cmd /c findstr ... artifacts\p3w4-settings-smoke2\settings-redacted-exported.json`
  - Passed: diagnostics settings export had no raw protected blob or RAOP key path tokens.

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p3w4-settings-smoke2\winaireceiver-smoke-diagnostics.zip`
- Key smoke-result fields:
  - `settingsVersion=2`
  - `settingsMigrationSmoke=True`
  - `settingsMigrationMigrated=True`
  - `settingsMigrationLegacyPasswordRestored=True`
  - `settingsMigrationPlaintextRemoved=True`
  - `settingsMigrationProtectedPasswordWritten=True`
  - `settingsMigrationReloadedProtectedPassword=True`
  - `settingsResetClearedPassword=True`
  - `settingsResetClearedRaopKey=True`

## Current Boundary

- P3 configuration reset and migration is automated-test/build/smoke validated.
- No iOS manual validation is required for this settings-only slice.
- DPAPI protection is Windows current-user/current-machine scoped; copied settings from another user or machine cannot be decrypted and should be reset or reconfigured.
- Real tray menu reset click behavior has not been manually exercised, but the underlying store migration/reset path is covered by Windows smoke.
