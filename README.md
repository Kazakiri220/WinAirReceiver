# WinAirReceiver

An AirPlay 1 / RAOP audio receiver for Windows. Your PC shows up in the iPhone/iPad AirPlay audio picker and plays the streamed audio through its speakers — on your local network, from a single self-contained exe, with no installer and no runtime to install.

[中文说明](README.zh-CN.md) · Current release: **0.1.0** ([release notes](docs/release-notes.md))

## Install & Play

1. Download and extract `WinAirReceiver-<version>-win-x64.zip` (or [build it from source](#development)).
2. Run `WinAirReceiver.Windows.exe`. Allow access on **private networks** when Windows Firewall asks, and accept (or change) the data folder on first launch.
3. Configure a RAOP private key once — see [the next section](#raop-private-key). Playback does not work without it.
4. Start the receiver from the tray menu if it is not already running.
5. On the iPhone/iPad, open the AirPlay audio picker and select your receiver.

Settings, logs, and diagnostics live under `%APPDATA%\WinAirReceiver` by default. Runtime log files are kept for 5 days by default and pruned when logging starts.

## RAOP private key

AirPlay 1 senders only talk to receivers holding the well-known AirPort Express RSA private key — the same key used by Shairport4w and shairport-sync. The package does not include key material, so you provide it once:

- **Tray menu → `Select RAOP key file...`** and choose a base64-encoded key file (`.b64`), or
- extract it from a local Shairport4w source checkout, then select the produced file via the tray menu:

  ```powershell
  powershell -File scripts\import-shairport4w-raop-key.ps1 -Shairport4wRoot <path-to-shairport4w-source>
  ```

  This writes `.secrets\raop-key.b64` (gitignored) in the repository.

Do not commit, print, or share key files. See [docs/legal-notes.md](docs/legal-notes.md) for background.

## Requirements

- Windows 10 or newer, x64, with a working audio output device.
- iPhone/iPad on the same local network; mDNS multicast (UDP `5353`) must be allowed.
- RTSP listens on TCP `5000`; RTP audio uses UDP ports allocated per session.
- IPv4 is the default, validated path. IPv6 exists as groundwork only and is off by default.

## Settings

From the tray menu you can set the receiver name, an optional AirPlay password (recommended on shared networks), the output device (or follow the Windows default device), and the data folder. The tray tooltip shows playback state.

`Export diagnostics` produces a zip with a summary, troubleshooting hints, redacted settings and logs, and Now Playing / remote-control snapshots. Logs never contain key material, passwords, or authorization headers.

## Troubleshooting

- **Receiver not listed on the iPhone** — make sure both devices are on the same subnet, Windows Firewall allows the exe on private networks, and UDP `5353` is not blocked (router AP/client isolation, VPNs). Then stop and start the receiver from the tray menu.
- **Listed, but connecting or playback fails** — almost always a missing or invalid RAOP key; re-select the key file from the tray menu.
- **Playback drops after Wi-Fi/network changes** — the receiver recovers where it can, but iOS owns the sender session and may need to reconnect.

## Scope

AirPlay 1 / RAOP **audio only**, one active sender at a time. No AirPlay 2, video, screen mirroring, DRM content, cloud relay, or anything beyond the local network. DACP remote controls (play/pause from the PC) work when the sender advertises a matching `_dacp._tcp.local.` service.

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
cmd /c scripts\package-release.cmd -NoRestore -Version 0.1.0
```

Layout: `src/WinAirReceiver.Core` (protocol, crypto, audio, diagnostics — zero external NuGet dependencies), `src/WinAirReceiver.Windows` (tray host), `src/WinAirReceiver.Poc` (CLI proof of concept), `tests/`. More detail in [docs/build.md](docs/build.md) and [docs/roadmap.md](docs/roadmap.md).

## License

GPL-3.0-or-later — see [LICENSE](LICENSE) and [docs/legal-notes.md](docs/legal-notes.md).
