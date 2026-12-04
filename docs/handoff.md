# Handoff Prompt

## Current Handoff (2026-07-23)

Copy this concise prompt into the next implementation conversation:

```text
Work in G:\git repositories\WinAirReceiver. Read IMPLEMENTATION_CONTROL.md first, then
docs/design/README.md, docs/design/p9-bidirectional-file-exchange.md, the active P9 week plan, and
docs/p9-test-matrix.md.

P6 and P7 are complete. P8 has a working self-target/encryption/retransmit/discovery foundation, but
external shairport-sync/hardware/drift qualification is paused. The maintainer's immediate priority
is P9 bidirectional LAN file exchange; execute P9-W1 through W5 before resuming P8.3.

Start with docs/p9-week1-plan.md. Do not jump to WinForms or expose /x/{token}/ routes before secret
route logging is sanitized. Reuse the existing hand-written HttpServer, MultipartFormReader, and
ReceiveFolderUploadHandler. Add no NuGet dependency. Never accept a caller filesystem path, expose a
directory, buffer a shared file, persist a token/code/path/list, log a secret route, or turn on
permanent /upload when starting a temporary exchange.

After each atomic unit run the Core test runner. Register every test in Program.cs. Build with zero
warnings and run git diff --check before handoff. Fill a P9 Completion Record/test-matrix row only
after its named code and evidence pass. Preserve unrelated working-tree changes. Do not commit, tag,
package, or publish unless the maintainer separately asks.
```

## P9-W5 Current Handoff (2026-08-21)

- Follow-up 2026-09-06 (iPhone feedback): one reported upload was confirmed stored at 11:20:45 +08:00,
  1,576,086 bytes. No user filename/path/content is recorded here. Added latest-receipt/folder UI
  and a tray notification, simplified the tray/form/browser entry, and changed join codes to six
  random digits or custom 4–12 case-insensitive ASCII letters/digits. Deliberate custom-code reuse
  is allowed by the maintainer; direct-token expiry and rate limits remain unchanged. Core tests,
  zero-warning build, Windows smoke and idle/active form rendering passed; see
  `artifacts/p9-feedback-core-tests.txt`, `artifacts/p9-feedback-smoke/smoke-result.txt`, and
  `artifacts/p9-feedback-ui/`. Retest the changed UI and custom-code upload flow on the iPhone;
  the single confirmed upload does not close the full device acceptance gate.
- New local test executable: `artifacts/p9-device-feedback/win-x64/WinAirReceiver.Windows.exe`.
  Published-exe Windows smoke passed at `artifacts/p9-device-feedback/smoke-config/smoke-result.txt`.
  Exit the old instance before the device retest and pass
  `--config-dir artifacts/p9-device-test/manual-config` to keep the existing manual settings.
- Follow-up 2026-09-06: canceled raw/multipart uploads now clean their staging file in `finally`.
  Real Windows token-route TCP abort/cleanup/retry and direct handler cancellation checks passed,
  closing P9-UP-011. Core, zero-warning solution build, and Windows smoke passed; evidence is at
  `artifacts/p9w5-upload-cleanup-smoke/smoke-result.txt`. Other W5 gates remain open.
- P9-W1 through P9-W4 automated implementation is present: the Core secret-safe contract and
  streaming download surface, the Windows selected-file coordinator and lifecycle, private-LAN
  direct URL construction, join-code redemption, and the temporary browser upload flow with a
  persistent `/upload` gate kept independent.
- W5 automatic review and release-qualification work is in progress. The automated P9 preflight
  covers Core/build/publish/Windows smoke and safe secret/path scanning; its manifest is under
  `artifacts/p9-file-exchange-evidence/`. This evidence does not by itself make P9 release-qualified.
- Required evidence still missing is the published-executable iPhone Safari pass, iPhone Shortcut
  upload enabled/disabled pass, second-Windows-PC pass, real-LAN stop/replace/expiry/mutation and
  network-recovery pass, long-duration/resource stability, and simultaneous AirPlay playback while
  transfers run. These remain NOT_RUN rather than PASS.
- Next step is to run those checks from the isolated single-file publish directory, record only
  redacted evidence, then close the W5 matrix/completion records and release-package audit. P8
  external-target sender interoperability and drift work remains experimental/pending and follows
  P9.

## Historical Handoff Archive

The long block below preserves early P0–P5 implementation evidence. It is audit history, not the
current execution queue; in particular, its final packaging/version instruction is superseded by
the P9 handoff above.

