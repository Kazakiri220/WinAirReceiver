> Resolved 2026-07-13 — merged into docs/design/p6-files-and-diagnostics.md and docs/design/p6-multipart-parser-review.md; implemented/tested in src/WinAirReceiver.Core/Http/, src/WinAirReceiver.Windows/FileReceive/, tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs, and src/WinAirReceiver.Windows/WindowsSmokeCommand.cs.

# 04 - P6 Multipart And Web Status

Context:

- Multipart and browser page are explicitly deferred until raw PUT is trusted.
- The local web service has a master switch, plus separate sub-toggles for file upload and status page.
- Status page exposes now-playing/artwork on the LAN, so it is a privacy surface.

## Questions For Fable 5

1. Multipart review gate.

   Proposed:
   - Do not merge multipart as user-facing until Fable 5 reviews the parser design and hostile-body test table.
   - Keep raw PUT available independently.

   Requested ruling:
   - What exact artifacts should Codex provide for review?
   - Parser state diagram?
   - Test table only?
   - Code diff plus threat-model checklist?

2. Multipart scope.

   Proposed:
   - Accept only one file part.
   - Prefer part named `file`; otherwise first file-like part with filename.
   - Ignore non-file fields up to bounded size.
   - Reject multiple file parts to avoid amplification.

   Requested ruling:
   - Confirm first-file-only behavior.
   - Confirm whether browser multiple-select should be unsupported in 0.2.

3. Web status API projection.

   Proposed `/api/status` shape:
   - receiver running/stopped/faulted.
   - receiver name.
   - selected local address.
   - sender IP only if already exposed in diagnostics/logs and redacted where needed.
   - now-playing title/artist/album/duration/position/hasArtwork.
   - volume/muted.
   - upload enabled and max size.

   Requested ruling:
   - Should sender IP be exposed on the unauthenticated LAN web page?
   - Should local address be exposed?
   - Should fault messages be exposed, or summarized?

4. Artwork endpoint.

   Proposed:
   - `GET /api/artwork`
   - returns current artwork bytes with stored MIME type.
   - `404` if none.
   - `ETag` is SHA-256 of bytes.
   - `Cache-Control: no-store` or short cache with ETag?

   Requested ruling:
   - Preferred cache behavior.
   - Any privacy warning beyond the status-page toggle text?

5. Web page implementation.

   Proposed:
   - Single embedded HTML file.
   - Inline CSS and vanilla JS.
   - No external assets/CDN/framework.
   - Functional layout only; user may later polish visual design.

   Requested ruling:
   - Is a minimal functional page acceptable for first pass?
   - Any required copy for the upload/privacy warning?
   - Should QR code be in scope for P6.3 or deferred?

6. Switch behavior.

   Proposed:
   - Master off: no HTTP listener.
   - Master on + status off + upload on: only upload route works; `/` shows a tiny upload-only page or 404?
   - Master on + status on + upload off: status page works; upload routes return 403 with plain-language disabled message.

   Requested ruling:
   - Exact behavior for `/` when status is off but upload is on.
   - Whether disabled sub-routes should be `403`, `404`, or explanatory page.
