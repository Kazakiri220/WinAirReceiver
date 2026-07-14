# WinAirReceiver

An AirPlay 1 / RAOP audio receiver for Windows. Your PC shows up in the iPhone/iPad AirPlay audio picker and plays the streamed audio through its speakers — on your local network, from a single self-contained exe, with no installer and no runtime to install.

[中文说明](README.zh-CN.md) · Current release: **0.3.0** ([release notes](docs/release-notes.md))

## Install & Play

1. Download and extract `WinAirReceiver-<version>-win-x64.zip` (or [build it from source](#development)).
2. Run `WinAirReceiver.Windows.exe`. Allow access on **private networks** when Windows Firewall asks, and accept (or change) the data folder on first launch.
3. Start the receiver from the tray menu if it is not already running.
4. On the iPhone/iPad, open the AirPlay audio picker and select your receiver.

Settings, logs, and diagnostics live under `%APPDATA%\WinAirReceiver` by default. Runtime log files are kept for 5 days by default and pruned when logging starts.

## RAOP compatibility key

WinAirReceiver includes a built-in RAOP compatibility key, so first-run playback does not require a local key file.

Advanced users can still override the built-in key from **Tray menu → `Select RAOP key file...`** with a base64-encoded key file (`.b64`). A configured override must load successfully; if it is missing or malformed, clear the RAOP key file setting to use the built-in compatibility key again.

Do not commit, print, or share external key files. Key material is never included in diagnostics exports. See [docs/legal-notes.md](docs/legal-notes.md) for the maintainer-owned RAOP key provenance/legal placeholder.

## Requirements

- Windows 10 2004 / build 19041 or newer, x64, with a working audio output device.
- iPhone/iPad on the same local network; mDNS multicast (UDP `5353`) must be allowed.
- RTSP listens on TCP `5000`; RTP audio uses UDP ports allocated per session.
- IPv4 is the default, validated path. IPv6 exists as groundwork only and is off by default.

## Settings

From the tray menu you can set the receiver name, an optional AirPlay password (recommended on shared networks), the output device (or follow the Windows default device), and the data folder. The tray tooltip shows playback state.

`Export diagnostics` produces a zip with a summary, discovery self-diagnosis, troubleshooting hints, redacted settings and logs, and Now Playing / remote-control snapshots. Logs never contain key material, passwords, or authorization headers.

Local file upload and the browser status page are available behind off-by-default tray settings: **Enable local web service**, **Enable file upload**, and **Enable status page**. The upload MVP accepts raw `PUT /upload` requests with `Content-Length` and an optional percent-encoded `X-Filename` header, saving files to the configured receive folder. The status page shows receiver state, now-playing metadata/artwork, volume, and upload controls when the corresponding switches are enabled.

The native Windows experience includes four tray states, a dedicated Now Playing window, Windows SMTC media-overlay integration, and hardware media keys mapped back to the iPhone through DACP. Normal-mode installs can show receiver-fault and unexpected-disconnect notifications. Portable mode does not register a Start Menu shortcut, so notifications intentionally degrade to off.

The tray also exposes MQTT event publishing and an **experimental** system-audio sender preview. The sender has automated self-target coverage, including encrypted sessions and retransmission packets, but external shairport-sync and physical RAOP receivers have not completed interoperability, packet-capture, or 30-minute drift qualification. Do not treat that preview as a release-supported hardware casting path yet.

For portable storage or unattended logon startup, see [docs/headless.md](docs/headless.md). Do not run WinAirReceiver as a Windows Service; it needs an interactive audio session.

## Troubleshooting

- **Receiver not listed on the iPhone** — open Diagnostics, use **Check discovery**, and use **Repair firewall** if it reports a missing Windows Firewall rule. Also make sure both devices are on the same subnet and UDP `5353` is not blocked (router AP/client isolation, VPNs). Then stop and start the receiver from the tray menu.
- **Listed, but connecting or playback fails** — if you configured an external RAOP key, clear or re-select that key file; otherwise check the current log from the tray menu.
- **Playback drops after Wi-Fi/network changes** — the receiver recovers where it can, but iOS owns the sender session and may need to reconnect.
- **File upload returns 403/411/413/507** — check that local web service and file upload are enabled, the client sends `Content-Length`, the file is under the upload limit, and the receiving drive has free space.
- **Status page returns 403** — enable both local web service and status page from the tray menu.

## Scope

AirPlay 1 / RAOP **audio only**, one active sender at a time. No AirPlay 2, video, screen mirroring, DRM content, cloud relay, or anything beyond the local network. The local web service is for file receive/status features, not browser audio playback. DACP remote controls (including SMTC media keys) work when the sender advertises a matching `_dacp._tcp.local.` service. The experimental outbound sender preview is not part of the qualified receiver path.

## Development

Requires the .NET 10 SDK. The repository can use a local SDK at `.\.dotnet\dotnet.exe`; substitute `dotnet` if yours is global. Run `dotnet restore .\WinAirReceiver.sln` once before using `--no-restore` commands.

```cmd
:: run the tray app from source (settings under artifacts\dev-run)
cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj -- --config-dir artifacts\dev-run

:: core tests
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj

:: full release verification (tests, build, publish, smoke, packaging checks)
cmd /c scripts\p5w1-release-verify.cmd -NoRestore

:: build a release package (zip + SHA256SUMS + manifest under artifacts\release-package)
cmd /c scripts\package-release.cmd -NoRestore -Version 0.3.0
```

Layout: `src/WinAirReceiver.Core` (protocol, crypto, audio, diagnostics — zero external NuGet dependencies), `src/WinAirReceiver.Windows` (tray host), `src/WinAirReceiver.Poc` (CLI proof of concept), `tests/`. More detail in [docs/build.md](docs/build.md), [docs/headless.md](docs/headless.md), and [docs/roadmap.md](docs/roadmap.md).

## License

GPL-3.0-or-later — see [LICENSE](LICENSE) and [docs/legal-notes.md](docs/legal-notes.md).