```text
We are working on WinAirReceiver at G:\git repositories\WinAirReceiver, a new C#/.NET 10 Windows native AirPlay 1/RAOP audio receiver under GPL-3.0-or-later. Do not work in the old Shairport4w repo except as a reference.

Week 1 is complete. Manual iPhone AirPlay test passed on 2026-07-05:
- Windows IP: 192.168.50.194
- iPhone IP: 192.168.50.220
- receiver: Windows AirPlay
- RTSP port: 5000
- RAOP key loaded from ignored .secrets\raop-key.b64
- iPhone connected successfully
- logs reached OPTIONS with Apple-Challenge, Apple-Response, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, and keepalive OPTIONS

Week 2 diagnostic scope is complete.

RTP UDP packet reception is implemented for the SETUP allocated data/control/timing ports:
- reuses leased UDP sockets from SETUP
- starts receivers when SETUP is handled
- logs receiver start/stop, packet counts, remote endpoint, packet byte size, and parsed RTP header fields when present
- packet logs are sampled: first 20 packets per channel and then every 100th packet
- automated loopback smoke test passes
- manual iPhone test on 2026-07-05 confirmed data/control `rtp_udp_packet` events after RECORD; data packet count reached at least 2400

AES/ALAC diagnostic plumbing is implemented and manually verified:
- ANNOUNCE audio parameters are retained on the RTSP session.
- `rsaaeskey` is unwrapped with the local RAOP private key using RSA OAEP/SHA-1.
- Sensitive key/IV material is not logged.
- RTP data payload ranges account for CSRC, extension, and padding.
- RAOP AES packet decrypts full 16-byte CBC blocks and preserves trailing non-block bytes.
- ALAC frame header metadata is parsed.
- Manual iPhone retest on 2026-07-05 confirmed:
  - `apple_challenge_response_created`, ANNOUNCE, SETUP, and RECORD completed
  - `raop_audio_stream_configured` reported `aesKeyBytes=16` and `decryptReady=true`
  - RTP data packets reported `raopEncryptedBlockBytes` and `raopTrailingPlainBytes`
  - ALAC frame headers reported `alacFrameHeaderValid=true`, stereo `ChannelPair`, `alacSampleCount=352`, and `pcmExpectedBytes=1408`

Week 3 PCM diagnostic implementation is complete in code and automated tests:
- ALAC frame decoding now produces interleaved little-endian PCM buffers for the current 16-bit RAOP path.
- Implemented uncompressed ALAC decode, compressed Rice residual decode, zero-run decode, predictor reconstruction, and stereo decorrelation/unmix.
- RTP data packet diagnostics now report `pcmDecoded`, `pcmBytes`, `pcmBitsPerSample`, `pcmSampleCount`, `pcmChannelCount`, interleaving/endianness, decode bit count, and per-channel min/max/peak/mean/zero/first/last sample statistics.
- PCM sample bytes are not logged.
- Automated coverage includes mono/stereo uncompressed frames, mono/stereo compressed zero frames, stereo compressed nonzero residuals, stereo decorrelation/unmix, RTP AES/ALAC-to-PCM diagnostics, and a synthetic PASS path for the PCM log summarizer.
- A live iPhone run on 2026-07-05 20:33 reached PCM diagnostics and exposed sparse compressed Rice bit drift; the decoder was corrected and a `k=2` extra-bit regression test was added.
- A follow-up live iPhone run on 2026-07-05 21:10 passed after one playback, two track changes, and one pause.
- Week 4 WASAPI playback plumbing has started:
  - Core now exposes `IPcmAudioSink`.
  - RTP data packets decode the trusted PCM path on every data packet and write decoded PCM to the sink when configured.
  - Existing sampled PCM diagnostics remain enabled.
  - Playback write diagnostics are logged separately with `pcmPlayback*` fields and `audio_playback_write_problem`.
  - The PoC configures a Windows WASAPI shared-mode default render sink.
  - Manual iPhone output-device playback validation passed on 2026-07-05 22:16.
  - Manual 30-minute iPhone playback run on 2026-07-05 22:31 passed by user judgment and stopped at the configured `-RunSeconds 1800` timeout.
  - Follow-up WASAPI buffering/startup smoothing was implemented; the user reported no perceived startup stutter in follow-up testing on 2026-07-05.
- Week 5 lifecycle validation passed on 2026-07-06 with 3 inferred reconnect cycles, 4 inferred pause/resume cycles, 0 sampled PCM/ALAC/playback/RTSP/RTP failures, and user-reported smooth playback.
- P1-W1 tray host foundation is implemented:
  - `WinAirReceiver.Windows` now runs as a tray application instead of a template form.
  - The tray app persists settings at `%APPDATA%\WinAirReceiver\settings.json`.
  - The default configuration/log directory is `%APPDATA%\WinAirReceiver`.
  - First run allows selecting the data folder; the tray menu can also change it later.
  - The tray menu supports start/stop receiver, open data folder, open current log, select/change local RAOP key file, and exit.
  - `WasapiSharedAudioSink` moved into Core `WinAirReceiver.Audio` so PoC and Windows host share the same WASAPI implementation.
- P1-W2 user settings and output-device control is implemented in code:
  - The tray menu can edit the advertised receiver name and restarts the receiver when needed.
  - Core can enumerate active WASAPI render devices with friendly names and detect the current default render endpoint.
  - The tray menu can follow the Windows default output device or pin playback to a selected active output device.
  - `WasapiSharedAudioSink` accepts output-device options, periodically detects default-device changes, and releases/reinitializes after WASAPI write failures so playback can recover after output-device disconnect/reconnect.
  - P1-W2 is build/test validated, but tray UI interaction and real output-device switching still need manual validation.
- P1-W3 diagnostics/troubleshooting is complete:
  - The tray menu has a `Diagnostics...` entry.
  - The diagnostics window shows receiver state, selected/configured network interface, data/settings/log paths, RAOP-key configured status, audio output mode/devices, recent JSONL logs, and troubleshooting hints.
  - Diagnostics export creates a zip with summary, hints, redacted settings, and `winaireceiver-*.jsonl` logs.
  - The export intentionally omits `.secrets` and RAOP key material.
  - Manual tray UI test exposed a WASAPI render-device collection COM cast exception in diagnostics; fixed by catching COM/cast failures and falling back to the current default render device when full collection enumeration is unavailable.
  - Manual tray iPhone connection reached mDNS and RTSP OPTIONS but failed Apple-Challenge because the tray host had no RAOP key configured; fixed for local development by auto-detecting `.secrets\raop-key.b64` from the repository tree when no key is already configured.
  - Follow-up manual tray UI and iPhone validation passed with the fixed build.
  - Diagnostics export was created at `test_log(temp)\winaireceiver-diagnostics-20260706-200851.zip`.
  - The successful tray-host log is `test_log(temp)\winaireceiver-windows-20260706-200819.jsonl`.
  - Summary: RAOP key loaded, 2 Apple-Challenge responses, 2 RAOP audio sessions, 124 sampled RTP data packets, 96 decoded PCM packets, 96 sampled playback-accepted packets, 0 PCM/ALAC/playback/RTSP/RTP failures.
- P1-W4 release packaging is complete:
  - Added `WinAirReceiver.Windows.exe --smoke --config-dir <path>`.
  - Added `scripts\p1w4-publish-windows.cmd`.
  - Added `scripts\p1w4-release-smoke.cmd`.
  - Published self-contained single-file exe to `artifacts\release\win-x64\WinAirReceiver.Windows.exe`.
  - Release smoke from the published exe passed and created `artifacts\release-smoke\config\smoke-result.txt` plus `winaireceiver-smoke-diagnostics.zip`.
  - Publish output contains the exe plus PDB symbol files, with no `WinAirReceiver*.dll` sidecars.
  - Published release manual iPhone test passed.
  - Published release log: `test_log(temp)\winaireceiver-windows-20260706-202748.jsonl`.
  - Published release diagnostics export: `test_log(temp)\winaireceiver-diagnostics-20260706-202945.zip`.
  - Summary: RAOP key loaded, 2 Apple-Challenge responses, 2 RAOP audio sessions, 183 sampled RTP data packets, 148 decoded PCM packets, 148 sampled playback-accepted packets, 0 PCM/ALAC/playback/RTSP/RTP failures.
- P2-W1 Now Playing foundation is implemented and automated-test validated:
  - `RtspRequest` now preserves raw `BodyBytes` for binary `SET_PARAMETER` payloads while keeping the existing text `Body` helper.
  - Core added `WinAirReceiver.Playback` models/parsers for DMAP metadata, text parameters, progress, volume/mute, artwork, and `INowPlayingSink`.
  - `RtspServer` handles `SET_PARAMETER` content types `text/parameters`, `application/x-dmap-tagged`, and `image/*`.
  - JSONL logs include `now_playing_metadata`, `now_playing_artwork`, `now_playing_progress`, `now_playing_volume`, and `now_playing_reset`.
  - Artwork bytes are retained for UI display but are not written to logs; logs only include MIME type and byte count.
  - Volume/mute is applied to playback via `IPcmAudioSink.SetPlaybackVolume`; `WasapiSharedAudioSink` applies 16-bit PCM gain/mute before WASAPI writes.
  - Windows `ReceiverHost` implements `INowPlayingSink`; Diagnostics has a `Now Playing` tab with text state and artwork preview.
  - Manual iPhone validation passed for real media metadata/artwork/progress/volume behavior; the user noticed seconds-level perceived Diagnostics metadata delay.
  - The follow-up log review showed Core parses `SET_PARAMETER` to `now_playing_*` in milliseconds. Diagnostics was optimized to use a lightweight Now Playing refresh path, coalesce high-frequency UI refresh events, and skip unchanged artwork re-decode.
  - Follow-up user retest on 2026-07-06 reported a clear improvement and accepted Now Playing responsiveness as passed.
- P2-W2 Now Playing polish is implemented and validated:
  - Tray menu and tooltip expose concise current track state.
  - Diagnostics export includes `now-playing.json` with metadata, progress, volume, artwork MIME/byte count, and artwork SHA-256, without raw artwork bytes.
  - Unsupported DMAP metadata logs `now_playing_metadata_empty`.
  - Malformed DMAP metadata logs `now_playing_metadata_parse_failed` without changing current Now Playing state.
  - Added `scripts\p2w2-summarize-now-playing-logs.cmd`.
  - The latest manual log `test_log(temp)\winaireceiver-windows-20260706-220135.jsonl` passed with 9 distinct tracks, 9 artwork image events, 10 progress events, 14 volume events, 0 empty metadata events, and 0 metadata parse failures.
  - Follow-up manual run `test_log(temp)\winaireceiver-windows-20260706-225535.jsonl` plus export `test_log(temp)\winaireceiver-diagnostics-20260706-230554.zip` showed 10 distinct tracks, 25 artwork image events, 41 progress events, 339 volume events, 578 sampled RTP data packets, 578 sampled playback-accepted packets, 0 sampled playback drops, 0 decode errors, 0 playback write problems, and 0 RTP/RTSP/WASAPI receiver failures.
  - That run had 6 `now_playing_metadata_empty` events and 0 metadata parse failures; these were manually classified with `-AllowMetadataProblems` as sender/content state, not a receiver crash or parser failure.
  - Follow-up fixes keep active playback ownership tied to RTSP `SETUP` instead of TCP connect, so OPTIONS-only probe connections no longer replace/reset a live RTP playback session.
  - Follow-up fixes retain the last received AirPlay volume and reapply it after `RECORD` and `FLUSH`; logs include `audio_playback_volume_applied` when retained gain is restored.
  - New automated coverage includes `RTSP ignores non-playback probe sessions` and `RTSP retained playback volume`.
  - Final follow-up manual retest `test_log(temp)\winaireceiver-windows-20260706-232703.jsonl` plus export `test_log(temp)\winaireceiver-diagnostics-20260706-232845.zip` passed by user judgment and log review: 37 metadata events, 6 distinct tracks, 16 artwork image events, 16 progress events, 98 volume events, 18 retained playback volume reapply events, 0 empty metadata events, 0 metadata parse failures, 0 playback write problems, 0 active-session replacements, 0 decode errors, and 0 RTP/RTSP/WASAPI receiver failures.
- P3-W1 DACP remote control foundation is implemented and automated-test/build/smoke validated:
  - Core added `WinAirReceiver.Control` models and services.
  - `RtspServer` captures `DACP-ID` and `Active-Remote` from RTSP requests without logging their values.
  - DACP control ownership is published only after the RTSP connection becomes the active `SETUP` playback session, so OPTIONS-only probe connections do not replace the current DACP control session.
  - `DacpRemoteControlService` resolves matching `_dacp._tcp.local.` sender services on demand and sends DACP HTTP commands for `playpause`, `previtem`, and `nextitem`.
  - Windows tray menu exposes `Remote control` commands for Play/Pause, Previous, and Next when a DACP session is available.
  - Diagnostics includes a Remote Control tab and diagnostics export includes `remote-control.json` with redacted DACP state.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w1-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w1-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w1-smoke`
    - `cmd /c tar -tf artifacts\p3w1-smoke\winaireceiver-smoke-diagnostics.zip`
  - The smoke zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
- P3-W2 optional AirPlay password authentication is implemented and automated-test/build/smoke validated:
  - mDNS RAOP TXT now publishes `pw=true` when an AirPlay password is configured.
  - Core added `RtspDigestAuthenticator` and RTSP authentication plumbing.
  - The first unauthenticated RTSP request, including `OPTIONS`, receives `401 Unauthorized` with `WWW-Authenticate: Digest realm="<receiver name>", nonce="..."` in Windows/PoC hosts.
  - Valid MD5 Digest authorization authenticates the current RTSP TCP session; subsequent same-session requests, including Public methods, Apple-Challenge, ANNOUNCE, and SETUP, are allowed.
  - Digest validation tolerates common AirPlay username, URI, realm, method-case, password-encoding, and Shairport4w-style uppercase intermediate-hash variants while still requiring the configured password and a fresh server nonce.
  - Digest nonce generation now uses Shairport4w-style 32-character hex strings.
  - Windows and PoC pass the advertised receiver name as the Digest realm for AirPlay compatibility; the Core authenticator still has a default realm for direct tests.
  - Authentication happens before ANNOUNCE/SETUP/RECORD side effects, so unauthorized requests do not configure audio, allocate RTP ports, replace active sessions, or publish DACP state.
  - Windows tray settings now support setting/changing and clearing the AirPlay password with masked input.
  - Diagnostics summary/export/smoke output show only whether an AirPlay password is configured; the password itself is not exported.
  - PoC supports `--airplay-password <value>` for manual validation.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-smoke`
    - `cmd /c tar -tf artifacts\p3w2-smoke\winaireceiver-smoke-diagnostics.zip`
    - `cmd /c type artifacts\p3w2-smoke\smoke-result.txt`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-auth-fix-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-auth-fix-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-auth-fix-smoke`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-fallback-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-fallback-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-fallback-smoke`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-realm-fix-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-realm-fix-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-realm-fix-smoke`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-broad-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-broad-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-broad-smoke`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-uppercase-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-uppercase-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-uppercase-smoke`
  - Follow-up manual iPhone validation initially showed `pw=true` and repeated 401 responses to unauthenticated `ANNOUNCE`, but iOS did not show a password prompt and disconnected before SETUP/RECORD. The implementation was adjusted to challenge the first RTSP request, including `OPTIONS`, and to simplify the Digest challenge header.
  - A second manual iPhone run showed the password prompt, then Authorization-bearing `OPTIONS` requests that were rejected as `digest_response_mismatch`; safe diagnostics showed `realmLength=4`, so the host was still challenging with fixed `raop`. Windows/PoC now use the receiver name as the Digest realm, matching Shairport4w behavior.
  - A third manual iPhone run showed `realmLength=15`, so receiver-name realm was active, but the no-qop Digest response still mismatched. The candidate set and nonce format were broadened while keeping every accepted candidate password-bearing.
  - Later iPhone runs with test passwords `1` and `12` still stopped at Authorization-bearing `OPTIONS` with `digest_response_mismatch`. Shairport4w computes the final Digest MD5 from uppercase HA1/HA2 intermediate hex strings, so `RtspDigestAuthenticator` now accepts both lowercase standard Digest and uppercase Shairport4w-style intermediate-hash calculations.
  - Manual iPhone validation passed on 2026-07-07 after the uppercase intermediate-hash fix:
    - log: `test_log(temp)\winaireceiver-windows-20260707-203357.jsonl`
    - log after password change: `test_log(temp)\winaireceiver-windows-20260707-203443.jsonl`
    - export: `test_log(temp)\winaireceiver-diagnostics-20260707-203507.zip`
    - user result: initial password connection succeeded, track changes behaved normally, changing the AirPlay password caused iOS to show the password prompt again, and entering the new password connected normally.
    - log review: `203357` had 3 authentication successes, 2 ANNOUNCE/SETUP/RECORD playback sessions, 88 sampled RTP packets, and 0 warning/error events; `203443` first rejected 2 stale/cached credential attempts with redacted `digest_response_mismatch`, then authenticated successfully and completed ANNOUNCE/SETUP/RECORD with 53 sampled RTP packets and 0 playback write problems.
- P3-W3 authorization/password log redaction and security verification is implemented and automated-test/build/smoke validated:
  - Core added `SensitiveLogRedactor`, and `JsonLineLogFormatter` now redacts structured details before JSONL serialization.
  - Redaction is recursive across dictionaries, arrays, and JSON lines.
  - Covered sensitive fields include raw `Authorization`, `WWW-Authenticate`, AirPlay password fields, Digest `nonce`/`cnonce`/`response`, RAOP key file paths, key blobs, private-key/material fields, `.secrets\raop-key.b64` path tokens, and inline `Authorization:`/`password=` strings.
  - Safe summaries such as `AirPlayPasswordConfigured`, `RaopKeyConfigured`, `hasAuthorization`, `nonceLength`, `responseLength`, counts, and byte counts remain visible.
  - Windows diagnostics export now sanitizes `winaireceiver-*.jsonl` line by line instead of copying historical JSONL logs verbatim.
  - Windows and PoC RAOP key-loaded startup logs no longer include the RAOP key file path; they log only `keyFileConfigured=true` and key blob byte count.
  - Automated coverage added:
    - `JSONL sensitive log redaction`
    - `JSONL existing line redaction`
    - strengthened `RTSP AirPlay password digest` check for full Digest Authorization header absence.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w3-redaction-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w3-redaction-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w3-redaction-smoke`
    - `cmd /c tar -tf artifacts\p3w3-redaction-smoke\winaireceiver-smoke-diagnostics.zip`
  - Synthetic old-log export verification passed: a fake historical JSONL containing fake password, Authorization, Digest nonce/response, `WWW-Authenticate`, and `.secrets\raop-key.b64` tokens was exported as redacted content; forbidden fake tokens were absent and safe summary fields remained.
  - At the end of P3-W3, AirPlay passwords were still stored in the local Windows settings JSON; this is superseded by P3-W4.
- P3-W4 configuration reset and migration is implemented and automated-test/build/smoke validated:
  - Windows settings now carry `SettingsVersion=2`.
  - `AirPlayPassword` is runtime-only and is no longer serialized to `settings.json`.
  - Settings JSON stores `ProtectedAirPlayPassword`, protected with Windows DPAPI for the current user/machine.
  - `WindowsReceiverSettingsStore.LoadOrCreate()` migrates legacy plaintext `airPlayPassword` settings to DPAPI-protected `protectedAirPlayPassword` and removes the plaintext field on save.
  - Existing protected passwords reload into runtime settings so AirPlay password authentication continues working.
  - Clearing the AirPlay password removes both runtime and protected password state.
  - The tray menu now has `Reset settings...`.
  - Reset keeps the current data folder and existing logs, but restores default receiver settings and clears receiver name customization, AirPlay password, selected output device, selected RAOP key path, and development RAOP key auto-detection.
  - Added `DevelopmentRaopKeyAutoDetect`: first-run development builds can still auto-detect the local `.secrets\raop-key.b64`, while reset disables that fallback so reset stays clean.
  - Diagnostics summary/export now include safe settings evidence: settings version, AirPlay password configured/protected state, and development key auto-detect state. The raw protected password blob and RAOP key path are not exported.
  - Windows smoke now includes settings migration/reset self-checks for legacy plaintext password migration, protected reload, password reset, and RAOP key path reset.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w4-settings-verify2\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w4-settings-verify2\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w4-settings-smoke2`
    - `cmd /c tar -tf artifacts\p3w4-settings-smoke2\winaireceiver-smoke-diagnostics.zip`
  - Smoke result key fields: `settingsVersion=2`, `settingsMigrationSmoke=True`, `settingsMigrationMigrated=True`, `settingsMigrationPlaintextRemoved=True`, `settingsMigrationProtectedPasswordWritten=True`, `settingsMigrationReloadedProtectedPassword=True`, `settingsResetClearedPassword=True`, and `settingsResetClearedRaopKey=True`.
  - Extra content checks passed: reset settings file had no fake plaintext password or RAOP key path tokens; diagnostics settings export had no raw protected blob or RAOP key path tokens.
  - No iOS manual validation is required for this settings-only slice.
- P4-W1 mDNS IPv6/AAAA protocol groundwork is implemented and automated-test/build/smoke validated:
  - `DnsPacketWriter` can now write IPv6 AAAA records and validates address families for A/AAAA records.
  - `DnsPacketWriter.AddAddress()` selects A or AAAA based on the profile address family.
  - `MdnsPublisher` now treats AAAA type `28` as a relevant query type.
  - mDNS responses now publish an A record for IPv4 profiles and an AAAA record for IPv6 profiles.
  - Added automated coverage for IPv6 AAAA response packets and AAAA query matching.
  - At the P4-W1 boundary, runtime mDNS sockets still used the existing IPv4 path; IPv6 socket binding and `ff02::fb` multicast membership were left for the next slice.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w1-mdns-ipv6-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w1-mdns-ipv6-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w1-mdns-ipv6-smoke`
    - `cmd /c type artifacts\p4w1-mdns-ipv6-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w1-mdns-ipv6-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this protocol-only slice because the live runtime path remains the already validated IPv4 path.
- P4-W2 mDNS IPv6 runtime socket selection groundwork is implemented and automated-test/build/smoke validated:
  - Added `ReceiverDefaults.MdnsIpv6MulticastAddress = "ff02::fb"`.
  - `MdnsServiceProfile` now carries optional `InterfaceIndex` and preserves IPv6 address `ScopeId` when present.
  - `MdnsPublisher` creates an IPv4 socket for IPv4 profiles and an IPv6-only UDP socket for IPv6 profiles.
  - IPv6 mDNS uses `ff02::fb`, IPv6 multicast membership, and the selected interface index.
  - `MdnsPublisher` resolves IPv6 interface index from explicit profile state, scoped IPv6 address, or matching local network-interface address.
  - Added automated coverage for IPv6 interface scope preservation and IPv6 multicast endpoint construction.
  - Windows/PoC still select IPv4 interfaces and bind RTSP on IPv4, so this does not change the user-visible iPhone playback path.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w2-mdns-ipv6-runtime-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w2-mdns-ipv6-runtime-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w2-mdns-ipv6-runtime-smoke`
    - `cmd /c type artifacts\p4w2-mdns-ipv6-runtime-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w2-mdns-ipv6-runtime-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this slice because the user-visible runtime path remains IPv4.
- P4-W3 app-level IPv6 interface selection and RTSP binding is implemented and automated-test/build/smoke validated:
  - `NetworkInterfaceSelector` now enumerates IPv4 and IPv6 unicast addresses.
  - Explicit `--interface <ip>` accepts IPv4 or IPv6 addresses.
  - Automatic selection still chooses the first eligible private IPv4 address; IPv6 candidates are logged with `ipv6-auto-disabled`.
  - `NetworkInterfaceCandidate` exposes safe address-family and IPv6 interface-index summaries.
  - Windows/PoC pass the selected IPv6 interface index into `MdnsServiceProfile.Create()`.
  - RTSP listener logs include address family.
  - Automated coverage verifies explicit IPv6 loopback selection and IPv6 loopback RTSP `OPTIONS`/`SETUP`/`RECORD` plus RTP UDP data reception.
  - DACP remote control discovery remains IPv4-only in this slice; non-IPv4 local addresses now produce no DACP endpoint instead of an IPv4 socket error.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w3-ipv6-binding-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w3-ipv6-binding-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w3-ipv6-binding-smoke`
    - `cmd /c type artifacts\p4w3-ipv6-binding-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w3-ipv6-binding-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this slice because default user-visible behavior remains IPv4 and IPv6 behavior is only opt-in groundwork.
- P4-W4 more complete multi-interface behavior is implemented and automated-test/build/smoke validated:
  - `NetworkInterfaceSelection` now separates all candidates, the primary selected candidate, mDNS advertised candidates, and the RTSP listen address.
  - Automatic mode keeps the original first eligible private IPv4 as primary and also advertises every other eligible private IPv4 interface.
  - Explicit `--interface <ip>` remains pinned to exactly one IPv4 or IPv6 address.
  - Automatic multi-IPv4 mode binds RTSP to `0.0.0.0:<port>`; single-candidate and explicit modes keep the selected address binding.
  - Windows/PoC create one `MdnsPublisher` per advertised IPv4 candidate, using the same primary device id and RAOP instance identity.
  - RTSP sessions use the accepted TCP socket's local endpoint address for Apple-Challenge response material and RTP UDP port binding.
  - DACP sessions retain the RTSP session local address, so DACP endpoint resolution uses the interface that the sender actually connected to.
  - Startup logs include `network_selection` with primary address, RTSP listen address, advertised address count, and multi-interface state.
  - Automated coverage verifies automatic multi-IPv4 selection, explicit single-interface selection, wildcard RTSP Apple-Challenge local-address handling, and DACP session local-address resolution.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w4-multinet-verify\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w4-multinet-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w4-multinet-smoke`
    - `cmd /c type artifacts\p4w4-multinet-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w4-multinet-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this slice because automatic behavior remains IPv4-only and IPv6 remains explicit opt-in.
- P4-W5 network-change recovery is implemented and automated-test/build/smoke validated:
  - Windows tray host now has `NetworkChangeRecoveryService`.
  - It subscribes to `NetworkChange.NetworkAddressChanged` and `NetworkChange.NetworkAvailabilityChanged`.
  - Network-change bursts are debounced for 5 seconds and coalesced into one recovery request.
  - Automatic recovery follows tray-level start intent, not only instantaneous runtime state: if the user or startup settings requested the receiver to stay running, recovery can restart from `Running`, `Stopped`, or `Faulted`.
  - A user-stopped receiver is not restarted by a network event.
  - RTP data activity is tracked in memory through `RtspRuntimeActivity`; no packet payloads or secrets are logged.
  - If recovery debounce fires while the receiver is `Running` and RTP data arrived within the last 2 seconds, the restart is skipped and `network_change_recovery_skipped_active_playback` is logged.
  - A skipped active-playback recovery schedules one `active_playback_recheck` after 5 seconds so stale playback can still trigger normal recovery.
  - Recovery logs `network_change_recovery_requested`, stops the current runtime when appropriate, recreates it with current persisted settings, and logs `network_change_recovery_completed` after a successful restart.
  - Concurrent network events during restart are coalesced into another recovery pass after the current pass exits.
  - The recovery path rebuilds interface selection, mDNS publishers, RTSP listener binding, RTP UDP binding behavior, and DACP local-address routing from the current network state.
  - PoC remains explicit-run and is not auto-restarted on system network events.
  - Windows smoke now includes a deterministic recovery-service test that verifies two rapid synthetic changes produce one coalesced request.
  - Windows smoke also verifies recovery policy for `Running`/`Faulted`/`Stopped` with start requested and no recovery after user stop.
  - Manual Wi-Fi reconnect follow-up initially showed the receiver had to be manually started from the tray after reconnect. The root cause was that the first recovery implementation skipped restart if the runtime had already fallen out of `Running` by the time debounce fired. This has been fixed with the tray-level `receiverStartRequested` intent flag.
  - Follow-up diagnostics export showed automatic recovery restarts and iOS RTSP/RTP reconnects. Remaining finding: opening Windows Wi-Fi settings can trigger short network jitter, and longer disconnect/reconnect gaps may leave iOS showing connected without audio until it reconnects/reselects. The active-playback skip is intended to avoid receiver-induced teardown during short jitter; it cannot force iOS to continue an old RTP sender session across a real network break.
  - Final manual acceptance: the active-playback skip build still interrupted playback during Windows Wi-Fi UI/network jitter, but the impact was small. P4-W5 is accepted with this known residual behavior; treat seamless continuity across Windows Wi-Fi transitions as future network-experience work.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p4w5-netchange-build\`
    - `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p4w5-netchange-recovery-fix\`
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w5-netchange-recovery-fix\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w5-netchange-recovery-fix\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w5-netchange-recovery-fix-smoke`
    - `cmd /c type artifacts\p4w5-netchange-recovery-fix-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w5-netchange-recovery-fix-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this slice because it is tray-host recovery plumbing; real Wi-Fi/VPN/interface transition validation remains a future manual pass.
- P4-W6 mDNS dependency replacement audit and focused implementation hardening is implemented and automated-test/build/smoke validated:
  - Confirmed the Core, PoC, Windows host, and Core smoke test project files have no external mDNS/DNS-SD package references.
  - `src\WinAirReceiver.Core\Mdns` is now the explicit supported mDNS/DNS-SD path for this receiver's current RAOP advertisement and DACP query parsing needs.
  - Dependency and decision docs now state that no external mDNS package should be added unless a future AirPlay requirement justifies it.
  - Added an architecture smoke check that fails if Core mDNS starts referencing known external mDNS assemblies such as Makaretu, Zeroconf, or Bonjour.
  - Hardened `DnsPacketReader` so truncated DNS names and compression pointers outside the packet produce `FormatException`.
  - Hardened DACP mDNS response parsing so malformed multicast DNS responses are ignored instead of aborting endpoint resolution.
  - Added smoke coverage for compressed DNS-SD resource records and invalid DNS compression pointers.
  - Validation passed:
    - `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
    - `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w6-mdns-focused\`
    - `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w6-mdns-focused\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w6-mdns-focused-smoke`
    - `cmd /c type artifacts\p4w6-mdns-focused-smoke\smoke-result.txt`
    - `cmd /c tar -tf artifacts\p4w6-mdns-focused-smoke\winaireceiver-smoke-diagnostics.zip`
  - Smoke result: PASS; diagnostics zip contains `diagnostics-summary.txt`, `troubleshooting-hints.txt`, `settings-redacted.json`, `now-playing.json`, and `remote-control.json`.
  - No iOS manual validation is required for this slice because it does not change the default IPv4 discovery/playback policy.
- P5-W1 release candidate verification is implemented and automated-run validated:
  - Added `scripts\p5w1-release-verify.cmd` and `scripts\p5w1-release-verify.ps1`.
  - The script runs Core smoke tests, redirected solution build, Windows single-file publish, smoke from the published exe, diagnostics zip content check, smoke-result field check, release file-shape check, and `git diff --check`.
  - Default generated output is `artifacts\p5w1-release-verify\`.
  - Successful runs write `artifacts\p5w1-release-verify\release-verification.txt`.
  - Validation passed:
    - `cmd /c scripts\p5w1-release-verify.cmd -NoRestore`
  - Result: PASS.
  - Published exe: `artifacts\p5w1-release-verify\release\win-x64\WinAirReceiver.Windows.exe`.
  - Smoke result: `artifacts\p5w1-release-verify\smoke-config\smoke-result.txt`.
  - Diagnostics zip: `artifacts\p5w1-release-verify\smoke-config\winaireceiver-smoke-diagnostics.zip`.
  - `git diff --check` returned success with only existing LF/CRLF warnings.
  - Current boundary: this is automated release-candidate verification, not a fresh-machine release smoke or published-exe iPhone playback regression.
- P5-W2 fresh-machine-style release smoke is implemented and automated-run validated:
  - Added `scripts\p5w2-fresh-machine-smoke.cmd` and `scripts\p5w2-fresh-machine-smoke.ps1`.
  - Extended `WinAirReceiver.Windows.exe --smoke` with `--require-no-raop-key`.
  - The script publishes the Windows host, copies only `WinAirReceiver.Windows.exe` to an isolated `%TEMP%` stage outside the repository tree, runs smoke from that isolated stage, and copies smoke artifacts back to `artifacts\p5w2-fresh-machine-smoke\smoke-config\`.
  - The smoke result now reports `raopKeyConfigured`, `requireNoRaopKey`, and `requireNoRaopKeySatisfied`.
  - The script verifies `raopKeyConfigured=False`, `requireNoRaopKey=True`, `requireNoRaopKeySatisfied=True`, settings migration/reset fields, network-change recovery fields, diagnostics zip shape, and absence of repository-local `.secrets` / `raop-key.b64` references in copied smoke artifacts.
  - Successful runs write `artifacts\p5w2-fresh-machine-smoke\fresh-machine-smoke.txt`.
  - Validation passed:
    - `cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore`
  - Result: PASS.
  - Published exe: `artifacts\p5w2-fresh-machine-smoke\release\win-x64\WinAirReceiver.Windows.exe`.
  - Smoke result: `artifacts\p5w2-fresh-machine-smoke\smoke-config\smoke-result.txt`.
  - Diagnostics zip: `artifacts\p5w2-fresh-machine-smoke\smoke-config\winaireceiver-smoke-diagnostics.zip`.
  - Current boundary: this validates release smoke without repository-local `.secrets`, but not real iPhone playback from the published executable.
- P5-W3 published-exe iPhone playback regression is implemented and manually/log validated:
  - Added `scripts\p5w3-iphone-playback-regression.cmd` and `scripts\p5w3-iphone-playback-regression.ps1`.
  - Added normal tray-host support for `--config-dir <path>` so P5-W3 can isolate settings/logs under `artifacts\p5w3-iphone-playback-regression\config` instead of `%APPDATA%\WinAirReceiver`.
  - The script publishes unless `-SkipPublish` is used, runs the published tray exe, waits for the user to exit the tray app, then summarizes the latest JSONL log.
  - The summary checks Apple-Challenge response, RAOP decrypt-ready session, RTSP `SETUP`/`RECORD`, decoded PCM, accepted playback, Now Playing metadata/progress/volume evidence, and absence of decode/playback/RTSP/RTP receiver failures.
  - Validation passed:
    - `cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PrepareOnly -PublishDir artifacts\p5w2-fresh-machine-smoke\release\win-x64 -ArtifactsDir artifacts\p5w3-iphone-playback-regression`
    - `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
    - `cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly`
  - Full publish prepare check passed and prepared `artifacts\p5w3-iphone-playback-regression\release\win-x64\WinAirReceiver.Windows.exe` plus `artifacts\p5w3-iphone-playback-regression\config`.
  - Manual iPhone regression command passed:
    - `cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PublishDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression\release\win-x64" -ArtifactsDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression"`
  - Result: PASS.
  - Manifest: `artifacts\p5w3-iphone-playback-regression\iphone-playback-regression.txt`.
  - Summary: `artifacts\p5w3-iphone-playback-regression\iphone-playback-regression-summary.txt`.
  - Log: `artifacts\p5w3-iphone-playback-regression\config\winaireceiver-windows-20260708-001641.jsonl`.
  - Diagnostics export: `artifacts\p5w3-iphone-playback-regression\config\winaireceiver-diagnostics-20260708-001729.zip`.
  - Summary: 1 RTSP client connection, 1 Apple-Challenge response, 1 RAOP decrypt-ready session, 1 successful playback session, 71 sampled RTP data packets, 71 PCM decoded packets, 71 sampled playback accepted packets, 2 distinct tracks, 2 artwork image events, 3 progress events, 20 volume events, 0 PCM decode errors, 0 ALAC header errors, 0 playback write problems, 0 RTSP read failures, 0 RTP receiver failures, 0 receiver failures, 0 metadata parse failures.
  - Distinct tracks observed: `IRIS OUT` / `Kenshi Yonezu` / `IRIS OUT`; `JANE DOE` / `Kenshi Yonezu/Hikaru Utada` / `JANE DOE`.
  - Current boundary: published-exe iPhone playback regression is complete on the default IPv4 path with the current local RAOP key development setup.
- P5-W4 release notes and known-issues review is complete:
  - Updated `README.md` and `README.zh-CN.md` to match the current release-candidate state.
  - Added `docs\release-notes.md` with included features, validation evidence, known issues, and current boundaries.
  - Added `docs\p5-week4-status.md`.
  - Marked the final P5 roadmap item complete.
  - Known issues explicitly captured: AirPlay 1 audio only, no AirPlay 2/video/mirroring/DRM, default IPv4 path only, IPv6 opt-in until real iOS IPv6 validation, compatible local RAOP key requirement for current development/test playback, one active sender, DACP sender dependency, firewall/mDNS multicast discovery risks, Wi-Fi/network transition limitations, and residual output-device hardware stress-test risk.
  - Validation passed:
    - `cmd /c git diff --check`
  - Result: PASS with only existing LF/CRLF warnings.
- Release package assembly is implemented and validated:
  - Added `scripts\package-release.cmd` and `scripts\package-release.ps1`.
  - Added `docs\release-packaging.md` and `docs\release-packaging-status.md`.
  - The package script publishes the Windows host, stages only user-facing files, excludes PDB symbols and local/generated files, creates a zip, writes SHA-256 checksums, and writes a manifest.
  - Validation passed:
    - `cmd /c scripts\package-release.cmd -NoRestore -Version dev`
    - `cmd /c tar -tf artifacts\release-package\WinAirReceiver-dev-win-x64.zip`
    - `cmd /c type artifacts\release-package\WinAirReceiver-dev-win-x64-SHA256SUMS.txt`
    - `cmd /c type artifacts\release-package\WinAirReceiver-dev-win-x64-manifest.txt`
    - `cmd /c git diff --check`
  - Result: PASS.
  - Package: `artifacts\release-package\WinAirReceiver-dev-win-x64.zip`.
  - SHA-256 file: `artifacts\release-package\WinAirReceiver-dev-win-x64-SHA256SUMS.txt`.
  - Manifest: `artifacts\release-package\WinAirReceiver-dev-win-x64-manifest.txt`.
  - Zip contents: `WinAirReceiver.Windows.exe`, `LICENSE.txt`, `README.md`, `README.zh-CN.md`, `release-notes.md`.
  - Public zip excludes PDB symbols, `.secrets`, logs, settings, diagnostics exports, and build output directories.

Key implementation files:
- src/WinAirReceiver.Core/Mdns/DnsPacketWriter.cs
- src/WinAirReceiver.Core/Mdns/DnsPacketReader.cs
- src/WinAirReceiver.Core/Mdns/MdnsPublisher.cs
- src/WinAirReceiver.Core/Mdns/MdnsServiceProfile.cs
- src/WinAirReceiver.Core/Network/NetworkInterfaceCandidate.cs
- src/WinAirReceiver.Core/Network/NetworkInterfaceSelection.cs
- src/WinAirReceiver.Core/Network/NetworkInterfaceSelector.cs
- src/WinAirReceiver.Core/Diagnostics/SensitiveLogRedactor.cs
- src/WinAirReceiver.Core/Diagnostics/JsonLineLogFormatter.cs
- src/WinAirReceiver.Core/Rtsp/IRtspRequestAuthenticator.cs
- src/WinAirReceiver.Core/Rtsp/RtspAuthenticationResult.cs
- src/WinAirReceiver.Core/Rtsp/RtspDigestAuthenticator.cs
- src/WinAirReceiver.Core/Rtsp/RtspServer.cs
- src/WinAirReceiver.Core/Rtsp/RtspSessionState.cs
- src/WinAirReceiver.Core/Alac/*
- src/WinAirReceiver.Core/Audio/IPcmAudioSink.cs
- src/WinAirReceiver.Core/Audio/WasapiSharedAudioSink.cs
- src/WinAirReceiver.Core/Audio/WasapiAudioDeviceEnumerator.cs
- src/WinAirReceiver.Core/Audio/WasapiSharedAudioSinkOptions.cs
- src/WinAirReceiver.Core/Control/*
- src/WinAirReceiver.Core/Playback/*
- src/WinAirReceiver.Core/Raop/*
- src/WinAirReceiver.Core/Rtp/RtpPacketHeader.cs
- src/WinAirReceiver.Core/Rtp/RtpUdpSession.cs
- src/WinAirReceiver.Poc/Cli/PocCommandLine.cs
- src/WinAirReceiver.Poc/Program.cs
- src/WinAirReceiver.Windows/Program.cs
- src/WinAirReceiver.Windows/WindowsSmokeCommand.cs
- src/WinAirReceiver.Windows/NetworkChangeRecoveryPolicy.cs
- src/WinAirReceiver.Windows/NetworkChangeRecoveryRequest.cs
- src/WinAirReceiver.Windows/NetworkChangeRecoveryService.cs
- src/WinAirReceiver.Windows/TrayApplicationContext.cs
- src/WinAirReceiver.Windows/ReceiverHost.cs
- src/WinAirReceiver.Windows/WindowsDataProtector.cs
- src/WinAirReceiver.Windows/TextInputDialog.cs
- src/WinAirReceiver.Windows/DiagnosticsForm.cs
- src/WinAirReceiver.Windows/DiagnosticsLogExporter.cs
- src/WinAirReceiver.Windows/ReceiverDiagnostics.cs
- src/WinAirReceiver.Windows/ReceiverDiagnosticsSnapshot.cs
- src/WinAirReceiver.Windows/WindowsReceiverSettings.cs
- src/WinAirReceiver.Windows/WindowsReceiverSettingsStore.cs
- src/WinAirReceiver.Windows/WindowsStructuredLogger.cs
- scripts/week5-test.cmd
- scripts/week5-summarize-lifecycle-logs.cmd
- scripts/p1w4-publish-windows.cmd
- scripts/p1w4-release-smoke.cmd
- scripts/p5w1-release-verify.cmd
- scripts/p5w1-release-verify.ps1
- scripts/p5w2-fresh-machine-smoke.cmd
- scripts/p5w2-fresh-machine-smoke.ps1
- scripts/p5w3-iphone-playback-regression.cmd
- scripts/p5w3-iphone-playback-regression.ps1
- scripts/package-release.cmd
- scripts/package-release.ps1
- scripts/p2w2-summarize-now-playing-logs.cmd
- tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/RtspIntegrationSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/MdnsSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/NetworkSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/AlacTestFrames.cs
- docs/week1-status.md
- docs/week2-status.md
- docs/week3-status.md
- docs/week4-status.md
- docs/week5-status.md
- docs/p1-week1-status.md
- docs/p1-week2-status.md
- docs/p1-week3-status.md
- docs/p1-week4-status.md
- docs/p2-week1-status.md
- docs/p2-week2-status.md
- docs/p3-week1-status.md
- docs/p3-week2-status.md
- docs/p3-week3-status.md
- docs/p3-week4-status.md
- docs/p4-week1-status.md
- docs/p4-week2-status.md
- docs/p4-week3-status.md
- docs/p4-week4-status.md
- docs/p4-week5-status.md
- docs/p4-week6-status.md
- docs/p5-week1-status.md
- docs/p5-week2-status.md
- docs/p5-week3-status.md
- docs/p5-week4-status.md
- docs/release-notes.md
- docs/release-packaging.md
- docs/release-packaging-status.md
- docs/roadmap.md

Validation already run:
- .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Core\WinAirReceiver.Core.csproj
- .\.dotnet\dotnet.exe build .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\poc-pcm\"
- .\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-verify\"
- .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- .\scripts\week3-test.ps1 -Interface 127.0.0.1 -RtspPort 5055 -ConfigDir .\logs\week3-script-smoke -RunSeconds 1 -SkipSummary
- .\scripts\week3-test.ps1 -Interface 192.168.50.194 -RtspPort 5000 -ConfigDir .\logs\week3-port-check -RunSeconds 1 -SkipBuild -SkipSummary correctly reported existing `WinAirReceiver.Poc` PID 21344 on port 5000.
- .\scripts\week3-summarizer-smoke.ps1
- .\scripts\week3-summarizer-smoke.ps1 after the Rice bit-drift fix
- .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj
- .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- .\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-wasapi-verify\"
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-buffering-verify\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w1-verify\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c scripts\week5-lifecycle-smoke.cmd
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w2-verify\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c scripts\week5-lifecycle-smoke.cmd
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-verify\
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-diagnostics-fix\
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-diagnostics-fix2\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p1w4-build2\
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c scripts\p1w4-publish-windows.cmd
- cmd /c scripts\p1w4-release-smoke.cmd
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w4-verify\
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2w1-build\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore -p:OutDir=artifacts\poc-p2w1-build\
- cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -- --smoke --config-dir artifacts\p2w1-smoke
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p2w1-verify\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2-metadata-refresh-build\
- cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2w2-build\
- cmd /c scripts\p2w2-summarize-now-playing-logs.cmd -LogFile "test_log(temp)\winaireceiver-windows-20260706-220135.jsonl"
- cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -- --smoke --config-dir artifacts\p2w2-smoke
- cmd /c tar -tf artifacts\p2w2-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p2w2-verify\
- cmd /c scripts\week5-lifecycle-smoke.cmd
- cmd /c scripts\week5-test.cmd -Interface 127.0.0.1 -RtspPort 5062 -ConfigDir .\logs\week5-script-smoke -RunSeconds 1 -SkipBuild -SkipSummary -StopExisting
- cmd /c scripts\week5-summarize-lifecycle-logs.cmd -LogDir .\logs\week5-lifecycle
- cmd /c scripts\p2w2-summarize-now-playing-logs.cmd -LogFile "test_log(temp)\winaireceiver-windows-20260706-232703.jsonl" -AllowMetadataProblems
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w1-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w1-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w1-smoke
- cmd /c tar -tf artifacts\p3w1-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-smoke
- cmd /c tar -tf artifacts\p3w2-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c type artifacts\p3w2-smoke\smoke-result.txt
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-auth-fix-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-auth-fix-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-auth-fix-smoke
- cmd /c tar -tf artifacts\p3w2-auth-fix-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c type artifacts\p3w2-auth-fix-smoke\smoke-result.txt
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-fallback-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-fallback-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-fallback-smoke
- cmd /c tar -tf artifacts\p3w2-digest-fallback-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c type artifacts\p3w2-digest-fallback-smoke\smoke-result.txt
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-realm-fix-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-realm-fix-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-realm-fix-smoke
- cmd /c tar -tf artifacts\p3w2-realm-fix-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c type artifacts\p3w2-realm-fix-smoke\smoke-result.txt
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w2-digest-broad-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w2-digest-broad-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w2-digest-broad-smoke
- cmd /c tar -tf artifacts\p3w2-digest-broad-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c type artifacts\p3w2-digest-broad-smoke\smoke-result.txt
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w1-mdns-ipv6-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w1-mdns-ipv6-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w1-mdns-ipv6-smoke
- cmd /c type artifacts\p4w1-mdns-ipv6-smoke\smoke-result.txt
- cmd /c tar -tf artifacts\p4w1-mdns-ipv6-smoke\winaireceiver-smoke-diagnostics.zip
- cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
- cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w2-mdns-ipv6-runtime-verify\
- cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w2-mdns-ipv6-runtime-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w2-mdns-ipv6-runtime-smoke
- cmd /c type artifacts\p4w2-mdns-ipv6-runtime-smoke\smoke-result.txt
- cmd /c tar -tf artifacts\p4w2-mdns-ipv6-runtime-smoke\winaireceiver-smoke-diagnostics.zip
- .\scripts\week3-test.ps1 -Interface 127.0.0.1 -RtspPort 5057 -ConfigDir .\logs\week4-wasapi-smoke -RunSeconds 1 -SkipSummary
- manual iPhone RTP reception test passed
- manual iPhone AES/ALAC diagnostic test passed
- manual iPhone PCM diagnostic test passed after the compressed Rice fix
- Default solution build may be blocked by an already-running `WinAirReceiver.Poc` process holding the default PoC output DLL open; the redirected `OutDir` solution build passes.
- Week 3 manual log summarizer added:
  - `.\scripts\week3-test.ps1 -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90`
  - CMD equivalent: `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90`
  - Optional when the old PoC is still holding port 5000: add `-StopExisting`. It only stops `WinAirReceiver.Poc` processes whose path is inside this repository.
  - The script now defaults to the normal PoC bin output under `src\WinAirReceiver.Poc\bin\Debug\net10.0`, matching earlier successful iPhone tests. The previous `artifacts\poc-pcm` path can be selected with `-UseArtifactsOutput`, but it may need a separate Windows Firewall allow rule.
  - `.\scripts\week3-summarize-pcm-logs.ps1 -LogDir .\logs\pcm-manual`
  - CMD equivalent: `scripts\week3-summarize-pcm-logs.cmd -LogDir .\logs\pcm-manual`
  - Pass condition: at least three sampled RTP data packets with `pcmDecoded=true`, `pcmBytes=1408`, `pcmSampleCount=352`, `pcmChannelCount=2`, `pcmBitsPerSample=16`, at least one non-silent decoded packet, no `pcmDecodeError`, and no `alacFrameHeaderError`.

Important constraints:
- .secrets/, .dotnet/, artifacts/, logs/ are ignored and must not be committed.
- The RAOP key file is local-only. Do not print or commit key material.
- The current cwd in Codex may still be G:\git repositories\Shairport4w, but the actual project is G:\git repositories\WinAirReceiver and may require escalated filesystem access.

Important current boundary:
- The roadmap item "AES and ALAC pipeline produces PCM buffers" is implemented and covered by automated smoke tests.
- WASAPI shared-mode playback to the default Windows output device is manually validated and the roadmap item is marked complete.
- Playback stability item is complete based on the accepted 30-minute run. The 2026-07-05 22:31 run reached PCM summarizer PASS with 2259 sampled RTP data packets, 0 `pcmDecodeError`, 0 `alacFrameHeaderError`, no RTSP/RTP receiver failures, and stopped because `-RunSeconds 1800` elapsed.
- The previous WASAPI startup/burst buffering issue has been addressed in code and user follow-up testing reported no perceived startup stutter.
- P1 first usable release is complete enough to proceed to P2. Published exe iPhone playback and diagnostics export passed manually. Real output-device physical unplug/replug recovery is not exhaustively stress-tested; keep it as a residual release-validation risk.
- P2 Playback Experience is complete enough to proceed to P3. P2-W1 and P2-W2 are implemented, automated-test validated, and manually/log validated with real iPhone media. The final 2026-07-06 23:27 follow-up retest showed the volume/session fixes behaving normally.
- P3-W1 DACP remote control is implemented and automated-test/build/smoke validated. Real iPhone tray command behavior still needs manual validation with active playback because DACP endpoint discovery depends on the sender advertising `_dacp._tcp.local.` while the AirPlay route is active.
- P3-W2 optional AirPlay password is implemented and automated-test/build/smoke/manual-iPhone validated, including the uppercase intermediate-hash Digest compatibility case. Manual validation passed for password prompt, correct-password playback, track changes, password changes re-prompting, and stale/cached credential rejection with redacted logs.
- P3-W3 authorization/password log redaction and security verification is implemented and automated-test/build/smoke validated. Local JSONL writing and diagnostics-exported historical JSONL logs share the same redaction safety net.
- P3-W4 configuration reset and migration is implemented and automated-test/build/smoke validated. AirPlay passwords are protected at rest with Windows DPAPI and legacy plaintext settings are migrated. Real tray menu reset click behavior has not been manually exercised, but the store migration/reset path is covered by Windows smoke.
- P4-W1 mDNS IPv6/AAAA protocol groundwork is implemented and automated-test/build/smoke validated. That slice added protocol-level AAAA support and was followed by P4-W2 socket groundwork.
- P4-W2 mDNS IPv6 runtime socket selection groundwork is implemented and automated-test/build/smoke validated. `MdnsPublisher` can create IPv6-only mDNS sockets for IPv6 profiles using `ff02::fb` plus an interface index, but Windows/PoC still select IPv4 interfaces and RTSP remains on the existing IPv4 path.
- P4-W3 app-level IPv6 interface selection and RTSP binding is implemented and automated-test/build/smoke validated. Explicit IPv6 selection is available, RTSP/RTP IPv6 loopback binding is covered, and automatic Windows/PoC selection still keeps the validated IPv4 path. DACP discovery remains IPv4-only.
- P4-W4 more complete multi-interface behavior is implemented and automated-test/build/smoke validated. Automatic mode now publishes the same RAOP receiver on every eligible private IPv4 interface and binds RTSP to `0.0.0.0` only when multiple IPv4 publish candidates exist. Apple-Challenge, RTP UDP binding, and DACP endpoint resolution use the accepted RTSP connection's local address. IPv6 remains explicit opt-in; network-change recovery is covered by P4-W5.
- P4-W5 network-change recovery is implemented and automated-test/build/smoke/manual-accepted. The Windows tray host debounces Windows network address/availability events, restarts the receiver when start intent is active even if the runtime fell to `Stopped` or `Faulted`, skips restart during recent active RTP data to reduce Windows Wi-Fi UI jitter interruptions, and rebuilds mDNS/RTSP/RTP/DACP network state from current settings. PoC remains explicit-run. Known residual: Windows Wi-Fi UI/network jitter can still interrupt playback, but current impact is accepted for P4-W5.
- P4-W6 mDNS dependency replacement audit is implemented and automated-test/build/smoke validated. There is no external mDNS/DNS-SD dependency; the focused in-repo implementation covers current RAOP advertisement and DACP parsing needs, with hardened DNS compression parsing. Default discovery/playback remains on the validated IPv4 path, and IPv6 remains explicit opt-in.
- IPv6 real-device validation is intentionally skipped for now. The user's current `ipconfig /all` showed the active `WLAN` adapter has IPv4 `192.168.50.194` but no `fe80::...%scope` link-local IPv6 address; only Hyper-V/VMware virtual adapters have link-local IPv6, which is not useful for iPhone Wi-Fi AirPlay discovery. Do not enable default IPv6 discovery/playback from this environment.
- P5-W1 release candidate verification is implemented and automated-run validated. `scripts\p5w1-release-verify.cmd -NoRestore` now runs tests, build, publish, published-exe smoke, diagnostics zip checks, smoke-result checks, release file-shape checks, and `git diff --check`. The latest run passed and wrote `artifacts\p5w1-release-verify\release-verification.txt`.
- P5-W2 fresh-machine-style release smoke is implemented and automated-run validated. `scripts\p5w2-fresh-machine-smoke.cmd -NoRestore` publishes the Windows host, copies only the published exe into an isolated `%TEMP%` stage outside the repository tree, runs smoke with `--require-no-raop-key`, and verifies `raopKeyConfigured=False`, `requireNoRaopKeySatisfied=True`, diagnostics zip shape, and absence of repository-local `.secrets` / `raop-key.b64` references in copied smoke artifacts. The latest run passed and wrote `artifacts\p5w2-fresh-machine-smoke\fresh-machine-smoke.txt`.
- P5-W3 published-exe iPhone playback regression is manually/log validated. The run used `scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PublishDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression\release\win-x64" -ArtifactsDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression"`, produced `artifacts\p5w3-iphone-playback-regression\iphone-playback-regression.txt` with PASS, and exported diagnostics at `artifacts\p5w3-iphone-playback-regression\config\winaireceiver-diagnostics-20260708-001729.zip`. Summary: 1 successful playback session, 71 sampled RTP data packets, 71 decoded PCM packets, 71 playback-accepted packets, 2 distinct tracks, 0 PCM/ALAC/playback/RTSP/RTP/receiver failures.
- P5-W4 release notes and known-issues review is complete. `README.md`, `README.zh-CN.md`, and `docs\release-notes.md` now describe the release-candidate feature set, validation evidence, and known issues. The full P0-P5 roadmap is now complete.
- Week 5 lifecycle validation passed:
  - command: `scripts\week5-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\week5-lifecycle -RunSeconds 600 -StopExisting`
  - log: `logs\week5-lifecycle\winaireceiver-poc-20260706-000850.jsonl`
  - summary: 4 RTSP client connections/disconnects, 4 RAOP decrypt-ready sessions, 220 sampled decoded PCM packets, 220 sampled playback accepted packets, 0 PCM decode errors, 0 ALAC header errors, 0 playback write problems, 0 RTSP/RTP failures, 3 inferred reconnect cycles, 4 inferred pause/resume cycles
  - user-observed result: playback felt smooth
- Live iPhone PCM validation passed for the fixed decoder. The sampled data packets confirmed stable `pcmDecoded=true`, `pcmBytes=1408`, `pcmSampleCount=352`, `pcmChannelCount=2`, no `pcmDecodeError`, no `alacFrameHeaderError`, non-silent audio frames, and pause/silence all-zero frames.
- The old PoC process may still be running from the previous manual test and may need to be stopped/restarted before full solution build or a new manual run.
- Manual run at 2026-07-05 20:10 using `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90 -StopExisting` did not reach RTSP:
  - log: `logs\pcm-manual\winaireceiver-poc-20260705-201039.jsonl`
  - `mdns_response_sent=6`
  - `client_connected=0`
  - RTSP methods: none
  - `raop_audio_stream_configured=0`
  - interpretation: iPhone queried mDNS but never opened TCP/RTSP, so ALAC/PCM was not exercised.
- Manual run at 2026-07-05 20:27 using `scripts\week3-test.cmd -Name "Windows AirPlay PCM" -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual2 -RunSeconds 90 -StopExisting` also did not reach RTSP:
  - mDNS questions included `_raop._tcp.local.`, `_airplay._tcp.local.`, `_airplay-bds._tcp.local.`, and AAAA for `winaireceiver-145afc3f73dd.local.`
  - interpretation: discovery reached the PoC, but no TCP/RTSP followed. Because that run used `artifacts\poc-pcm\WinAirReceiver.Poc.exe`, Windows Firewall path-based blocking is a likely cause; script now defaults to the normal bin output path.
- Manual run at 2026-07-05 20:33 using `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual3 -RunSeconds 90 -StopExisting` reached live PCM diagnostics:
  - log: `logs\pcm-manual3\winaireceiver-poc-20260705-203359.jsonl`
  - `client_connected=1`
  - RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH
  - `raop_audio_stream_configured=1`
  - `decryptReady=true=1`
  - sampled RTP data packets: 116
  - ALAC header valid packets: 116
  - PCM decoded packets: 112
  - PCM expected shape matches: 112
  - PCM non-silent packets: 107
  - PCM decode error packets: 4
  - interpretation: live AirPlay route, RTSP, AES, ALAC headers, PCM shape, channel layout, and non-silent stats were proven; the sparse decode errors pointed to compressed Rice bit drift in the decoder.
- Follow-up fix after the 20:33 run:
  - `src/WinAirReceiver.Core/Alac/AlacFrameDecoder.cs`: corrected compressed Rice `extraBits` handling so `extraBits > 1` consumes all bits and `extraBits <= 1` rewinds one bit, matching the ALAC reference behavior.
  - `tests/WinAirReceiver.Core.Tests/AlacTestFrames.cs`, `tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs`, `tests/WinAirReceiver.Core.Tests/Program.cs`: added and registered a `k=2` extra-bit regression test.
  - validation rerun passed: `.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`, `.\scripts\week3-summarizer-smoke.ps1`, and `.\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-verify\"`.
- Manual run at 2026-07-05 21:10 using `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual4 -RunSeconds 90 -StopExisting` passed with the fixed decoder:
  - log: `logs\pcm-manual4\winaireceiver-poc-20260705-211054.jsonl`
  - manual actions: connected from iPhone, played audio, skipped tracks twice, then paused
  - RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, TEARDOWN
  - sampled RTP data packets: 48
  - ALAC header valid packets: 48
  - ALAC header error packets: 0
  - PCM decoded packets: 48
  - PCM decode error packets: 0
  - PCM expected shape matches: 48
  - PCM non-silent packets: 30
  - silent PCM packets: 18
  - interpretation: Week 3 live PCM diagnostics are complete; the fixed decoder handled playback, two track changes, pause/silence, AES decrypt, ALAC headers, and PCM reconstruction without sampled decode errors.

Historical next task (superseded on 2026-07-23 by the P9 handoff above): choose the final public
version name and package the P0–P5 candidate. Do not execute this historical instruction while P9 is
the active queue. Keep default IPv6 discovery/playback disabled unless a separate real iOS IPv6
validation slice is planned.
```
