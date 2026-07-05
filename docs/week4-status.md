# Week 4 Status

## Completed

- Started WASAPI shared-mode playback plumbing from the trusted PCM buffer path.
- Added `IPcmAudioSink` in Core so RTP/RAOP decode can hand decoded PCM to playback without making Core Windows-specific.
- RTP data packets now decode RAOP/AES/ALAC/PCM on every data packet when audio is configured; sampled `rtp_udp_packet` diagnostics remain enabled.
- Added playback diagnostics beside existing PCM diagnostics:
  - `pcmPlaybackEnabled`
  - `pcmPlaybackAccepted`
  - submitted/dropped frame and byte counts
  - available/padding frame counts from the sink when available
  - playback error text when output write fails
- Added warning log `audio_playback_write_problem` for sink failures or drops, separate from RTP/AES/ALAC/PCM decode failures.
- Reset playback on RECORD, PAUSE, FLUSH, and TEARDOWN so output buffering problems are visible separately from stream decode state.
- Added a Windows PoC `WasapiSharedAudioSink` using WASAPI shared-mode default render output with PCM autoconvert/default-quality flags. No new NuGet dependency was added.
- Manual iPhone AirPlay test on 2026-07-05 22:16 confirmed Windows default output playback produced audible sound.
- Manual 30-minute iPhone AirPlay run on 2026-07-05 22:31 completed by script timeout, not by receiver failure. User accepted the run as passing; audio had brief repeated stutter during initial connection, then became normal.
- Follow-up WASAPI buffering work increased the shared buffer request, added startup prebuffering, and waits briefly for device buffer space instead of immediately dropping sampled frames during bursts. A follow-up user test on 2026-07-05 reported no perceived startup stutter.

## Validation

- `.\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj`
- `.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `.\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-wasapi-verify\"`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-buffering-verify\`
- `.\scripts\week3-test.ps1 -Interface 127.0.0.1 -RtspPort 5057 -ConfigDir .\logs\week4-wasapi-smoke -RunSeconds 1 -SkipSummary`
- `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\wasapi-manual -RunSeconds 120 -StopExisting`
- `.\scripts\week3-summarize-pcm-logs.ps1 -LogDir .\logs\wasapi-manual`
- `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\wasapi-30min -RunSeconds 1800 -StopExisting`
- `scripts\week3-summarize-pcm-logs.cmd -LogDir .\logs\wasapi-30min`

Manual WASAPI playback run:

- Log: `logs\wasapi-manual\winaireceiver-poc-20260705-221650.jsonl`
- iPhone: `192.168.50.220`
- RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, TEARDOWN
- RAOP configured/decrypt ready: 2 sessions
- sampled RTP data packets: 58
- ALAC header errors: 0
- PCM decode errors: 0
- PCM expected shape matches: 58
- non-silent PCM packets: 22
- WASAPI initialized: 1
- sampled playback accepted packets: 58
- user-observed result: Windows default output device produced audible sound

Manual 30-minute playback run:

- Log: `logs\wasapi-30min\winaireceiver-poc-20260705-223108.jsonl`
- Duration: 2026-07-05 22:31:08 to 23:01:08, stopped by `-RunSeconds 1800`.
- iPhone: `192.168.50.220`
- RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH
- `TEARDOWN`: 0
- `rtsp_read_failed`: 0
- RTP receiver failures/socket errors: 0
- sampled RTP data packets: 2259
- ALAC header errors: 0
- PCM decode errors: 0
- PCM expected shape matches: 2259
- non-silent PCM packets: 2212
- WASAPI initialized: 1
- sampled playback accepted packets: 2259
- user-observed result: brief repeated stutter during initial connection, then normal playback

## Current Boundary

- Automated coverage verifies the decoded PCM buffer is written to an audio sink and that PCM diagnostics remain present.
- The PoC starts with `audio_playback_sink_configured` and RTSP listener diagnostics showing the WASAPI sink.
- The roadmap item "WASAPI plays to the default Windows output device" is complete.
- The roadmap item "Playback remains stable for 10 minutes" is complete based on the accepted 30-minute manual run.
- The previous startup stutter follow-up has been addressed in code, and the user reported no perceived stutter in follow-up iPhone testing.
