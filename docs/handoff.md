# Handoff Prompt

Copy this into the next conversation:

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

Key implementation files:
- src/WinAirReceiver.Core/Mdns/MdnsPublisher.cs
- src/WinAirReceiver.Core/Rtsp/RtspServer.cs
- src/WinAirReceiver.Core/Alac/*
- src/WinAirReceiver.Core/Audio/IPcmAudioSink.cs
- src/WinAirReceiver.Core/Audio/WasapiSharedAudioSink.cs
- src/WinAirReceiver.Core/Audio/WasapiAudioDeviceEnumerator.cs
- src/WinAirReceiver.Core/Audio/WasapiSharedAudioSinkOptions.cs
- src/WinAirReceiver.Core/Raop/*
- src/WinAirReceiver.Core/Rtp/RtpPacketHeader.cs
- src/WinAirReceiver.Core/Rtp/RtpUdpSession.cs
- src/WinAirReceiver.Poc/Program.cs
- src/WinAirReceiver.Windows/Program.cs
- src/WinAirReceiver.Windows/TrayApplicationContext.cs
- src/WinAirReceiver.Windows/ReceiverHost.cs
- src/WinAirReceiver.Windows/TextInputDialog.cs
- src/WinAirReceiver.Windows/WindowsReceiverSettings.cs
- src/WinAirReceiver.Windows/WindowsReceiverSettingsStore.cs
- src/WinAirReceiver.Windows/WindowsStructuredLogger.cs
- scripts/week5-test.cmd
- scripts/week5-summarize-lifecycle-logs.cmd
- tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/RtspIntegrationSmokeTests.cs
- tests/WinAirReceiver.Core.Tests/AlacTestFrames.cs
- docs/week1-status.md
- docs/week2-status.md
- docs/week3-status.md
- docs/week4-status.md
- docs/week5-status.md
- docs/p1-week1-status.md
- docs/p1-week2-status.md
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
- cmd /c scripts\week5-lifecycle-smoke.cmd
- cmd /c scripts\week5-test.cmd -Interface 127.0.0.1 -RtspPort 5062 -ConfigDir .\logs\week5-script-smoke -RunSeconds 1 -SkipBuild -SkipSummary -StopExisting
- cmd /c scripts\week5-summarize-lifecycle-logs.cmd -LogDir .\logs\week5-lifecycle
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
- P1-W1 and P1-W2 are implemented in code. P1-W2 tray UI interaction and real output-device switching/disconnect recovery still need manual validation.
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

Next task: start P1-W3 by adding diagnostics/log export/troubleshooting UI to the tray host, then run manual tray-host iPhone lifecycle and output-device validation.
```
