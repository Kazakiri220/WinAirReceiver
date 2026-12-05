# WinAirReceiver

**English** · **[简体中文](README.zh-CN.md)**

WinAirReceiver is a lightweight local-network **AirPlay audio receiver and LAN file/text exchange app for Windows**. Running from a single self-contained executable with no installer, iTunes, or Bonjour required, it lets your iPhone, iPad, or Mac stream audio directly to your PC speakers (or any connected Bluetooth speaker) and exchange files or clipboard text with mobile devices over the same Wi-Fi network.

---

## Features

- **AirPlay Audio Receiver**
  - Shows your Windows PC directly in the iPhone, iPad, or Mac AirPlay audio picker.
  - Displays live track metadata, album artwork, and playback progress, integrates with the Windows system media overlay, and maps keyboard media keys (`Prev`, `Play/Pause`, `Next`) back to your phone.
  - **App Volume & Lossless WAV Recorder**: Adjust in-app volume and mute right from the **Now Playing** tab (without touching Windows system volume) and capture incoming lossless PCM audio straight to `.wav` files in one click.
  - **Bluetooth Speaker Friendly**: When a specific Bluetooth or external speaker is selected and currently powered off or asleep, playback falls back seamlessly to your default Windows output and hot-switches back to your speaker within 1 second after it reconnects.
- **QR & Join-Code File + Text Exchange**
  - Generates a local QR code and join code; drag and drop files or press `Ctrl + V` on your PC to paste a screenshot (`PNG`) or copied files directly into the share list. Any iPhone, Android phone, or second PC can scan the QR code to send/receive files (inline preview for images/docs/media, multi-file upload progress bar, and 1-click `.zip` bundle download, up to 4 GB per file) and text/clipboard snippets right in the browser — no mobile app needed.
- **Two-Way iOS Shortcuts**
  - **Phone → PC ("Send to PC")**: Optional `/upload` endpoint with 1-click URL copy lets Apple's Shortcuts app send photos and files from the iPhone Share Sheet straight to your PC.
  - **PC → Phone ("Pull from PC")**: Optional key-authenticated `/shortcut/pull` endpoint lets a 2-action Shortcut pull the currently shared PC file(s) straight into memory and pop open the iOS Share Sheet / Quick Look (forward the real file directly to WeChat, WPS, AirDrop, or Photos without cluttering Files storage).
- **Built-in Extras**
  - Portable single-file executable for Windows 10 2004+ (x64); closing the window minimizes quietly to the system tray, with a Settings toggle to launch minimized at Windows sign-in.
  - 1-click English / 简体中文 switching, Light / Dark mode (follows Windows theme automatically by default), custom receiver name and AirPlay password, LAN Now Playing web dashboard, optional Home Assistant (MQTT) state publishing, and 1-click firewall and discovery diagnostics.

---

## Quick Start

1. Download the latest `WinAirReceiver-*-win-x64.zip` from [GitHub Releases](../../releases) (or build from source), extract it, and launch `WinAirReceiver.Windows.exe`.
2. When Windows Firewall prompts on first run, allow access on **Private networks**.
3. Make sure your phone and PC are on the same Wi-Fi / LAN:
   - **Stream Music**: Open Control Center on your iPhone → tap the AirPlay icon on the audio card → select your PC (defaults to `Windows AirPlay`).
   - **Share Files & Text**: Switch to the **Exchange** tab, click **Start Sharing** (or drag and drop files / press `Ctrl + V` to paste screenshots or files), and scan the QR code with your phone camera to exchange files, download multi-file `.zip` bundles, and sync clipboard text.
4. Clicking the window close button (`×`) hides WinAirReceiver to the system tray so AirPlay stays ready in the background. Right-click the tray icon and choose **Exit** to close completely.

---

## Two-Way File Transfers with iOS Shortcuts

### Option A: Phone → PC ("Send to PC")

If you want to send photos or files from your iPhone Share Sheet straight to your PC without opening a browser each time, set this up once (~1 minute):

1. **Enable upload & copy the URL on your PC**
   - Go to the **Settings** tab and turn on **Shortcut upload to PC (/upload)**.
   - Click **Copy URL** right next to the toggle to copy `http://<PC-IP>:8080/upload?filename=` to your clipboard (setting a static DHCP lease on your router keeps your PC's LAN IP constant).
2. **Create the Shortcut on your iPhone**
   - Open Apple's **Shortcuts** app, tap **`+`**, and name it **Send to PC**.
   - Tap **`ⓘ`** at the bottom → turn on **Show in Share Sheet** → tap **Done**.
   - Add **Repeat with Each** (using Shortcut Input), and inside the loop add these three actions in order:
     - **Text**: insert `Repeat Item` (change property to **Name**), type `.`, then insert `Repeat Item` again (change property to **File Extension**).
     - **URL Encode**: leave set to encode the Text above.
     - **Get Contents of URL**: paste the copied URL `http://<PC-IP>:8080/upload?filename=` followed by **URL Encoded Text**; expand **Show More**, set **Method** to `PUT`, **Request Body** to `File`, and choose **`Repeat Item`** as the file.
3. **Daily Use**
   - Select one or more photos or files in Photos, Files, or any app → tap **Share** → tap **Send to PC** to save them straight into your PC's receive folder.

### Option B: PC → Phone ("Pull from PC" — Open or Forward Real Files Directly)

If you want to pull shared files from your PC straight into another app (WeChat, WPS, Notes, AirDrop, Photos) without saving to the Files app first:

1. **Enable pull & copy the URL on your PC**
   - Go to **Settings** and turn on **Shortcut pull from PC (/shortcut/pull)**.
   - Click **Copy URL** next to the toggle (automatically includes your local `key=...` credential).
2. **Create a 2-action Shortcut on your iPhone**
   - Open Apple's **Shortcuts** app, tap **`+`**, and name it **Pull from PC**.
   - Action 1: **Get Contents of URL** → paste the copied `/shortcut/pull?key=...` URL (`GET`).
   - Action 2: **Share** (or **Quick Look**) using the output from Step 1.
   - *(Optional: when sharing 2+ files from PC, add `If File Extension is zip -> Extract Archive` between Step 1 and Step 2 to unpack before sharing.)*
3. **Daily Use**
   - Add files or press `Ctrl + V` to paste a screenshot in WinAirReceiver's **Exchange** tab, then tap **Pull from PC** on your iPhone to fetch the file directly into the native iOS Share Sheet (nothing is written to iPhone storage unless you save it).

> Note: Only enable persistent `/upload` and `/shortcut/pull` endpoints on trusted home or private LANs.

---

## FAQ & Troubleshooting

- **My iPhone doesn't see my PC in AirPlay**
  - Click **Diagnostics** in the top-right corner of the window; if a Windows Firewall rule is missing, use the one-click repair action.
  - Verify both devices are on the same subnet, router AP/client isolation is turned off, and no VPN is blocking local multicast traffic.
- **Does this support screen mirroring or video AirPlay?**
  - No. WinAirReceiver focuses on AirPlay 1 (RAOP) audio streaming and local LAN file/text exchange.
- **Where are received files, recordings, and settings stored?**
  - Received files and recorded `.wav` audio files are saved in your **Receive folder** (editable in **Settings**). App settings and logs default to `%APPDATA%\WinAirReceiver` (launch with `--portable` to keep settings alongside the executable).

---

## Build from Source

Requires the **.NET 10 SDK**:

```powershell
dotnet restore .\WinAirReceiver.sln
dotnet run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj
scripts\package-release.cmd -Version 0.4.1
```

---

## License

Licensed under [GPL-3.0-or-later](LICENSE).
