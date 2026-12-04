# 06 - P8 Sender Timing

Context:

- P8 MVP is system-mix loopback only.
- `IPcmAudioSource` should be generic so per-app loopback is later additive.
- Sender MVP first targets WinAirReceiver itself.
- Timing/sync byte layout in `implementation-guidance.md` is detailed but explicitly asks for Wireshark + source-comment cross-check before trusting exact offsets.

## Questions For Fable 5

1. Timing packet layout review artifacts.

   Proposed:
   - Build pure encoders/decoders from the current guidance.
   - Add byte-level tests from hand-written vectors.
   - Before hardware/shairport interop, compare against:
     - Wireshark capture of a known-good sender.
     - shairport-sync comments/docs, not copied code.

   Requested ruling:
   - What exact captures/reference cases should be used?
   - Should Fable 5 review byte vectors before implementation proceeds past self-target?

2. NTP clock abstraction.

   Proposed:
   - Inject a sender clock interface for tests.
   - Production clock converts `DateTimeOffset.UtcNow` or high-resolution monotonic time into NTP.
   - RTP timestamp advances by sample count, not wall-clock alone.

   Requested ruling:
   - Preferred production clock source: wall clock, `Stopwatch` anchored to an NTP epoch, or mixed?
   - Required tolerance for timestamp tests.

3. Initial latency.

   Proposed:
   - Parse `Audio-Latency` from RECORD response.
   - If absent, use conservative fallback only for self-target and log warning.
   - Pre-buffer at least the advertised latency.

   Requested ruling:
   - Fallback latency value if target omits header.
   - Whether self-target test should require exact `6174`.
   - Whether shairport/hardware should fail if latency is absent.

4. Sync cadence.

   Current guidance:
   - First sync immediate with marker.
   - Start periodic sync at 1 Hz.

   Requested ruling:
   - Confirm 1 Hz for self-target MVP.
   - What receiver metric thresholds justify changing cadence?
   - Should sync be tied to audio packet sending loop or independent timer?

5. Retransmit.

   Current guidance:
   - Not in MVP.
   - Log `0x55` requests but do not service until P8.3.

   Requested ruling:
   - For shairport-sync unencrypted interop, can retransmit still be omitted?
   - At what point does a packet ring buffer become mandatory?

6. Loopback round-trip acceptance.

   Proposed automated integration:
   - Start in-process `RtspServer`.
   - Use synthetic PCM source.
   - Sender negotiates unencrypted session.
   - Receiver PCM sink observes byte-equal decoded PCM or a known transformed frame sequence.

   Requested ruling:
   - Should exact PCM equality be expected for uncompressed ALAC escape frames?
   - Minimum duration/sample count for automated loopback.
   - Required logs/metrics to assert no underrun/drift.

7. Hardware ladder.

   Current guidance:
   - self-target -> shairport-sync verbose -> hardware.
   - drift pass is at least 30 minutes stable buffer occupancy, zero underruns, no receiver resync.

   Requested ruling:
   - Exact "stable buffer occupancy" definition.
   - Whether hardware validation needs AirPort Express specifically or any RAOP speaker.
   - Which logs/captures should be archived as release evidence.
