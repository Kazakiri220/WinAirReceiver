# Week 1 Manual iPhone Test

Week 1 acceptance still requires a real iPhone/iPad because discovery and RTSP behavior depend on iOS, Windows Firewall, router multicast behavior, and the local network.

## Current Automated Evidence

- Build passes with .NET SDK 10.0.100.
- Console smoke tests pass, including RTSP parser, SDP/fmtp parser, RTP header parser, mDNS response packet, RTSP integration, and Apple-Challenge response header handling.
- Local RTSP challenge smoke test passes with the imported RAOP key: `OPTIONS` with `Apple-Challenge` receives `Apple-Response` and `Server: AirTunes/105.1`.
- Short PoC run successfully selected WLAN `192.168.50.194`, sent mDNS announcements, and started RTSP on port `5000` on this machine.
- Published self-contained PoC executable starts successfully from `artifacts/week1-poc/win-x64/WinAirReceiver.Poc.exe`.

## One-Time Local Key Import

For current iPhone compatibility testing, import the RAOP key blob from the local Shairport4w checkout into an ignored local file:

```powershell
.\scripts\import-shairport4w-raop-key.ps1
```

This writes `.secrets\raop-key.b64`. The file is ignored by git and must not be committed. The launcher scripts automatically use it when present.

## Start PoC

Preferred one-command launcher from repository root:

```powershell
.\scripts\week1-test.ps1
```

This auto-selects the current private IPv4 Wi-Fi/Ethernet interface, creates `logs`, loads `.secrets\raop-key.b64` if present, and starts the published Week 1 PoC executable.

Explicit interface form:

```powershell
.\scripts\week1-test.ps1 -Name "Windows AirPlay" -RtspPort 5000 -Interface "192.168.50.194" -ConfigDir ".\logs"
```

Lower-level executable script:

```powershell
.\scripts\run-poc-exe.ps1 -Name "Windows AirPlay" -RtspPort 5000 -Interface "192.168.50.194" -ConfigDir ".\logs"
```

Source-run fallback:

```powershell
.\scripts\run-poc.ps1 -Name "Windows AirPlay" -RtspPort 5000 -Interface "192.168.50.194" -ConfigDir ".\logs"
```

Keep the process running while testing. Stop with `Ctrl+C`.

## iPhone Steps

1. Put iPhone and Windows on the same Wi-Fi/LAN.
2. Start the PoC command above.
3. If Windows Firewall prompts, allow access on the private network.
4. Open Control Center on iPhone.
5. Open the AirPlay audio output picker.
6. Look for `Windows AirPlay`.
7. Select it.
8. Watch PoC logs for `rtsp_request` events.

Expected Week 1 logs if connection reaches RTSP:

```text
raop_key_loaded
mdns_started
mdns_announcement_sent
rtsp_listener_started
client_connected
rtsp_request OPTIONS, hasAppleChallenge=true
apple_challenge_response_created
rtsp_response OPTIONS, hasAppleResponse=true
rtsp_request ANNOUNCE
rtsp_request SETUP
rtsp_request RECORD
```

Audio is not expected yet. Week 1 only validates discovery and RTSP handshake.

## Record Result

After the iPhone test, summarize the newest JSONL log:

```powershell
.\scripts\week1-summarize-logs.ps1
```

Send back the summary plus this short record:

```text
Date:
iOS device:
iOS version:
Windows IP used:
Receiver name:
Was receiver visible in AirPlay picker: yes / no
Could iPhone select receiver: yes / no
Observed RTSP methods:
Was Apple-Challenge present: yes / no
Was Apple-Response returned: yes / no
Last log event:
Windows Firewall prompt: yes / no
Notes:
```

## Troubleshooting

If receiver is not visible:

- Confirm iPhone and Windows are on the same network.
- Try `-Interface "<Windows Wi-Fi IP>"`.
- Temporarily disable VPNs.
- Check router/AP client isolation settings.
- Allow private network access in Windows Firewall.
- Try ShairportQt baseline on the same machine/network.

If visible but selection fails:

- Check that `RAOP key: configured` appears at startup.
- Check that `raop_key_loaded` appears in logs.
- Check whether iPhone sends `Apple-Challenge` in OPTIONS.
- Check whether the response log has `hasAppleResponse=true`.
- If `Apple-Response` is present but iPhone still disconnects before `ANNOUNCE`, send the PoC logs around `client_connected` and all `rtsp_request` / `rtsp_response` events.
- Try a different receiver name with only ASCII characters.