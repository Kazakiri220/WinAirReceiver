# WinAirReceiver

**English** · **[简体中文](README.zh-CN.md)**

WinAirReceiver is a lightweight local-network **AirPlay audio receiver and LAN file/text exchange app for Windows**. Running from a single self-contained executable with no installer, iTunes, or Bonjour required, it lets your iPhone, iPad, or Mac stream audio directly to your PC speakers and exchange files or clipboard text with mobile devices over the same Wi-Fi network.

---

## Features

- **AirPlay Audio Receiver**
  - Shows your Windows PC directly in the iPhone, iPad, or Mac AirPlay audio picker.
  - Displays live track metadata, album artwork, and playback progress, integrates with the Windows system media overlay, and maps keyboard media keys (`Prev`, `Play/Pause`, `Next`) back to your phone.
- **QR & Join-Code File + Text Exchange**
  - Generates a local QR code and join code; drag and drop files or press `Ctrl + V` on your PC to paste a screenshot or copied files directly into the share list. Any iPhone, Android phone, or second PC can scan the QR code to send/receive files (multi-file upload progress bar and 1-click `.zip` bundle download, up to 4 GB per file) and text/clipboard snippets right in the browser — no mobile app needed.
- **One-Tap iOS Shortcuts Upload**
  - Optional persistent upload endpoint lets you add a Share Sheet action in Apple's Shortcuts app so photos and files go straight from your iPhone to your PC in one tap.
- **Built-in Extras**
  - Portable single-file executable for Windows 10 2004+ (x64); closing the window minimizes quietly to the system tray, with a Settings toggle to launch minimized at Windows sign-in.
  - 1-click English / 简体中文 switching, Light / Dark mode (follows Windows theme automatically by default), audio output device selector, custom receiver name and AirPlay password, LAN Now Playing web dashboard, optional Home Assistant (MQTT) state publishing, 1-click firewall and discovery diagnostics, and an experimental mode to cast PC audio to AirPlay speakers.

---

## Quick Start

1. Extract the release zip (or build from source) and launch `WinAirReceiver.Windows.exe`.
2. When Windows Firewall prompts on first run, allow access on **Private networks**.
3. Make sure your phone and PC are on the same Wi-Fi / LAN:
   - **Stream Music**: Open Control Center on your iPhone → tap the AirPlay icon on the audio card → select your PC (defaults to `Windows AirPlay`).
   - **Share Files & Text**: Switch to the **Exchange** tab, click **Start Sharing** (or drag and drop files / press `Ctrl + V` to paste screenshots or files), and scan the QR code with your phone camera to exchange files, download multi-file `.zip` bundles, and sync clipboard text.
4. Clicking the window close button (`×`) hides WinAirReceiver to the system tray so AirPlay stays ready in the background. Right-click the tray icon and choose **Exit** to close completely.

---

## One-Tap File Sharing with iOS Shortcuts

If you want to send photos or files from your iPhone Share Sheet straight to your PC without opening a browser each time, set this up once (~1 minute):

1. **Enable persistent upload on your PC**
   - Go to the **Settings** tab and turn on **Enable persistent Shortcut upload (/upload)**.
   - Note your PC's local IP address (hover over the green **Running** pill at the top left, or check the status line on the **Exchange** tab; setting a static DHCP lease on your router keeps it constant).
2. **Create the Shortcut on your iPhone**
   - Open Apple's **Shortcuts** app, tap **`+`**, and name it **Send to PC**.
   - Tap **`ⓘ`** at the bottom → turn on **Show in Share Sheet** → tap **Done**.
   - Add **Repeat with Each** (using Shortcut Input), and inside the loop add these three actions in order:
     - **Text**: insert `Repeat Item` (change property to **Name**), type `.`, then insert `Repeat Item` again (change property to **File Extension**).
     - **URL Encode**: leave set to encode the Text above.
     - **Get Contents of URL**: set URL to `http://<PC-IP>:8080/upload?filename=` followed by **URL Encoded Text**; expand **Show More**, set **Method** to `PUT`, **Request Body** to `File`, and choose **`Repeat Item`** as the file.
3. **Daily Use**
   - Select one or more photos or files in Photos, Files, or any app → tap **Share** → tap **Send to PC** to save them straight into your PC's receive folder.

> Note: The persistent `/upload` endpoint has no join code, so only enable it on trusted home or private LANs.

---

## FAQ & Troubleshooting

- **My iPhone doesn't see my PC in AirPlay**
  - Click **Diagnostics** in the top-right corner of the window; if a Windows Firewall rule is missing, use the one-click repair action.
  - Verify both devices are on the same subnet, router AP/client isolation is turned off, and no VPN is blocking local multicast traffic.
- **Does this support screen mirroring or video AirPlay?**
  - No. WinAirReceiver focuses on AirPlay 1 (RAOP) audio streaming and local LAN file/text exchange.
- **Where are received files and settings stored?**
  - You can open or change the receive folder anytime from the **Settings** tab. App settings and logs default to `%APPDATA%\WinAirReceiver` (launch with `--portable` to keep settings alongside the executable).

---

## Build from Source

Requires the **.NET 10 SDK**:

```powershell
dotnet restore .\WinAirReceiver.sln
dotnet run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj
scripts\package-release.cmd -Version 0.3.0
```

---

## License

Licensed under [GPL-3.0-or-later](LICENSE).
