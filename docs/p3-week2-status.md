# P3 Week 2 Status

## Scope

P3-W2 adds optional AirPlay password authentication:

- Advertise password requirement through RAOP mDNS TXT.
- Challenge RTSP playback/control requests when a password is configured.
- Add tray settings for setting and clearing the AirPlay password.
- Keep passwords and Authorization values out of logs and diagnostics exports.

## Implemented

- `MdnsServiceProfile` now publishes `pw=true` when an AirPlay password is configured, otherwise `pw=false`.
- Core added RTSP request authentication:
  - `RtspDigestAuthenticator` issues `WWW-Authenticate: Digest ...` challenges with a configurable realm.
  - Standard MD5 Digest responses are validated, including the legacy no-`qop` form and `qop=auth`.
  - Digest validation tolerates AirPlay-compatible username and URI variants while still requiring the configured password and a fresh server nonce.
  - Digest validation also tolerates common realm, method-case, password-encoding, and Shairport4w-style uppercase intermediate-hash variants; every accepted candidate still includes the configured password.
  - The first unauthenticated RTSP request receives `401 Unauthorized`.
  - After one valid Digest response, the same RTSP TCP session is treated as authenticated.
  - Authenticated `OPTIONS` requests continue to return Public methods and Apple-Challenge responses.
- RTSP authentication happens before ANNOUNCE/SETUP/RECORD side effects, so unauthorized requests do not configure audio, allocate RTP ports, replace active sessions, or publish DACP state.
- Windows settings now include optional `AirPlayPassword`.
- Tray menu adds:
  - `Set/Change AirPlay password...`
  - `Clear AirPlay password`
- Password input uses masked text and does not prefill the old password.
- Diagnostics summary and smoke result show only `AirPlay password configured: true/false`.
- Diagnostics export redacts the password and includes only `AirPlayPasswordConfigured`.
- Windows and PoC use the advertised receiver name as the Digest realm for AirPlay compatibility.
- PoC supports `--airplay-password <value>` for manual validation runs.
- Startup and RTSP logs record only password/authentication state, failure categories, and header presence. Passwords, Digest nonce values, Digest response values, and Authorization header contents are not logged.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-broad-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-broad-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-broad-smoke`
- `cmd /c tar -tf artifacts\p3w2-digest-broad-smoke\winaireceiver-smoke-diagnostics.zip`
- `cmd /c type artifacts\p3w2-digest-broad-smoke\smoke-result.txt`

## Automated Coverage

- mDNS password TXT publishes `pw=true` when password is enabled.
- RTSP with password enabled challenges unauthenticated `OPTIONS` with `401 Unauthorized`.
- Valid Digest authorization allows `OPTIONS`, then allows later same-session `ANNOUNCE` and `SETUP`.
- Digest fallback coverage accepts AirPlay-compatible username/URI calculation variants without exposing header values.
- Receiver-name Digest realm coverage prevents regressing to a fixed incompatible realm in Windows/PoC hosts.
- Unauthorized requests do not configure RAOP audio.
- Structured logs do not include the configured password, Digest nonce, or Digest response.

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p3w2-digest-broad-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries confirmed:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`
- Smoke result includes `airPlayPasswordConfigured=False`.

## Follow-up Fix

- Manual iPhone validation after the first P3-W2 implementation showed the receiver advertised `pw=true` and challenged unauthenticated `ANNOUNCE`, but iOS disconnected after the 401 without showing a password prompt.
- The RTSP authentication gate now challenges the first RTSP request, including `OPTIONS`, matching the behavior expected by AirPlay senders more closely.
- The Digest challenge header was simplified to `Digest realm="raop", nonce="..."`.
- A second manual run showed iOS displayed the password prompt and then retried `OPTIONS` with an Authorization header, but the receiver rejected it as `digest_response_mismatch`.
- Digest validation now accepts common AirPlay username/URI calculation variants and logs only safe failure shape diagnostics, such as field lengths and qop/nc/cnonce presence.
- The second run still showed `realmLength=4`, confirming the host was challenging with fixed `raop`. Shairport4w uses the advertised receiver name as the Digest realm, so Windows/PoC now pass the receiver name to `RtspDigestAuthenticator`.
- A third manual run showed `realmLength=15`, so the receiver-name realm was active, but iOS still produced a no-qop Digest response that did not match the narrower candidate set.
- Nonces now use Shairport4w-style 32-character hex strings, and Digest validation includes additional password-bearing candidates for common AirPlay realm, username, method-case, URI, and password-encoding variants.
- Later iPhone runs with test passwords `1` and `12` still stopped at Authorization-bearing `OPTIONS` with `digest_response_mismatch`. Comparing with Shairport4w showed that it feeds uppercase HA1/HA2 intermediate MD5 hex strings into the final Digest MD5. `RtspDigestAuthenticator` now accepts both lowercase standard Digest and uppercase Shairport4w-style intermediate-hash calculations.
- Manual iPhone validation on 2026-07-07 passed after the uppercase intermediate-hash fix:
  - log: `test_log(temp)\winaireceiver-windows-20260707-203357.jsonl`
  - log after password change: `test_log(temp)\winaireceiver-windows-20260707-203443.jsonl`
  - export: `test_log(temp)\winaireceiver-diagnostics-20260707-203507.zip`
  - iOS connected successfully with the configured password.
  - Track changes behaved normally.
  - After changing the AirPlay password, iOS showed the password prompt again and connected normally after the new password was entered.
  - The first post-change attempts rejected stale/cached credentials with redacted `digest_response_mismatch`, then accepted the correct password on the same retry sequence.

## Current Boundary

- P3-W2 is implemented and automated-test/build/smoke validated, including the uppercase intermediate-hash Digest compatibility case.
- Real iPhone validation passed for:
  - iOS prompt appears when `pw=true`.
  - Correct password allows playback.
  - Password changes force iOS to prompt again.
  - Stale/cached credentials are rejected and logs only redacted authentication failure categories.
- Password is currently stored in the local Windows settings JSON and is redacted from logs/exports. Stronger at-rest protection, broader Authorization log audit, and security verification remain in P3-W3.
