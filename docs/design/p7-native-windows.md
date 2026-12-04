# P7 — Native Windows Experience (0.3)

Goal: make the receiver feel native, not "a background process you can't see." The pivot is the
**WinRT interop bridge** (P7.2) — build it once and it unlocks both toasts (P7.3) and SMTC + media
keys (P7.4). Sequence:

1. [P7.1 Tray states + Now Playing window + dark mode](#p71-tray-states-now-playing-window-dark-mode)
   — no new dependencies, start here.
2. [P7.2 WinRT interop bridge](#p72-winrt-interop-bridge) — **decision + foundation** for 3 and 4.
3. [P7.3 Toast notifications](#p73-toast-notifications).
4. [P7.4 SMTC + media keys → DACP](#p74-smtc--media-keys--dacp).
5. [P7.5 Diagnostics metrics visualization](#p75-diagnostics-metrics-visualization) — also the
   debugging oracle for P8.

Read `docs/design/README.md` first. Everything here is host-side (`WinAirReceiver.Windows`); Core
contracts (`INowPlayingSink`, `DacpRemoteControlService`, metrics) stay UI-agnostic.

---

## P7.1 Tray states, Now Playing window, dark mode

### Tray icon states

- Four states: idle/stopped, waiting (running, no sender), playing, fault. Ship four embedded
  `.ico` resources (or render at runtime), swap `NotifyIcon.Icon` + tooltip on state change.
- Drive from existing signals: `RtspRuntimeActivity` / runtime state for running-vs-fault, the
  now-playing sink for playing-vs-waiting. Add a small `ReceiverUiState` aggregator in the host that
  subscribes to those and raises one "state changed" event the tray + window both consume.

### Now Playing window

- WinForms `Form`: artwork (`PictureBox`), title/artist/album labels, progress bar
  (position/duration), volume indicator, and transport buttons play/pause/prev/next.
- **Data in:** `INowPlayingSink` updates (title/artist/album/artwork/progress/volume).
- **Controls out:** wire buttons to the existing `DacpRemoteControlService` (play/pause/prev/next
  already implemented). Volume-set to the sender is DACP `setproperty?dmcp.volume=` if you want a
  working volume slider — otherwise show volume read-only for MVP.
- Double-click tray → toggle window; window is closable to tray, app keeps running.

### Threading (the classic WinForms trap)

Now-playing/runtime events arrive on **RTSP/RTP background threads**. WinForms controls have thread
affinity — touching them off the UI thread corrupts or throws. Marshal every update through the
form's `SynchronizationContext` / `Control.BeginInvoke`. Centralize this: the `ReceiverUiState`
aggregator captures the UI `SynchronizationContext` and posts; UI code never sees a background
thread. Get this wrong and you get intermittent, unreproducible crashes.

### Artwork lifecycle (GDI handle leaks)

Decode artwork bytes to `Image` for display and **dispose the previous `Image`** on every update —
undisposed `Bitmap`/`Image` leak GDI handles and will crash the process after enough track changes.
Decode off the UI thread, assign on the UI thread.
The manual smoke checklist includes rapid track change x50 while watching the process GDI-object
count; it must not grow monotonically.

### Dark mode

- Dark mode is not required for the P7.1 MVP. Ship tray states and the Now Playing window first; dark
  mode must not block that milestone.
- **Preferred:** .NET's WinForms dark mode API (`Application.SetColorMode(SystemColorMode.Dark)` /
  `SystemColorMode.System`). It is marked **experimental** (analyzer id in the `WFO****` family) —
  using it requires suppressing that diagnostic *locally and explicitly* (not globally), and a note
  that it's experimental. Verify it behaves on the target .NET 10 build before committing.
- **Fallback / complement:** title-bar dark via `DwmSetWindowAttribute(hwnd,
  DWMWA_USE_IMMERSIVE_DARK_MODE=20, &TRUE, 4)` (attribute `19` on pre-20H1 builds — try 20, fall back
  to 19), plus manual control back/fore colors. Detect system theme from
  `HKCU\...\Themes\Personalize\AppsUseLightTheme`.
- Don't hand-theme every control if `SetColorMode` works — pick one path, note the decision.

### Testing

UI is manual-smoke territory. Extract the testable parts to Core-ish pure logic: the
`ReceiverUiState` state-machine (inputs → which of the 4 states) is a pure function → unit-test the
transitions. The window/tray themselves get a manual checklist under `scripts/`, including the GDI
handle smoke above; the current checklist entry point is `scripts/p7-now-playing-smoke.cmd`.

---

## P7.2 WinRT interop bridge

SMTC and Toasts are WinRT APIs. The route is confirmed: bump only the `WinAirReceiver.Windows` host
project from `net10.0-windows` to `net10.0-windows10.0.19041.0`. Do not change Core's `net10.0`
target.

### The two paths

**A. Windows SDK WinRT projections via the TFM (confirmed).**
Change the host TFM to `net10.0-windows10.0.19041.0`. This
makes the SDK's built-in WinRT projections available — `Windows.Media.SystemMediaTransportControls`,
`Windows.UI.Notifications.ToastNotificationManager`, `Windows.Storage.Streams`, etc. — as normal
typed C#.

- **Not a NuGet supply-chain dependency:** these are Microsoft-shipped SDK projection assemblies, in
  the same family as the Windows Forms/SDK references already in use. The minimum supported build for
  the host becomes Windows 10 2004 / 20H1. Confirm **single-file self-contained publish still
  succeeds** and the package script's managed-DLL assertion still passes.

**B. Hand-rolled COM / `IInspectable` activation (not recommended).**
Reach WinRT via raw `RoGetActivationFactory` / `IInspectable` / `HSTRING`. Zero TFM change, but SMTC
through raw COM is genuinely painful (activation factories, boxing, event sinks) and high-bug-risk.
This remains only a fallback if a future implementation conflict proves the TFM route unusable. Do
not build it speculatively.

Path A is the implementation path. It is Windows SDK surface, not a third-party NuGet dependency.

### The non-packaged-app gotchas (both toasts and SMTC hit these)

- **SMTC in a Win32/WinForms app has no `CoreWindow`.** `SystemMediaTransportControls.
  GetForCurrentView()` throws — there is no XAML view. The correct API is the interop:
  `ISystemMediaTransportControlsInterop::GetForWindow(HWND)` (QI from the SMTC activation factory,
  pass the tray app's main window HWND). **This is the single most important fact in this doc for
  SMTC.** Wrap it once in the bridge; everything else uses the returned `SystemMediaTransportControls`.
- **Toasts need an AUMID + Start-Menu shortcut** for a non-packaged app. Without a registered
  Application User Model ID and a Start-Menu shortcut carrying `System.AppUserModel.ID`, toasts
  either don't appear or have no app identity. See P7.3.

### Bridge shape

Put a thin, testable-at-the-seam facade in the host:

```csharp
// Windows host. One place that knows about WinRT; the rest of the app depends on these interfaces.
public interface ISystemMediaController   // implemented over SMTC (P7.4)
{
    void UpdateNowPlaying(NowPlayingDisplay display, PlaybackState state);
    void Clear();
    event EventHandler<MediaTransportCommand> CommandRequested; // play/pause/next/prev from OS
}

public interface IToastNotifier            // implemented over ToastNotificationManager (P7.3)
{
    void Show(ToastKind kind, string title, string message);
}
```

The rest of the app talks to `ISystemMediaController` / `IToastNotifier`. The WinRT-touching
implementations are the only files that need the TFM'd APIs. This keeps the "dependency" contained
and lets the wiring logic (now-playing → SMTC display, DACP → command) be tested with fakes.

### Verification

- Change only the Windows csproj.
- Verify normal build and single-file publish via the existing scripts.
- Verify Core remains `net10.0`.
- Run `p5w1` zero-warning verification because the TFM bump can surface new analyzer warnings.
- Mention the Windows 10 2004 minimum in release notes.

---

## P7.3 Toast notifications

Depends on P7.2 (path A) + AUMID registration.

- **AUMID + shortcut registration:** set the process AUMID (`WinAirReceiver`) at startup. In normal
  mode, create an idempotent Start Menu shortcut for the exe with `PKEY_AppUserModel_ID` carrying the
  same AUMID. The
  `ToastNotificationManagerCompat` helper from the Community Toolkit would do this for you but it's a
  **NuGet dep** — do the registration by hand (shortcut via `IShellLink` + `IPropertyStore` COM, or a
  minimal helper) to stay zero-dep. This is fiddly; budget for it.
- **Portable mode:** detect it by explicit signal (`--portable`) or a `--config-dir` beside the exe.
  Portable mode does not write a Start Menu shortcut; toasts gracefully degrade to off. Registration
  failure is log-only plus an informational diagnostics finding, not a popup. Provide a tray
  "Enable notifications" item that attempts registration on demand.
- **Events:** MVP toasts are receiver fault and unexpected sender disconnect after a connection lasted
  about 10 seconds. Connect toasts are off by default and become an opt-in preference. Debounce the
  same kind within 30 seconds and suppress duplicate consecutive states.
- **Content:** simple text toasts for MVP (title + line). Artwork optional.
- **Activation (clicking the toast):** actionable toasts for a non-packaged app need a COM activator
  registration (`INotificationActivationCallback` + CLSID in registry) — more surface. MVP ships
  **non-actionable** toasts; document the activation upgrade path (click → open Now Playing window /
  export diagnostics) as a follow-up.

### Testing

The debounce/coalescing/state-dedup logic is pure → unit-test it (feed an event timeline, assert
which toasts fire). AUMID/shortcut registration state, portable skip, and user-triggered enablement
are covered by the Windows smoke command with fakes; the actual toast display + real Start Menu
shortcut behavior is manual smoke.

---

## P7.4 SMTC + media keys → DACP

Depends on P7.2. This is the flagship UX of the milestone: the Windows media overlay shows what the
iPhone is playing, and the keyboard's media keys control the iPhone.

### Why SMTC is also the media-key mechanism

SMTC delivers hardware media-key presses (play/pause/next/prev) to your app as
`SystemMediaTransportControls.ButtonPressed`. This is the **correct** way to capture media keys — do
**not** install a `WH_KEYBOARD_LL` global hook (fragile, security-smelly, breaks on secure desktop).
Register with SMTC and Windows routes the keys to you when you're the active media session.

### Flow

1. Get SMTC via `ISystemMediaTransportControlsInterop::GetForWindow(HWND)` (P7.2).
2. Populate the display from `INowPlayingSink`: `DisplayUpdater` type=Music,
   title/artist/album; `Thumbnail` from a `RandomAccessStreamReference` over the artwork bytes;
   call `Update()`. Refresh on every now-playing change (marshal threading like P7.1).
3. Set `PlaybackStatus` (Playing/Paused/Stopped) from runtime/now-playing state, and
   `IsPlayEnabled`/`IsPauseEnabled`/`IsNextEnabled`/`IsPreviousEnabled = true`.
4. Handle `ButtonPressed` → map to `DacpRemoteControlService` commands (the existing play/pause/prev/
   next). Marshal the DACP call off the SMTC callback thread.
5. On disconnect/stop, `Clear()` the display and set `PlaybackStatus=Closed/Stopped`.

### Gotchas

- **HWND interop path is mandatory** (P7.2) — no CoreWindow in WinForms.
- **You must actually enable buttons and call `Update()`** or nothing shows / keys don't route.
- **Media-key arbitration:** Windows routes keys to the most-recently-active media session. If the
  user also has Spotify/browser playing, focus arbitration decides who gets the key. Document this;
  it's expected behavior, not a bug.
- Thumbnail stream lifetime: keep the backing stream alive until `Update()` consumes it; dispose
  after.

### Testing

The mapping layer (SMTC button → DACP command, now-playing → `DisplayUpdater` fields) is logic behind
the `ISystemMediaController` seam → unit-test with a fake SMTC + a fake DACP service, asserting
button→command and state→display projections. Real SMTC + physical media keys = manual smoke
(`scripts/p7-smtc-smoke.cmd` checklist). Minimum pass: overlay shows title/artist during playback;
hardware play/pause changes iPhone playback through DACP; next/previous map to DACP; stop/disconnect
clears or marks SMTC stopped. Artwork is optional for the MVP pass. Media-key arbitration with other
active media apps is expected Windows behavior; verify keys act on WinAirReceiver when it is the
most-recently-active media session.

---

## P7.5 Diagnostics metrics visualization

### What / why

The pipeline already emits packet-loss / jitter / buffer / decode-error data to JSONL. Surface it
live so "it stutters sometimes" becomes a picture. **Also** the oscilloscope for P8 sender debugging
— define the metric model cleanly now so P8 can reuse it.

### Approach

- **Core:** a lightweight metrics surface the RTP/audio pipeline updates on the hot path with
  near-zero cost — `Interlocked` counters + periodic sampled snapshots into a fixed ring buffer
  (last N seconds). Define `IMetricsSink` / a `PipelineMetrics` snapshot record
  (packetsReceived, packetsLost, jitterMs, bufferOccupancy, decodeErrors, underruns). No allocation
  on the audio path — sample and copy on a timer, not per packet.
- **Windows:** render the ring buffer in the diagnostics window with **owner-drawn GDI+ sparklines**
  (`Panel.Paint`), no charting library (zero-dep). Also expose the snapshot on the P6.3 web
  `/api/status` for a browser chart.

### Notes

- Hot-path discipline: the audio/RTP loop must not do formatting, locking, or allocation to record a
  metric — increment an `Interlocked` counter, nothing more. The UI/timer thread reads and renders.
- Keep the metric model stable and documented — P8's sender uses the receiver's metrics as its
  correctness oracle.
- The host samples the recorder once per second into a 120-entry ring buffer. `packetsReceived`
  counts data-channel RTP packets that have a valid header/payload range and match the negotiated
  audio payload type; `packetsLost` is the forward sequence-number gap (including `ushort` wrap).
  `jitterMs` is the RFC 3550-style transit-time estimate after two in-order packets.
  `bufferOccupancy` is the latest audio sink padding-frame count. `decodeErrors` covers malformed
  audio RTP, unavailable/decrypt failures, and frames that cannot decode to PCM. `underruns`
  counts sink writes that are rejected, report an error, or drop frames.

### Testing

Ring buffer + counter aggregation is pure → unit-test (feed synthetic events, assert snapshot math,
wrap-around, windowing). Rendering is manual.
