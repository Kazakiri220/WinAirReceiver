# Dependencies

This file records intended third-party dependency use before implementation.

## Current Rule

Do not add AirPlay receiver implementation libraries. RTSP, RTP, session state, and RAOP-specific behavior are implemented in this repository.

## PoC Candidates

| Area | Candidate | License | Use | Replacement Risk |
| --- | --- | --- | --- | --- |
| WASAPI | NAudio | MIT | Windows shared-mode playback and device enumeration. | Low for PoC; keep audio output behind an interface. |
| mDNS/DNS-SD | Makaretu.Dns.Multicast | MIT | Fast IPv4 `_raop._tcp.local` advertisement for PoC. | Medium; maintenance is slow, reserve replacement path. |
| Logging | Microsoft.Extensions.Logging or simple JSONL writer | MIT | Structured diagnostics. | Low. |
| Crypto | .NET platform crypto | MIT/.NET | AES/RSA primitives. | Low. |
| ALAC | Apple ALAC reference or compatible bridge | Apache-2.0 or compatible | Decode RAOP audio payloads to PCM. | Medium; keep decoder behind an interface. |

## Dependency Boundaries

- Dependencies must be compatible with GPL-3.0-or-later redistribution.
- Private key material, session keys, passwords, and Authorization headers must not be logged.
- Any dependency with unclear provenance is rejected until reviewed.