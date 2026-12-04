> Resolved 2026-07-12 — merged into docs/design/p7-native-windows.md and implemented/tested in src/WinAirReceiver.Windows/, src/WinAirReceiver.Windows/WindowsSmokeCommand.cs, scripts/p7-now-playing-smoke.ps1, and scripts/p7-smtc-smoke.ps1.

# 05 - P7 Native Windows Smoke Criteria

Context:

- WinRT route is confirmed: bump only `WinAirReceiver.Windows` to `net10.0-windows10.0.19041.0`.
- Toasts and SMTC require real Windows desktop behavior, not only CI.
- Portable mode should degrade to no toasts when Start Menu shortcut/AUMID registration is not appropriate.

## Questions For Fable 5

1. TFM bump verification.

   Proposed:
   - Change only `src/WinAirReceiver.Windows/WinAirReceiver.Windows.csproj`.
   - Verify normal build.
   - Verify single-file publish still works through existing scripts.
   - Verify Core remains `net10.0`.

   Requested ruling:
   - Any additional packaging check?
   - Should release notes mention the Windows 10 2004 floor explicitly?

2. Toast registration behavior.

   Proposed:
   - Set process AUMID on startup.
   - Create Start Menu shortcut only in normal installed/extracted mode.
   - If shortcut creation fails, toasts are disabled silently except for a diagnostics info finding.

   Requested ruling:
   - How to detect portable mode?
   - Should failure be completely silent, log-only, or visible in diagnostics?
   - Should user get a tray menu item "Enable notifications"?

3. Toast event policy.

   Proposed:
   - Toast on receiver fault.
   - Toast on sender connected.
   - Toast on sender disconnected only if connection lasted longer than a small threshold.
   - Debounce same kind within 30 seconds.

   Requested ruling:
   - Which events are MVP?
   - Debounce windows.
   - Whether connect/disconnect toasts should be opt-in.

4. SMTC smoke acceptance.

   Proposed manual pass:
   - Start receiver.
   - Play from iPhone.
   - Windows media overlay shows title/artist/artwork when available.
   - Hardware play/pause maps to DACP and affects iPhone playback.
   - Hardware next/previous maps to DACP.
   - Stop/disconnect clears SMTC or marks stopped.

   Requested ruling:
   - Exact minimum pass criteria.
   - Whether artwork is required for MVP pass or optional.
   - How to handle media-key arbitration with other active media apps.

5. Now Playing window and GDI lifecycle.

   Proposed:
   - Add UI-state aggregator that marshals to UI thread.
   - Decode artwork off UI thread.
   - Dispose previous `Image` on update.
   - Manual smoke includes rapid track changes and checking process handle/GDI count does not grow unbounded.

   Requested ruling:
   - How long/what workload is enough for GDI leak smoke?
   - Should this be a script checklist or a diagnostics metric?

6. Dark mode.

   Proposed:
   - Defer deep theming unless .NET WinForms dark mode API is reliable.
   - If enabled, keep the experimental warning suppression local.

   Requested ruling:
   - Is dark mode required for P7.1 MVP, or can tray states + Now Playing window ship first?
   - Preferred fallback if `Application.SetColorMode` is not stable.
