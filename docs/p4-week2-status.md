# P4 Week 2 Status

## Scope

P4-W2 continues IPv6 discovery work by adding mDNS runtime socket groundwork:

- Choose the mDNS socket family from the service profile address family.
- Add IPv6 mDNS multicast endpoint support for `ff02::fb`.
- Preserve IPv6 interface index/scope information for link-local multicast.
- Keep Windows/PoC app-level interface selection on the already-validated IPv4 path.

## Implemented

- Added `ReceiverDefaults.MdnsIpv6MulticastAddress = "ff02::fb"`.
- `MdnsServiceProfile` now carries optional `InterfaceIndex`.
- `MdnsServiceProfile.Create()` preserves the IPv6 `ScopeId` as `InterfaceIndex` when a scoped IPv6 address is supplied.
- `MdnsPublisher` now creates address-family-specific sockets:
  - IPv4 profiles use the existing IPv4 socket, `224.0.0.251`, and IPv4 multicast membership.
  - IPv6 profiles use an IPv6-only UDP socket, `ff02::fb`, IPv6 multicast membership, and the selected interface index.
- `MdnsPublisher` can resolve an IPv6 interface index from:
  - explicit `MdnsServiceProfile.InterfaceIndex`,
  - the IPv6 address `ScopeId`,
  - a matching local network-interface address.
- `mdns_started` logs now include safe address-family and interface-index summaries.

## Automated Coverage

- `mDNS IPv6 interface scope` verifies a scoped IPv6 profile preserves the interface index.
- `mDNS IPv6 multicast endpoint` verifies the IPv6 multicast endpoint uses:
  - UDP port 5353,
  - IPv6 address family,
  - `ff02::fb`,
  - the expected scope/interface index.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w2-mdns-ipv6-runtime-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w2-mdns-ipv6-runtime-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w2-mdns-ipv6-runtime-smoke`
- `cmd /c type artifacts\p4w2-mdns-ipv6-runtime-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w2-mdns-ipv6-runtime-smoke\winaireceiver-smoke-diagnostics.zip`

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p4w2-mdns-ipv6-runtime-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`

## Current Boundary

- This adds the IPv6 mDNS socket path inside `MdnsPublisher`.
- Windows/PoC still select IPv4 interfaces and bind the receiver on IPv4.
- RTSP, Apple-Challenge, DACP, and audio playback behavior remain on the existing IPv4 runtime path.
- No iOS manual validation is required for this slice because the user-visible runtime path remains IPv4.
- The next IPv6 slice should decide how to expose/select IPv6 addresses and how RTSP binding should behave before real IPv6 discovery testing.
