# P6 Multipart Parser Review Artifact

Status: reviewed implementation. `POST /upload` is user-facing for browser `multipart/form-data`;
it streams the first file part directly into the Windows host's `.incoming` staging file. Raw
`PUT /upload` remains available for Shortcuts and other non-browser clients.

## State Machine

```text
Start
  -> read initial "--boundary" line
  -> PartHeaders

PartHeaders
  -> read ASCII header lines until blank line
  -> reject folded/malformed headers
  -> reject if per-part header byte cap is exceeded
  -> PartBody

PartBody
  -> stream bytes until CRLF "--" boundary is matched
  -> if part has filename and no file was stored yet:
       copy bytes to caller-provided destination, capped by maxFileBytes
  -> if part is non-file:
       discard bytes, capped by maxNonFilePartBytes
  -> if part has filename and a file was already stored:
       stop without reading/allocating the second file body
  -> BoundarySuffix

BoundarySuffix
  -> empty suffix: next PartHeaders
  -> "--" suffix: final boundary reached, return
  -> anything else: reject malformed boundary

End
  -> success only after a first file part was found
  -> missing final boundary rejects unless stopped at a second file part by design
```

Boundary matching is byte-based and keeps only a small pending delimiter window, so boundaries may
span read buffers without requiring the whole body in memory.

## Hostile-Body Test Table

| Case | Expected |
| --- | --- |
| Non-file field, then file part, then non-file field, with 3-byte source chunks | First file stored byte-equal; final boundary reached |
| Filename `..\\unsafe.txt` | Suggested filename becomes `unsafe.txt` through `FileNameSanitizer` |
| Body ends before any final boundary | Reject with `MultipartFormParseException` |
| Per-part headers exceed configured cap | Reject with `MultipartFormParseException` |
| Non-file field body exceeds configured cap | Reject with `MultipartFormParseException` |
| Second file part appears after the first stored file | Stop at the second file part; do not read or allocate its body |
| Browser `POST` has no `Content-Length` | `411 Length Required`; no storage reservation is made |
| Browser `POST` has non-multipart `Content-Type` | `400 Bad Request`; no file is stored |
| Multipart envelope exceeds the configured upload cap | `413 Payload Too Large` before body parsing |

Automated coverage lives in `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`:

- `ParsesMultipartFirstFileAcrossReadChunksAsync`
- `MultipartRejectsMissingFinalBoundaryAsync`
- `MultipartRejectsOversizedHeadersAndNonFileFieldsAsync`
- `MultipartStopsAtSecondFilePartWithoutReadingItAsync`

## Threat-Model Checklist

- Boundary spanning read buffers: covered by a chunked test stream and byte-window matching.
- Per-part header size cap: `DefaultMaxPartHeaderBytes` with test override coverage.
- First-file-only: parser stores the first file-like part and stops when a second file part starts.
- Missing final boundary rejected: EOF before final delimiter throws.
- Filename handling: `Content-Disposition` filename is sanitized with `FileNameSanitizer` before
  being returned to callers.
- Total/file bytes cap: file copy enforces caller-provided `maxFileBytes`.
- Non-file amplification cap: ignored non-file fields enforce `DefaultMaxNonFilePartBytes`.
- User-facing route: `POST /upload` requires one multipart `Content-Type`, one bounded
  `Content-Length`, and uses the same host-side concurrency/free-space reservation and hidden staging
  directory as raw PUT. Parse failure deletes the staging file; successful first-file uploads rename
  atomically into the receive root.
