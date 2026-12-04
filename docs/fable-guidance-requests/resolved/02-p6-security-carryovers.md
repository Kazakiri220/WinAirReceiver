> Resolved 2026-07-10 — merged into docs/design/p6-files-and-diagnostics.md and implemented/tested in src/WinAirReceiver.Core/Rtsp/RtspDigestAuthenticator.cs, src/WinAirReceiver.Core/Rtsp/RtspServer.cs, src/WinAirReceiver.Windows/FatalErrorReporter.cs, src/WinAirReceiver.Windows/WindowsReceiverSettingsStore.cs, Directory.Build.props, tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs, tests/WinAirReceiver.Core.Tests/RtspIntegrationSmokeTests.cs, and src/WinAirReceiver.Windows/WindowsSmokeCommand.cs.

# 02 - P6 Security Carry-Overs

Context:

- Roadmap now says these run before P6.1 raw PUT:
  - Digest nonce single-use.
  - Remove Basic authentication branch.
  - RTSP concurrent-connection cap.
  - WinForms global exception handlers.
  - Settings-layer validation.
  - Assembly version stamping.

## Questions For Fable 5

1. Digest nonce replay behavior.

   Proposed:
   - Delete nonce on successful digest authentication.
   - A second request reusing the same nonce gets a fresh `401` challenge.
   - Do not try monotonic `nc` tracking yet.

   Requested ruling:
   - Is delete-on-success enough for 0.2?
   - Should nonce be bound to remote endpoint or connection before deletion?
   - Should failed attempts keep the nonce valid until expiry?

2. Basic authentication removal.

   Proposed:
   - Remove `Basic` scheme dispatch entirely.
   - Tests assert a `Basic ...` authorization header does not authenticate, even with the right password.
   - Server replies with Digest challenge only.

   Requested ruling:
   - Confirm no compatibility exception is needed.
   - Confirm expected log event: warning, information, or no special log.

3. RTSP concurrent-connection cap.

   Proposed:
   - Add a semaphore around accepted client handling.
   - Default max active RTSP clients: 8.
   - If full, close the accepted TCP client after a structured warning log.

   Requested ruling:
   - Confirm default cap value.
   - Should overflow receive an RTSP `503 Service Unavailable`, or immediate close?
   - Should probe connections count the same as playback connections? Current leaning: yes, because the resource is socket/handler pressure.

4. Global WinForms exception handlers.

   Proposed:
   - Install `Application.ThreadException`.
   - Install `AppDomain.CurrentDomain.UnhandledException`.
   - Convert fire-and-forget startup to a wrapper that catches, stores `LastError`, and shows a tray/error message where possible.

   Requested ruling:
   - Should unhandled exceptions attempt diagnostics export automatically, or only show/log?
   - If logging has not started yet, where should startup-global errors be recorded?
   - Do we want a "fatal-error.txt" in the data folder?

5. Settings-layer validation.

   Proposed:
   - Receiver name: trim, non-empty, max 63 visible chars, remove control characters.
   - RTSP port: 1-65535, but maybe reject privileged ports below 1024 unless explicitly configured.
   - Config directory: normalize non-empty, create on save/load only where current behavior does.

   Requested ruling:
   - Exact receiver-name max length and character policy.
   - Whether ports below 1024 should be rejected, warned, or allowed.
   - Whether invalid loaded settings should be repaired silently or preserved and surfaced as an error.

6. Assembly version stamping.

   Proposed:
   - Add version properties in project/Directory.Build.props.
   - Let package script pass `-p:Version=<Version>`.
   - Manifest records version and exe product version.

   Requested ruling:
   - Source of truth for version: script argument, csproj property, or both?
   - Should `AssemblyVersion` stay stable while `FileVersion` changes, or all match release version?
