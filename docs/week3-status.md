# Week 3 Status

## Completed

- Implemented diagnostic ALAC frame decoding to PCM buffers.
- Added 16-bit mono/stereo ALAC decode support for the current RAOP PoC path:
  - uncompressed ALAC frames
  - compressed Rice residual decoding
  - zero-run decoding
  - predictor warm-up and LPC reconstruction
  - stereo decorrelation/unmix
  - interleaved little-endian PCM output
- Kept playback out of scope. No WASAPI output was added in this milestone.
- Extended RAOP packet diagnostics:
  - header parsing remains available as a separate diagnostic stage
  - PCM decode success/failure is reported separately from ALAC header validity
  - decoded PCM byte count, sample count, channel count, bit depth, byte order, and interleaving are logged
  - per-channel minimum, maximum, peak absolute value, mean, zero count, first sample, and last sample are logged
  - PCM sample bytes are not logged
- Added automated smoke coverage for:
  - uncompressed mono ALAC frame to PCM
  - uncompressed stereo ALAC frame to PCM
  - compressed mono all-zero ALAC frame to PCM
  - compressed all-zero ALAC frame to PCM
  - compressed nonzero residual ALAC frame to PCM
  - compressed Rice `k > 1` extra-bit decoding without bit drift
  - compressed stereo decorrelation/unmix to PCM
  - RTP loopback packet carrying AES-encrypted ALAC data that decrypts and reports PCM diagnostics
  - PCM log summarizer PASS path using a synthetic JSONL log

## Validation

- `.\.dotnet\dotnet.exe build .\src\WinAirReceiver.Core\WinAirReceiver.Core.csproj`
- `.\.dotnet\dotnet.exe build .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `.\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\poc-pcm\"`
- `.\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-verify\"`
- `.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `.\scripts\week3-test.ps1 -Interface 127.0.0.1 -RtspPort 5055 -ConfigDir .\logs\week3-script-smoke -RunSeconds 1 -SkipSummary`
- `.\scripts\week3-test.ps1 -Interface 192.168.50.194 -RtspPort 5000 -ConfigDir .\logs\week3-port-check -RunSeconds 1 -SkipBuild -SkipSummary` correctly reported existing `WinAirReceiver.Poc` PID 21344 on port 5000.
- `.\scripts\week3-summarizer-smoke.ps1`
- `cmd /c scripts\week3-test.cmd -Interface 127.0.0.1 -RtspPort 5056 -ConfigDir .\logs\week3-cmd-smoke -RunSeconds 1 -SkipSummary`
- `cmd /c scripts\week3-summarize-pcm-logs.cmd -LogFile artifacts\week3-summarizer-smoke\synthetic-pass.jsonl`
- After the 2026-07-05 20:33 manual run exposed sparse `pcmDecodeError` packets, fixed compressed Rice extra-bit rewind behavior and reran:
  - `.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
  - `.\scripts\week3-summarizer-smoke.ps1`
  - `.\.dotnet\dotnet.exe build .\WinAirReceiver.sln -p:OutDir="G:\git repositories\WinAirReceiver\artifacts\solution-verify\"`

The default full solution build can still be blocked if an existing `WinAirReceiver.Poc` process is holding the default PoC output DLL open. The solution builds cleanly when redirected to an ignored `artifacts` output directory.

## Current Boundary

- The PCM path is implemented and automatically verified with synthetic ALAC/RTP packets.
- Live iPhone traffic has confirmed the fixed decoder with stable PCM diagnostics, non-silent playback frames, pause/silence frames, no `pcmDecodeError`, and no `alacFrameHeaderError`.
- WASAPI playback can start next; keep playback work separate from the diagnostic PCM proof already completed here.

## Manual iPhone Check

Run the Week 3 diagnostic script, connect from iPhone, and play audio while it is running. The script builds and runs the default PoC output under `src\WinAirReceiver.Poc\bin\Debug\net10.0`, matching the path used by the earlier successful iPhone tests, then summarizes the latest PCM log after the PoC exits:

PowerShell:

```powershell
.\scripts\week3-test.ps1 -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90
```

CMD:

```cmd
scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90
```

If the previous PoC is still holding port 5000 and is from this repository, the script can stop it before starting the updated build:

PowerShell:

```powershell
.\scripts\week3-test.ps1 -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90 -StopExisting
```

CMD:

```cmd
scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90 -StopExisting
```

If you run the PoC separately, summarize the latest log and get a pass/fail interpretation with:

PowerShell:

```powershell
.\scripts\week3-summarize-pcm-logs.ps1 -LogDir .\logs\pcm-manual
```

CMD:

