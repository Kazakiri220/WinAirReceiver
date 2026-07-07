# P4 Week 1 Status

## Scope

P4-W1 starts network compatibility work with low-risk mDNS IPv6 groundwork:

- Add DNS AAAA record writing support.
- Let mDNS query matching recognize AAAA requests.
- Advertise either A or AAAA records from the service profile address family.
- Keep the already-validated IPv4 runtime socket path unchanged.

## Implemented

- `DnsPacketWriter` now validates address families before writing A and AAAA records.
- Added `DnsPacketWriter.AddAaaa()` for IPv6 AAAA records.
- Added `DnsPacketWriter.AddAddress()` to select A or AAAA from the supplied `IPAddress`.
- `MdnsPublisher.ShouldRespond()` now treats AAAA type `28` as a relevant query type for service, instance, and host names.
- `MdnsPublisher.BuildResponse()` writes an A record for IPv4 profiles and an AAAA record for IPv6 profiles.

## Automated Coverage

- `mDNS IPv6 AAAA response packet` verifies an IPv6 profile produces:
  - four mDNS answers,
  - one AAAA answer,
  - no A answer,
  - the expected 16-byte IPv6 address payload.
- `mDNS AAAA query matching` verifies:
  - the publisher responds to host-name AAAA queries,
  - wildcard service queries still match,
  - unrelated AAAA queries are ignored.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w1-mdns-ipv6-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w1-mdns-ipv6-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w1-mdns-ipv6-smoke`
- `cmd /c type artifacts\p4w1-mdns-ipv6-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w1-mdns-ipv6-smoke\winaireceiver-smoke-diagnostics.zip`

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p4w1-mdns-ipv6-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`

## Current Boundary

- This is protocol-level IPv6/AAAA groundwork only.
- Runtime mDNS sockets still use the existing IPv4 path.
- No iOS manual validation is required for this slice because the live iPhone path is still the previously validated IPv4 path.
- Real IPv6 discovery should be manually tested later after adding IPv6 socket binding and multicast membership for `ff02::fb` on UDP 5353.
