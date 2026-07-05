# Week 2 Status

## Completed

- Added UDP receivers for the RTSP SETUP allocated data, control, and timing ports.
- Reused the leased UDP sockets so there is no port handoff race between SETUP response generation and packet reception.
- Added structured RTP diagnostics:
  - receiver start and stop events with bound ports and packet counts
  - sampled packet events with channel, local port, remote endpoint, byte count, and packet count
  - parsed RTP header fields when the packet has a valid RTP v2 header
- Added an automated loopback smoke test that performs OPTIONS, SETUP, RECORD, sends an RTP packet to the allocated data port, and verifies the structured packet log.
- Verified with iPhone on 2026-07-05:
  - Windows IP: 192.168.50.194
  - iPhone IP: 192.168.50.220
  - SETUP allocated data/control/timing ports successfully.
  - `rtp_udp_receivers_started` logged for data/control/timing ports.
  - `rtp_udp_packet` logged on the data channel with payload type 96 and increasing sequence/timestamp values.
  - `rtp_udp_packet` logged on the control channel.
  - Data packet count reached at least 2400 during the sample run.
- Started diagnostic AES/ALAC plumbing toward PCM output:
  - ANNOUNCE audio parameters are retained on the RTSP session.
  - `rsaaeskey` can be unwrapped through the local RAOP private key with RSA OAEP/SHA-1 without logging key material.
  - RTP data payload ranges account for CSRC, extension, and padding fields.
  - Sampled data-packet logs now include RAOP format fields, decrypt readiness, AES encrypted-block/trailing-byte counts, and ALAC frame-header metadata when decrypt succeeds.
  - ALAC parsing is intentionally header/metadata-only for this milestone; PCM reconstruction and playback are still pending.
- Manual iPhone retest on 2026-07-05 confirmed the AES/ALAC diagnostic path with live traffic:
  - `apple_challenge_response_created`, ANNOUNCE, SETUP, and RECORD completed.
  - `raop_audio_stream_configured` reported `aesKeyBytes=16` and `decryptReady=true`.
  - RTP data packets reported AES block counts and trailing plain byte counts.
  - ALAC frame headers parsed successfully with `alacFrameHeaderValid=true`, stereo `ChannelPair`, `alacSampleCount=352`, and `pcmExpectedBytes=1408`.

## Validation

- `.\.dotnet\dotnet.exe build .\WinAirReceiver.sln`
- `.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`

## Next

- Week 2 diagnostic scope is complete.
- ALAC frame decoding to PCM samples is tracked in `docs/week3-status.md`.
- Keep playback out until PCM buffers are validated with live iPhone diagnostics.
