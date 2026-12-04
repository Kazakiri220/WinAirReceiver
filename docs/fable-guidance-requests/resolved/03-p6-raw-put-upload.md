> Resolved 2026-07-10 — merged into docs/design/p6-files-and-diagnostics.md and implemented/tested in src/WinAirReceiver.Core/Http/, src/WinAirReceiver.Windows/FileReceive/, src/WinAirReceiver.Windows/ReceiverHost.cs, tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs, tests/WinAirReceiver.Core.Tests/MdnsSmokeTests.cs, and src/WinAirReceiver.Windows/WindowsSmokeCommand.cs.

# 03 - P6 Raw PUT Upload MVP

Context:

- Decision is confirmed: hand-written HTTP/1.1 over `TcpListener`, not `HttpListener`.
- Raw `PUT /upload` ships before multipart and before the browser page.
- Default receive folder is `Downloads\WinAirReceiver` resolved through `FOLDERID_Downloads`.
- Upload service is off by default and gated by settings.
- Limits are confirmed in principle:
  - 4 GB default per-file cap.
  - 64 GB hard ceiling.
  - target-drive free-space precheck with 1 GB margin.
  - aggregate in-flight quota and concurrent upload cap.

## Questions For Fable 5

1. HTTP body support for MVP.

   Proposed MVP:
   - Accept `Content-Length`.
   - Accept `Transfer-Encoding: chunked`.
   - Reject requests with neither body length nor chunked.
   - Reject multiple or conflicting `Content-Length` headers.
   - Reject unsupported transfer encodings.

   Requested ruling:
   - Is chunked required for raw PUT MVP, or can MVP first require `Content-Length`?
   - If chunked is included, should failed chunk parsing close the TCP connection without HTTP response?

2. Filename header contract.

   Proposed:
   - Preferred header: `X-Filename`.
   - Optional fallback: filename from query string `PUT /upload?filename=...`.
   - If missing or empty after sanitization, generate `upload-<timestamp>.bin`.

   Requested ruling:
   - Header name.
   - Whether query-string fallback is allowed.
   - Generated-name format.

3. Plain-language error responses.

   Proposed:
   - `413 Payload Too Large`: "The file is larger than the configured WinAirReceiver upload limit."
   - `507 Insufficient Storage`: "There is not enough free space in the receive folder drive."
   - `409 Conflict` only if collision resolution somehow fails.
   - `400 Bad Request` for malformed headers/chunks.
   - `503 Service Unavailable` for concurrent/quota cap.

   Requested ruling:
   - Confirm status code mapping.
   - Provide preferred user-facing text, especially for iOS Shortcuts and Safari.

4. Aggregate in-flight quota arithmetic.

   Proposed:
   - Concurrent uploads default: 3.
   - Aggregate in-flight bytes default: `min(3 * perFileCap, freeSpace - 1 GB margin)` at admission time.
   - For known `Content-Length`, reserve declared bytes before streaming.
   - For chunked, reserve in increments while streaming.

   Requested ruling:
   - Exact default aggregate quota.
   - Whether aggregate quota should be a setting or fixed derived value.
   - Whether reserve-by-declared-length is too conservative for uploads that fail early.

5. Receive root validation.

   Proposed:
   - Root must be writable.
   - Root must not be a Windows system directory.
   - Root should be under the user profile or a user-selected folder.
   - If under OneDrive/cloud sync, warn but allow.

   Requested ruling:
   - Exact "inside user profile" rule for redirected Downloads on another drive.
   - How to detect cloud-sync roots well enough for MVP.
   - Whether network shares should be allowed.

6. Atomic write details.

   Proposed:
   - Write to `<receiveRoot>\.incoming\<guid>.part`.
   - Flush to disk before rename.
   - Move to final path with collision suffix.
   - Delete incomplete `.part` on request cancellation when possible.
   - Clean stale `.part` files on service startup.

   Requested ruling:
   - Stale `.part` age threshold.
   - Whether `.incoming` should be hidden.
   - Whether final file should preserve original extension after sanitization.

7. mDNS advertisement.

   Proposed:
   - Advertise `_http._tcp.local.` only when local web service is enabled.
   - TXT includes `path=/`.
   - Do not advertise upload separately.

   Requested ruling:
   - Confirm service type and TXT keys.
   - Should upload-enabled/status-enabled appear in TXT, or keep it minimal?
