# P4 Week 3 Status

## Scope

P4-W3 adds app-level IPv6 selection and RTSP binding groundwork while keeping the validated default IPv4 path unchanged:

- Allow explicit IPv6 local interface addresses in the shared network selector.
- Preserve IPv6 interface index information from selected candidates and pass it into mDNS profiles.
- Verify RTSP TCP binding and RTP UDP port leases on IPv6 loopback.
- Keep automatic interface selection on the existing private IPv4 behavior until multi-interface policy is designed.

## Implemented

- `NetworkInterfaceSelector` now enumerates both IPv4 and IPv6 unicast addresses.
- `NetworkInterfaceCandidate` now exposes:
  - `AddressFamily`,
  - optional IPv6 `InterfaceIndex`.
- Explicit `--interface <ip>` selection accepts IPv4 or IPv6 addresses.
- Automatic selection still chooses the first eligible private IPv4 address; IPv6 candidates are logged with `ipv6-auto-disabled`.
- IPv6 link-local candidates are normalized with their interface index as `ScopeId` when available.
- `NetworkInterfaceSelector.GetStableDeviceId()` matches addresses by address-family and bytes, so scoped IPv6 addresses do not break device-id lookup.
- Windows and PoC runtime creation now pass the selected candidate's IPv6 interface index to `MdnsServiceProfile.Create()`.
- Startup/network logs include safe address-family and interface-index summaries.
- `RtspServer` listener logs include the bound address family.
- `MdnsDacpRemoteEndpointResolver` now treats non-IPv4 local addresses as no DACP endpoint instead of attempting an IPv4-only multicast socket.
- Diagnostics summary now shows address family and IPv6 interface index for network candidates.
- PoC help text now describes `--interface` as IPv4 or IPv6.

## Automated Coverage

- `network explicit IPv6 selection` verifies an explicit IPv6 loopback address can be selected.
- `RTSP IPv6 loopback RTP UDP reception` verifies:
  - RTSP can listen on IPv6 loopback,
  - a client can complete `OPTIONS`, `SETUP`, and `RECORD`,
  - SETUP allocates UDP RTP ports bound to IPv6 loopback,
  - an IPv6 UDP RTP packet reaches the data receiver,
  - `rtsp_listener_started` reports `InterNetworkV6`.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w3-ipv6-binding-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w3-ipv6-binding-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w3-ipv6-binding-smoke`
- `cmd /c type artifacts\p4w3-ipv6-binding-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w3-ipv6-binding-smoke\winaireceiver-smoke-diagnostics.zip`

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p4w3-ipv6-binding-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`

## Current Boundary

- This slice enables explicit IPv6 app-level selection and validates RTSP/RTP IPv6 binding on loopback.
- Windows/PoC automatic interface selection still keeps the existing IPv4 path, so the default iPhone playback path is unchanged.
- mDNS can now receive the selected IPv6 interface index, but real IPv6 AirPlay discovery/playback over Wi-Fi is still not enabled by default.
- DACP remote control discovery remains IPv4-only in this slice.
- No iOS manual validation is required for this slice because default user-visible behavior remains IPv4 and IPv6 runtime behavior is covered only as opt-in groundwork.
- The next slice should address more complete multi-interface behavior before enabling or recommending real IPv6 discovery testing.
