# P4 Week 4 Status

## Scope

P4-W4 adds more complete automatic multi-interface behavior while keeping the validated IPv4 AirPlay path and explicit IPv6 boundary intact:

- Preserve the existing primary automatic IPv4 selection.
- Publish on every eligible private IPv4 interface in automatic mode.
- Keep explicit `--interface <ip>` pinned to one IPv4 or IPv6 address.
- Bind RTSP broadly only when automatic mode has multiple IPv4 publish candidates.
- Use the accepted TCP connection's local address for Apple-Challenge, RTP UDP binding, and DACP endpoint resolution.

## Implemented

- Added `NetworkInterfaceSelection` with:
  - all enumerated candidates,
  - the primary selected candidate,
  - mDNS advertised candidates,
  - the RTSP listen address,
  - automatic/multi-interface flags.
- `NetworkInterfaceSelector.GetSelection()` now keeps the original first eligible private IPv4 as primary, while exposing other eligible private IPv4 candidates for automatic publishing.
- Automatic selection with multiple eligible IPv4 candidates uses `0.0.0.0` as the RTSP listen address; single-candidate and explicit selections continue binding the selected address.
- Windows and PoC hosts now create one `MdnsPublisher` per advertised candidate.
- All advertised profiles share the primary device id and RAOP instance identity so each interface publishes the same receiver on that local link.
- `RtspServer` now creates each session with the accepted TCP socket's local endpoint address.
- Apple-Challenge responses now use the per-session local address instead of a single startup address.
- RTP UDP port leases bind to the per-session local address through `RtspSessionState`.
- DACP sessions retain the per-session local address, and DACP endpoint resolution uses that address instead of the startup fallback address.
- Startup logs include a `network_selection` event with primary address, RTSP listen address, advertised address count, and multi-interface state.
- Diagnostics troubleshooting hints now mention automatic multi-IPv4 publishing and explicit interface pinning.

## Automated Coverage

- `network automatic multi-interface selection` verifies automatic selection advertises all eligible private IPv4 candidates and uses wildcard RTSP binding.
- `network explicit single-interface selection` verifies explicit selection advertises and binds only the requested candidate.
- `RTSP Apple-Challenge wildcard local address` verifies a wildcard RTSP listener signs Apple-Challenge using the accepted connection's local address.
- `DACP session local address` verifies DACP endpoint resolution uses the RTSP session local address.
- Existing explicit IPv6 selection and IPv6 loopback RTSP/RTP tests remain in place.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w4-multinet-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w4-multinet-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w4-multinet-smoke`
- `cmd /c type artifacts\p4w4-multinet-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w4-multinet-smoke\winaireceiver-smoke-diagnostics.zip`

## Current Boundary

- Automatic multi-interface behavior is still IPv4-only.
- IPv6 remains explicit opt-in and is not automatically advertised or selected.
- This slice does not implement network-change recovery after startup.
- No iOS manual validation is required for this slice because the default AirPlay path remains IPv4 and the new behavior is covered by automatic tests at the selection/session-binding level.
- A future slice that changes default IPv6 discovery/playback or live network-change recovery should include real iPhone validation.