```cmd
scripts\week3-summarize-pcm-logs.cmd -LogDir .\logs\pcm-manual
```

The expected pass condition is at least three sampled RTP data packets with `pcmDecoded=true`, `pcmBytes=1408`, `pcmSampleCount=352`, `pcmChannelCount=2`, `pcmBitsPerSample=16`, at least one non-silent decoded packet, no `pcmDecodeError`, and no `alacFrameHeaderError`.

Use the iOS Control Center / Now Playing audio output picker. Do not use AirDrop. A successful AirPlay audio route should stop playback from the iPhone speaker and should log `client_connected` before any PCM diagnostics can appear.

If Windows Firewall prompts or silently blocks the PoC, allow the executable shown by the script. The default executable path is preferred because it matches the earlier successful manual tests. The old `artifacts\poc-pcm` output can still be used with `-UseArtifactsOutput`, but it may require a separate firewall allow rule.

## Manual Run 2026-07-05 20:10

- Command: `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual -RunSeconds 90 -StopExisting`
- Log: `logs\pcm-manual\winaireceiver-poc-20260705-201039.jsonl`
- Result: failed before RAOP setup.
- Evidence:
  - `mdns_response_sent`: 6
  - `client_connected`: 0
  - RTSP methods: none
  - `raop_audio_stream_configured`: 0
  - RTP data packets: 0
- Interpretation: the iPhone queried the receiver over mDNS, but never opened the RTSP TCP connection. This run did not test ALAC/PCM. Reselect the receiver from the AirPlay audio output picker; if it still only plays on the iPhone speaker, retry with a cache-busting receiver name such as `-Name "Windows AirPlay PCM"`.
- Follow-up: `week3-test.ps1` now defaults back to the normal PoC bin output path instead of `artifacts\poc-pcm`, because Windows Firewall may treat those as different inbound programs.

## Manual Run 2026-07-05 20:33

- Command: `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual3 -RunSeconds 90 -StopExisting`
- Log: `logs\pcm-manual3\winaireceiver-poc-20260705-203359.jsonl`
- Result: live AirPlay audio reached PCM diagnostics, but the strict summarizer failed due to sparse PCM decode errors.
- Evidence from the summarizer:
  - `client_connected`: 1
  - RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH
  - `raop_audio_stream_configured`: 1
  - `decryptReady=true`: 1
  - sampled RTP data packets: 116
  - valid ALAC headers: 116
  - PCM decoded packets: 112
  - PCM expected shape matches: 112
  - PCM non-silent packets: 107
  - PCM decode error packets: 4
- Interpretation: the AirPlay route, RTSP handshake, AES decrypt, ALAC frame headers, PCM buffer shape, channel layout, and non-silent sample statistics were all proven on live traffic. The 4 decode errors pointed to compressed Rice extra-bit bit drift in the decoder, not to discovery, RTSP, AES, or PCM buffer-shape failure.
- Follow-up: compressed Rice `extraBits` handling was corrected to match the ALAC reference behavior, and a `k=2` extra-bit regression test was added. A new manual iPhone run is required because the old log does not contain decrypted ALAC frame bytes and cannot be replayed through the fixed decoder.

## Manual Run 2026-07-05 21:10

- Command: `scripts\week3-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\pcm-manual4 -RunSeconds 90 -StopExisting`
- Log: `logs\pcm-manual4\winaireceiver-poc-20260705-211054.jsonl`
- Manual actions: connected from iPhone, played audio, skipped tracks twice, then paused.
- Result: PASS.
- Evidence from the summarizer:
  - `client_connected`: 1
  - RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, TEARDOWN
  - `raop_audio_stream_configured`: 1
  - `decryptReady=true`: 1
  - sampled RTP data packets: 48
  - valid ALAC headers: 48
  - ALAC header error packets: 0
  - PCM decoded packets: 48
  - PCM decode error packets: 0
  - PCM expected shape matches: 48
  - PCM non-silent packets: 30
  - silent PCM packets: 18
- Last decoded packet was an all-zero 352-sample stereo frame, matching the pause/silence path while preserving the same PCM shape: `pcmBytes=1408`, `pcmSampleCount=352`, `pcmChannelCount=2`, `pcmBitsPerSample=16`.
- Interpretation: Week 3 live PCM diagnostics are complete. The fixed decoder handled playback, two track changes, pause/silence, AES decrypt, ALAC headers, and PCM buffer reconstruction without sampled decode errors.

## Next

- Start Week 4 / next milestone: WASAPI shared-mode playback from the trusted PCM buffer path.
- Keep the existing PCM diagnostics in place while adding playback so output-device issues stay distinguishable from decode issues.
