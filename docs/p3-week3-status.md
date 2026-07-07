# P3 Week 3 Status

## Scope

P3-W3 hardens authorization/password logging and diagnostics export:

- Add a shared JSONL redaction layer for sensitive authentication and key-material fields.
- Sanitize diagnostics-exported JSONL logs, including older logs already present in the data folder.
- Keep only safe summaries for AirPlay password and RAOP key configuration.
- Add automated coverage for password, Authorization, Digest nonce/response, and RAOP key-path/material redaction.
- Evaluate password at-rest storage risk without taking on settings migration in this slice.

## Implemented

- Added `SensitiveLogRedactor` in Core diagnostics.
- `JsonLineLogFormatter` now redacts structured log details before serializing JSONL.
- Redaction is recursive across dictionaries, arrays, and JSON lines.
- Sensitive keys and values covered include:
  - `Authorization` and `WWW-Authenticate` header values.
  - AirPlay password fields.
  - Digest `nonce`, `cnonce`, and `response` values.
  - RAOP key file paths, key blobs, private-key/material fields, and `.secrets\raop-key.b64` path tokens.
  - Raw inline `Authorization:` and password assignments inside string values.
- Safe summary fields are preserved, including:
  - `AirPlayPasswordConfigured`
  - `RaopKeyConfigured`
  - `hasAuthorization`
  - `nonceLength`
  - `responseLength`
  - candidate/count/bytes style diagnostics.
- Windows diagnostics export now writes log entries through `JsonLineLogFormatter.RedactJsonLine` instead of copying JSONL files verbatim.
- Windows and PoC RAOP key-loaded startup logs no longer include the RAOP key file path; they log only `keyFileConfigured=true` and key blob byte count.
- RTSP integration coverage now verifies the full Digest Authorization header is absent from captured log details, in addition to password, nonce, and Digest response values.

## Automated Coverage

- `JSONL sensitive log redaction` verifies recursive formatter redaction for:
  - AirPlay password
  - full Authorization header
  - Digest nonce, cnonce, and response
  - `WWW-Authenticate` challenge nonce
  - RAOP key file path
  - private key/key blob fields
  - inline `Authorization:` and `password=` strings.
- `JSONL existing line redaction` verifies historical JSONL lines are sanitized before export.
- `RTSP AirPlay password digest` now asserts logs do not contain:
  - configured password
  - server nonce
  - full Digest Authorization header
  - Digest response.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w3-redaction-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w3-redaction-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w3-redaction-smoke`
- `cmd /c tar -tf artifacts\p3w3-redaction-smoke\winaireceiver-smoke-diagnostics.zip`
- Synthetic old-log export check:
  - A synthetic `winaireceiver-old-sensitive.jsonl` containing fake password, Authorization, Digest nonce/response, `WWW-Authenticate`, and `.secrets\raop-key.b64` tokens was exported through diagnostics.
  - The exported log contained `[redacted]`, preserved `AirPlayPasswordConfigured` and `nonceLength`, and did not contain any synthetic forbidden token.
  - `settings-redacted.json` did not contain `.secrets` or `raop-key.b64`.

## Current Boundary

- P3-W3 is automated-test/build/smoke validated.
- Local JSONL logs and diagnostics-exported historical JSONL logs now have a shared redaction safety net.
- Diagnostics settings export still includes only `RaopKeyConfigured` and `AirPlayPasswordConfigured`, not raw paths or password values.
- At the end of P3-W3, AirPlay passwords were still stored in the local Windows settings JSON. That at-rest risk is superseded by P3-W4, which adds DPAPI protection and legacy plaintext migration.
