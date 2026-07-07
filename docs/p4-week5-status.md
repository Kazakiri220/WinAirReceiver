# P4 Week 5 Status

## Scope

P4-W5 adds conservative network-change recovery for the Windows tray host:

- Detect Windows network address and availability changes while the tray receiver is running.
- Debounce bursts of network-change notifications into one recovery action.
- Restart discovery and RTSP sockets so automatic interface selection, mDNS publishing, RTSP binding, and DACP local-address behavior are rebuilt from the current network state.
- Recover even if the receiver temporarily falls to `Stopped` or `Faulted` during the network transition.
- Avoid tearing down active playback when Windows emits transient network-change notifications but RTP data is still arriving.
- Do not restart the receiver if the user has manually stopped it.
- Keep PoC/manual scripts as explicit-run tools without background network-change restarts.

## Implemented

- Added `NetworkChangeRecoveryService` for Windows host network-change detection.
- The service subscribes to:
  - `NetworkChange.NetworkAddressChanged`,
  - `NetworkChange.NetworkAvailabilityChanged`.
- Network events are debounced with a 5 second delay to avoid restart storms during Wi-Fi/VPN/interface transitions.
- Added `NetworkChangeRecoveryRequest` carrying:
  - last change reason,
  - coalesced change count,
  - request timestamp.
- `TrayApplicationContext` now owns the recovery service and posts recovery work back to the UI context.
- Automatic recovery follows user intent: it runs when the user or startup settings requested the receiver to stay running.
- A user-stopped receiver is not restarted by network-change events.
- Recovery sequence:
  - log `network_change_recovery_requested` to the current receiver log,
  - stop the current receiver runtime,
  - start a new runtime with current persisted settings,
  - log `network_change_recovery_completed` to the new receiver log when restart succeeds.
- Concurrent recovery requests are coalesced so a second network event during restart triggers another recovery pass after the current pass exits.
- `ReceiverHost` exposes a small startup-log helper so tray lifecycle code can log recovery events without exposing runtime internals.
- RTSP/RTP runtime activity now tracks the latest RTP data packet timestamp in memory.
- If recovery debounce fires while the receiver is still `Running` and RTP data arrived within the last 2 seconds, the tray host logs `network_change_recovery_skipped_active_playback` and skips that restart.
- A skipped active-playback recovery schedules one `active_playback_recheck` after 5 seconds; if playback has gone stale by then, the normal restart path can run.
- Diagnostics troubleshooting hints now mention automatic tray-host socket restart after Windows network changes.
- Windows smoke includes a deterministic recovery-service test that verifies two rapid synthetic network changes produce one coalesced recovery request.
- Windows smoke also verifies the recovery policy that fixed manual testing feedback:
  - `Running` + start requested recovers,
  - `Faulted` + start requested recovers,
  - `Stopped` + start requested recovers,
  - `Stopped` + start not requested does not recover,
  - `Starting` + start requested waits instead of starting a competing recovery.
- Windows smoke also verifies the active-playback skip policy:
  - recent RTP data while `Running` skips restart,
  - stale/no RTP data does not skip restart,
  - `Stopped` still does not skip restart even if a stale timestamp exists.

## Manual Follow-Up

- Initial Wi-Fi reconnect manual test showed that the receiver sometimes had to be manually started from the tray after reconnect.
- Interpretation: the first P4-W5 implementation only recovered when debounce completed while `ReceiverHost.State == Running`; Windows Wi-Fi reconnect can drop the runtime to `Stopped` or `Faulted` first.
- Follow-up fix: recovery now uses a tray-level `receiverStartRequested` intent flag instead of only the instantaneous runtime state.
- Follow-up Wi-Fi test with exported diagnostics showed automatic recovery requests/completions and iOS RTSP/RTP reconnects after network transitions.
- Remaining manual finding: opening Windows Wi-Fi settings can cause a short first-time network jitter; disconnect/reconnect can briefly resume if the gap is short, while longer gaps may require iOS to reconnect/reselect before audio resumes.
- Follow-up fix: active RTP data now suppresses receiver restart during short network jitter, reducing receiver-induced playback interruption.
- Final manual acceptance: the active-playback skip build can still be interrupted by Windows Wi-Fi UI/network jitter, but the observed impact is small enough for the current P4-W5 scope. Treat seamless continuity across Windows Wi-Fi transitions as a future network-experience improvement, not a current blocker.

## Automated Coverage

- `WindowsSmokeCommand` now verifies:
  - recovery service request signaling,
  - burst coalescing into a single recovery request,
  - expected coalesced change count and last reason.
- Existing Core networking, mDNS, RTSP, RTP, DACP, authentication, and playback smoke tests remain unchanged.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p4w5-netchange-build\`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p4w5-netchange-recovery-fix\`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w5-netchange-recovery-fix\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w5-netchange-recovery-fix\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w5-netchange-recovery-fix-smoke`
- `cmd /c type artifacts\p4w5-netchange-recovery-fix-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w5-netchange-recovery-fix-smoke\winaireceiver-smoke-diagnostics.zip`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p4w5-active-playback-skip\`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p4w5-active-playback-skip\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p4w5-active-playback-skip\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p4w5-active-playback-skip-smoke`
- `cmd /c type artifacts\p4w5-active-playback-skip-smoke\smoke-result.txt`
- `cmd /c tar -tf artifacts\p4w5-active-playback-skip-smoke\winaireceiver-smoke-diagnostics.zip`
- `cmd /c git diff --check`

## Current Boundary

- Recovery is implemented in the Windows tray host only.
- PoC remains explicit-run and is not auto-restarted on system network events.
- Real Wi-Fi disconnect/reconnect with iPhone playback has now been manually exercised enough to identify receiver-induced restart jitter and the iOS-owned reconnect boundary.
- Seamless continuation across a real Wi-Fi disconnect is not fully controlled by the receiver: iOS owns the AirPlay 1 RTSP/RTP sender session and may need to reconnect/reselect after longer gaps.
- Current manual status: accepted with known residual interruption during Windows Wi-Fi UI/network jitter.
- IPv6 remains explicit opt-in; automatic network selection still keeps the validated IPv4 path.
- Future real-device validation should revisit Wi-Fi/VPN/interface transitions if we decide to optimize seamless continuity beyond the current accepted behavior.
