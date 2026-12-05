// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;

namespace WinAirReceiver.Core.Tests;

public static class P9Week4SmokeTests
{
    private const string Token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
    private const string FileId = "AAECAwQFBgcICQoL";
    private const string Code = "000G40R40M";

    public static bool ParsesStrictJoinForms()
    {
        return FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code=000g4-0r40m"), out var normalized)
            && normalized == "000g4-0r40m"
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code=one&code=two"), out _)
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("extra=x"), out _)
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code=%"), out _)
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code=%00"), out _)
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code="), out _)
            && !FormUrlEncodedParser.TryParseJoinCode(Encoding.ASCII.GetBytes("code=000G40R40M&"), out _);
    }

    public static async Task<bool> StrictJoinEndpointAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        var logger = new TestStructuredLogger();
        var mainResult = await WithServerAsync(provider, new TestMultipartHandler(), fileUploadEnabled: false, async port =>
        {
            var validBody = Encoding.ASCII.GetBytes("code=000G40R40M");
            var valid = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded; charset=UTF-8"), ("Content-Length", validBody.Length.ToString())],
                validBody).ConfigureAwait(false);
            var wrongType = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "text/plain"), ("Content-Length", validBody.Length.ToString())],
                []).ConfigureAwait(false);
            var duplicateBody = Encoding.ASCII.GetBytes("code=000G40R40M&code=x");
            var duplicate = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", duplicateBody.Length.ToString())],
                duplicateBody).ConfigureAwait(false);
            var transferEncoded = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", validBody.Length.ToString()), ("Transfer-Encoding", "chunked")],
                []).ConfigureAwait(false);
            var missingLength = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded")],
                []).ConfigureAwait(false);
            var oversized = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", "1025")],
                []).ConfigureAwait(false);
            var wrongMethod = await SendAsync(port, "GET", "/exchange/join", [], []).ConfigureAwait(false);
            var invalidCharset = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded; charset=ISO-8859-1"), ("Content-Length", validBody.Length.ToString())],
                []).ConfigureAwait(false);
            var conflictingLength = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", validBody.Length.ToString()), ("Content-Length", (validBody.Length + 1).ToString())],
                []).ConfigureAwait(false);
            var malformedLength = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", "not-a-length")],
                []).ConfigureAwait(false);
            var wrongCodeBody = Encoding.ASCII.GetBytes("code=000G40R40N");
            var wrongCode = await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", wrongCodeBody.Length.ToString())],
                wrongCodeBody).ConfigureAwait(false);
            WireResponse? rateLimited = null;
            for (var attempt = 0; attempt < 6; attempt++)
            {
                rateLimited = await SendAsync(
                    port,
                    "POST",
                    "/exchange/join",
                    [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", validBody.Length.ToString())],
                    validBody).ConfigureAwait(false);
            }

            var formattedLogs = string.Join('\n', logger.Events.Select(JsonLineLogFormatter.Format));
            return valid.StatusCode == 303
                && valid.Header("Location") == "/x/" + Token + "/"
                && valid.Header("Cache-Control") == "no-store"
                && valid.Header("Referrer-Policy") == "no-referrer"
                && wrongType.StatusCode == 415
                && duplicate.StatusCode == 400
                && transferEncoded.StatusCode == 400
                && missingLength.StatusCode == 411
                && oversized.StatusCode == 413
                && invalidCharset.StatusCode == 415
                && conflictingLength.StatusCode == 400
                && malformedLength.StatusCode == 400
                && wrongCode.StatusCode == 404
                && rateLimited?.StatusCode == 429
                && rateLimited.Header("Retry-After") == "2"
                && wrongMethod.StatusCode == 405
                && wrongMethod.Header("Allow") == "POST"
                && provider.RedeemCount > 0
                && !formattedLogs.Contains(Code, StringComparison.Ordinal)
                && !formattedLogs.Contains(Token, StringComparison.Ordinal);
        }, logger).ConfigureAwait(false);

        var noSessionProvider = new TestFileExchangeProvider(allowUploads: true) { Snapshot = null };
        var noSessionBody = Encoding.ASCII.GetBytes("code=000G40R40M");
        var noSession = await SendWithNewServerAsync(
            noSessionProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            "POST",
            "/exchange/join",
            [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", noSessionBody.Length.ToString())],
            noSessionBody).ConfigureAwait(false);
        var expiredProvider = new TestFileExchangeProvider(allowUploads: true)
        {
            Snapshot = new FileExchangeSnapshot("expired", DateTimeOffset.UtcNow.AddMinutes(-1), true, [])
        };
        var expiredJoin = await SendWithNewServerAsync(
            expiredProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            "POST",
            "/exchange/join",
            [("Content-Type", "application/x-www-form-urlencoded"), ("Content-Length", noSessionBody.Length.ToString())],
            noSessionBody).ConfigureAwait(false);
        return mainResult
            && noSession.StatusCode == 404
            && expiredJoin.StatusCode == 404
            && noSession.BodyText == "The join request could not be completed."
            && expiredJoin.BodyText == noSession.BodyText;
    }

    public static async Task<bool> RendersSafeRootAndExchangePagesAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        provider.Snapshot = new FileExchangeSnapshot(
            "session-not-for-page",
            DateTimeOffset.UtcNow.AddMinutes(5),
            true,
            [new SharedFileSnapshot(FileId, "report<unsafe>.txt", 12, DateTimeOffset.UnixEpoch)]);

        var root = await SendWithNewServerAsync(provider, new TestMultipartHandler(), false, "GET", "/", [], []).ConfigureAwait(false);
        var page = await SendWithNewServerAsync(provider, new TestMultipartHandler(), false, "GET", $"/x/{Token}/", [], []).ConfigureAwait(false);
        provider.Snapshot = provider.Snapshot! with { AllowUploads = false };
        var readOnlyPage = await SendWithNewServerAsync(provider, new TestMultipartHandler(), false, "GET", $"/x/{Token}/", [], []).ConfigureAwait(false);
        provider.Snapshot = provider.Snapshot! with
        {
            AllowUploads = true,
            Files = Array.Empty<SharedFileSnapshot>()
        };
        var receiveOnlyPage = await SendWithNewServerAsync(provider, new TestMultipartHandler(), false, "GET", $"/x/{Token}/", [], []).ConfigureAwait(false);
        provider.Snapshot = null;
        var noSessionRoot = await SendWithNewServerAsync(provider, new TestMultipartHandler(), false, "GET", "/", [], []).ConfigureAwait(false);

        return root.StatusCode == 200
            && root.BodyText.Contains("Join a file exchange", StringComparison.Ordinal)
            && root.BodyText.Contains("action=\"/exchange/join\"", StringComparison.Ordinal)
            && !root.BodyText.Contains(Token, StringComparison.Ordinal)
            && !root.BodyText.Contains("session-not-for-page", StringComparison.Ordinal)
            && !root.BodyText.Contains("report_unsafe_.txt", StringComparison.Ordinal)
            && !root.BodyText.Contains("report<unsafe>.txt", StringComparison.Ordinal)
            && root.Header("Cache-Control") == "no-store"
            && root.Header("Referrer-Policy") == "no-referrer"
            && root.Header("X-Content-Type-Options") == "nosniff"
            && root.Header("X-Frame-Options") == "DENY"
            && page.StatusCode == 200
            && page.BodyText.Contains("Files from this PC", StringComparison.Ordinal)
            && page.BodyText.Contains("Download", StringComparison.Ordinal)
            && page.BodyText.Contains("multipart/form-data", StringComparison.Ordinal)
            && page.BodyText.Contains("/x/" + Token + "/upload", StringComparison.Ordinal)
            && page.BodyText.Contains("report_unsafe_.txt", StringComparison.Ordinal)
            && page.BodyText.Contains("12 B", StringComparison.Ordinal)
            && !page.BodyText.Contains("report<unsafe>.txt", StringComparison.Ordinal)
            && !page.BodyText.Contains("<script>alert", StringComparison.OrdinalIgnoreCase)
            && page.Header("Cache-Control") == "no-store"
            && page.Header("Referrer-Policy") == "no-referrer"
            && page.Header("X-Content-Type-Options") == "nosniff"
            && page.Header("X-Frame-Options") == "DENY"
            && page.Header("Content-Security-Policy")?.Contains("default-src 'none'", StringComparison.Ordinal) == true
            && readOnlyPage.StatusCode == 200
            && !readOnlyPage.BodyText.Contains("multipart/form-data", StringComparison.Ordinal)
            && readOnlyPage.BodyText.Contains("download-only", StringComparison.Ordinal)
            && receiveOnlyPage.StatusCode == 200
            && receiveOnlyPage.BodyText.Contains("ready to receive files", StringComparison.Ordinal)
            && receiveOnlyPage.BodyText.Contains("multipart/form-data", StringComparison.Ordinal)
            && noSessionRoot.StatusCode == 200
            && noSessionRoot.BodyText.Contains("Join a file exchange", StringComparison.Ordinal)
            && !noSessionRoot.BodyText.Contains(Token, StringComparison.Ordinal)
            && !noSessionRoot.BodyText.Contains("session-not-for-page", StringComparison.Ordinal)
            && !noSessionRoot.BodyText.Contains("report_unsafe_.txt", StringComparison.Ordinal)
            && !noSessionRoot.BodyText.Contains("report<unsafe>.txt", StringComparison.Ordinal);
    }

    public static async Task<bool> TemporaryUploadKeepsPersistentGateIndependentAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        var handler = new TestMultipartHandler();
        var boundary = "P9Week4";
        var safariBoundary = "----WebKitFormBoundaryP9Week4";
        var safariBody = Encoding.UTF8.GetBytes(MultipartBody(safariBoundary, "Content-Disposition: form-data; name=\"file\"; filename=\"photo.txt\"\r\n\r\nhello"));
        var body = Encoding.UTF8.GetBytes(MultipartBody(boundary, "Content-Disposition: form-data; name=\"file\"; filename=\"photo.txt\"\r\n\r\nhello"));
        var temporaryUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={safariBoundary}"), ("Content-Length", safariBody.Length.ToString())],
            safariBody).ConfigureAwait(false);
        var persistentUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "PUT",
            "/upload",
            [("Content-Length", "0")],
            []).ConfigureAwait(false);
        var persistentUploadEnabled = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "PUT",
            "/upload",
            [("Content-Length", "0")],
            []).ConfigureAwait(false);
        var temporaryUploadWithPersistentEnabled = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString())],
            body).ConfigureAwait(false);
        var missingTokenLength = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}")],
            []).ConfigureAwait(false);
        var conflictingTokenLength = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString()), ("Content-Length", (body.Length + 1).ToString())],
            body).ConfigureAwait(false);
        var oversizedTokenLength = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", "5")],
            [],
            maxUploadBytes: 4).ConfigureAwait(false);
        var malformedTokenMultipart = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", "text/plain"), ("Content-Length", "3")],
            Encoding.ASCII.GetBytes("abc")).ConfigureAwait(false);
        var rawTokenUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "PUT",
            $"/x/{Token}/upload",
            [("Content-Length", "0")],
            []).ConfigureAwait(false);

        provider.Snapshot = provider.Snapshot! with { AllowUploads = false };
        var disabledTemporaryUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString())],
            body).ConfigureAwait(false);

        provider.Snapshot = null;
        var noSessionTemporaryOff = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: false,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString())],
            body).ConfigureAwait(false);
        var noSessionPersistentUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "PUT",
            "/upload",
            [("Content-Length", "0")],
            []).ConfigureAwait(false);
        provider.Snapshot = new FileExchangeSnapshot("session", DateTimeOffset.UtcNow.AddMinutes(5), false, []);
        var persistentWhenExchangeOff = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "PUT",
            "/upload",
            [("Content-Length", "0")],
            []).ConfigureAwait(false);
        var wrongToken = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "POST",
            $"/x/{new string('B', FileExchangeSecrets.DirectTokenLength)}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString())],
            body).ConfigureAwait(false);
        provider.Snapshot = null;
        var expiredTemporaryUpload = await SendWithNewServerAsync(
            provider,
            handler,
            fileUploadEnabled: true,
            "POST",
            $"/x/{Token}/upload",
            [("Content-Type", $"multipart/form-data; boundary={boundary}"), ("Content-Length", body.Length.ToString())],
            body).ConfigureAwait(false);

        return temporaryUpload.StatusCode == 201
            && handler.MultipartCalls == 3
            && handler.LastBody.SequenceEqual("hello"u8.ToArray())
            && persistentUpload.StatusCode == 403
            && persistentUploadEnabled.StatusCode == 201
            && temporaryUploadWithPersistentEnabled.StatusCode == 201
            && missingTokenLength.StatusCode == 411
            && conflictingTokenLength.StatusCode == 400
            && oversizedTokenLength.StatusCode == 413
            && malformedTokenMultipart.StatusCode == 400
            && rawTokenUpload.StatusCode == 405
            && rawTokenUpload.Header("Allow") == "POST"
            && disabledTemporaryUpload.StatusCode == 403
            && noSessionTemporaryOff.StatusCode == 404
            && noSessionPersistentUpload.StatusCode == 201
            && persistentWhenExchangeOff.StatusCode == 201
            && wrongToken.StatusCode == 404
            && expiredTemporaryUpload.StatusCode == 404;
    }

    public static async Task<bool> ExchangeMessagesAndStateRoundTripSafelyAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        var logger = new TestStructuredLogger();
        return await WithServerAsync(provider, new TestMultipartHandler(), false, async port =>
        {
            const string secretMessage = "SecretClipboardText-12345";
            var jsonBody = Encoding.UTF8.GetBytes("{\"text\":\"  Hello\\r\\n" + secretMessage + "  \"}");
            var postJson = await SendAsync(
                port,
                "POST",
                $"/x/{Token}/messages",
                [
                    ("Content-Type", "application/json; charset=utf-8"),
                    ("Content-Length", jsonBody.Length.ToString()),
                    ("Accept", "application/json")
                ],
                jsonBody).ConfigureAwait(false);

            var formBody = Encoding.UTF8.GetBytes("text=Second+Line");
            var postForm = await SendAsync(
                port,
                "POST",
                $"/x/{Token}/messages",
                [
                    ("Content-Type", "application/x-www-form-urlencoded"),
                    ("Content-Length", formBody.Length.ToString())
                ],
                formBody).ConfigureAwait(false);

            var stateResponse = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/state",
                [],
                []).ConfigureAwait(false);

            provider.Snapshot = provider.Snapshot! with { AllowUploads = false };
            var forbiddenPost = await SendAsync(
                port,
                "POST",
                $"/x/{Token}/messages",
                [
                    ("Content-Type", "application/json"),
                    ("Content-Length", jsonBody.Length.ToString())
                ],
                jsonBody).ConfigureAwait(false);

            var logs = string.Join('\n', logger.Events.Select(WinAirReceiver.Diagnostics.JsonLineLogFormatter.Format));
            return postJson.StatusCode == 201
                && postJson.BodyText.Contains("\"ok\":true", StringComparison.Ordinal)
                && postForm.StatusCode == 303
                && postForm.Header("Location") == $"/x/{Token}/"
                && stateResponse.StatusCode == 200
                && stateResponse.BodyText.Contains(secretMessage, StringComparison.Ordinal)
                && stateResponse.BodyText.Contains("Second Line", StringComparison.Ordinal)
                && forbiddenPost.StatusCode == 403
                && !logs.Contains(Token, StringComparison.Ordinal)
                && !logs.Contains(secretMessage, StringComparison.Ordinal)
                && !logs.Contains("Second Line", StringComparison.Ordinal);
        }, logger).ConfigureAwait(false);
    }

    public static async Task<bool> BundleZipStreamsMultipleFilesWithinLeaseCapAsync()
    {
        var items = new[]
        {
            (Id: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa01", Name: "photo.jpg", Data: new byte[] { 1, 2, 3, 4, 5 }),
            (Id: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa02", Name: "中文文档.txt", Data: Encoding.UTF8.GetBytes("hello 中文")),
            (Id: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa03", Name: "clip.png", Data: Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray()),
            (Id: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa04", Name: "dup.txt", Data: Encoding.UTF8.GetBytes("first dup")),
            (Id: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa05", Name: "dup.txt", Data: Encoding.UTF8.GetBytes("second dup"))
        };
        var provider = new BundleTestExchangeProvider(items);
        var sanitizedRoute = HttpRouteLogSanitizer.Sanitize($"/x/{Token}/bundle.zip?extra=1");

        return await WithServerAsync(
            provider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port =>
            {
                using var client = new HttpClient();
                using var headRequest = new HttpRequestMessage(HttpMethod.Head, $"http://127.0.0.1:{port}/x/{Token}/bundle.zip");
                using var headResponse = await client.SendAsync(headRequest).ConfigureAwait(false);
                var headBytes = await headResponse.Content.ReadAsByteArrayAsync().ConfigureAwait(false);

                using var getResponse = await client.GetAsync($"http://127.0.0.1:{port}/x/{Token}/bundle.zip").ConfigureAwait(false);
                var zipBytes = await getResponse.Content.ReadAsByteArrayAsync().ConfigureAwait(false);

                await using var ms = new MemoryStream(zipBytes);
                using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
                var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (var entry in archive.Entries)
                {
                    await using var entryStream = await entry.OpenAsync().ConfigureAwait(false);
                    await using var copy = new MemoryStream();
                    await entryStream.CopyToAsync(copy).ConfigureAwait(false);
                    entries[entry.FullName] = copy.ToArray();
                }

                var pageHtml = await client.GetStringAsync($"http://127.0.0.1:{port}/x/{Token}/").ConfigureAwait(false);

                return sanitizedRoute == "/x/{token}/bundle.zip"
                    && headResponse.StatusCode == HttpStatusCode.OK
                    && headBytes.Length == 0
                    && getResponse.StatusCode == HttpStatusCode.OK
                    && pageHtml.Contains($"/x/{Token}/bundle.zip", StringComparison.Ordinal)
                    && archive.Entries.Count == 5
                    && entries["photo.jpg"].SequenceEqual(items[0].Data)
                    && entries["中文文档.txt"].SequenceEqual(items[1].Data)
                    && entries["clip.png"].SequenceEqual(items[2].Data)
                    && entries["dup.txt"].SequenceEqual(items[3].Data)
                    && entries["dup (1).txt"].SequenceEqual(items[4].Data)
                    && provider.ActiveLeases == 0
                    && provider.MaxConcurrentLeases == 1;
            }).ConfigureAwait(false);
    }

    public static async Task<bool> PreviewRouteServesInlineMediaAndBlocksExecutableTypesAsync()
    {
        const string photoId = "bbbbbbbbbbbbbb01";
        const string htmlId = "bbbbbbbbbbbbbb02";
        const string svgId = "bbbbbbbbbbbbbb03";
        var photoData = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var htmlData = Encoding.UTF8.GetBytes("<script>alert(1)</script>");
        var svgData = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        var provider = new BundleTestExchangeProvider(
        [
            (photoId, "photo.png", photoData),
            (htmlId, "attack.html", htmlData),
            (svgId, "attack.svg", svgData)
        ]);
        var sanitizedRoute = HttpRouteLogSanitizer.Sanitize($"/x/{Token}/preview/{photoId}/photo.png?extra=1");

        return await WithServerAsync(
            provider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port =>
            {
                var okPhoto = await SendAsync(
                    port,
                    "GET",
                    $"/x/{Token}/preview/{photoId}/photo.png",
                    [],
                    []).ConfigureAwait(false);
                var rangePhoto = await SendAsync(
                    port,
                    "GET",
                    $"/x/{Token}/preview/{photoId}/photo.png",
                    [("Range", "bytes=0-3")],
                    []).ConfigureAwait(false);
                var blockedHtml = await SendAsync(
                    port,
                    "GET",
                    $"/x/{Token}/preview/{htmlId}/attack.html",
                    [],
                    []).ConfigureAwait(false);
                var blockedSvg = await SendAsync(
                    port,
                    "GET",
                    $"/x/{Token}/preview/{svgId}/attack.svg",
                    [],
                    []).ConfigureAwait(false);
                var page = await SendAsync(port, "GET", $"/x/{Token}/", [], []).ConfigureAwait(false);
                var state = await SendAsync(port, "GET", $"/x/{Token}/state", [], []).ConfigureAwait(false);

                return sanitizedRoute == "/x/{token}/preview/{fileId}"
                    && okPhoto.StatusCode == 200
                    && okPhoto.Header("Content-Type") == "image/png"
                    && okPhoto.Header("Content-Disposition")?.StartsWith("inline;", StringComparison.Ordinal) == true
                    && okPhoto.Header("Content-Security-Policy")?.Contains("sandbox", StringComparison.Ordinal) == true
                    && okPhoto.Body.SequenceEqual(photoData)
                    && rangePhoto.StatusCode == 206
                    && rangePhoto.Header("Content-Type") == "image/png"
                    && rangePhoto.Body.SequenceEqual(photoData.AsSpan(0, 4).ToArray())
                    && blockedHtml.StatusCode == 200
                    && blockedHtml.Header("Content-Type") == "application/octet-stream"
                    && blockedHtml.Header("Content-Disposition")?.StartsWith("attachment;", StringComparison.Ordinal) == true
                    && blockedSvg.StatusCode == 200
                    && blockedSvg.Header("Content-Type") == "application/octet-stream"
                    && blockedSvg.Header("Content-Disposition")?.StartsWith("attachment;", StringComparison.Ordinal) == true
                    && page.BodyText.Contains($"/x/{Token}/preview/{photoId}/photo.png", StringComparison.Ordinal)
                    && !page.BodyText.Contains($"/x/{Token}/preview/{htmlId}/attack.html", StringComparison.Ordinal)
                    && !page.BodyText.Contains($"/x/{Token}/preview/{svgId}/attack.svg", StringComparison.Ordinal)
                    && state.BodyText.Contains("\"canPreview\":true", StringComparison.Ordinal)
                    && state.BodyText.Contains("\"canPreview\":false", StringComparison.Ordinal);
            }).ConfigureAwait(false);
    }

    public static async Task<bool> ShortcutPullRedirectsWithValidKeyAndRedactsSecretsAsync()
    {
        const string pullKey = "0123456789abcdef";
        var docBytes = Encoding.UTF8.GetBytes("hello shortcut document");
        var secondBytes = new byte[] { 1, 2, 3, 4 };
        var singleProvider = new ShortcutPullTestProvider([("cccccccccccccc01", "报告.docx", docBytes)]);
        var emptyProvider = new ShortcutPullTestProvider([]);
        var multiProvider = new ShortcutPullTestProvider(
        [
            ("cccccccccccccc01", "a.txt", docBytes),
            ("cccccccccccccc02", "b.bin", secondBytes)
        ]);
        var sanitizedRoute = HttpRouteLogSanitizer.Sanitize($"/shortcut/pull?key={pullKey}");

        // 1. Disabled returns 403 even with valid key.
        var disabled = await WithServerAsync(
            singleProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port => await SendAsync(port, "GET", $"/shortcut/pull?key={pullKey}", [], []).ConfigureAwait(false),
            shortcutPullEnabled: false,
            shortcutPullKey: pullKey).ConfigureAwait(false);

        // 2. Missing/wrong key returns 403; empty queue returns 404; valid single file returns 302 and follows cleanly; logs stay secret-free.
        var singleLogger = new TestStructuredLogger();
        var singleOk = await WithServerAsync(
            singleProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port =>
            {
                var wrongKey = await SendAsync(port, "GET", "/shortcut/pull?key=wrongkeywrongkey", [], []).ConfigureAwait(false);
                var missingKey = await SendAsync(port, "GET", "/shortcut/pull", [], []).ConfigureAwait(false);
                var redirect = await SendAsync(port, "GET", $"/shortcut/pull?key={pullKey}", [], []).ConfigureAwait(false);
                var expectedLocation = $"/x/{Token}/files/cccccccccccccc01/%E6%8A%A5%E5%91%8A.docx";

                using var client = new HttpClient();
                using var followed = await client.GetAsync($"http://127.0.0.1:{port}/shortcut/pull?key={pullKey}").ConfigureAwait(false);
                var downloaded = await followed.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                var disposition = followed.Content.Headers.TryGetValues("Content-Disposition", out var dispVals)
                    ? string.Join(";", dispVals)
                    : string.Empty;

                return wrongKey.StatusCode == 403
                    && missingKey.StatusCode == 403
                    && redirect.StatusCode == 302
                    && redirect.Header("Location") == expectedLocation
                    && followed.StatusCode == HttpStatusCode.OK
                    && downloaded.SequenceEqual(docBytes)
                    && disposition.Contains("%E6%8A%A5%E5%91%8A.docx", StringComparison.Ordinal);
            },
            logger: singleLogger,
            shortcutPullEnabled: true,
            shortcutPullKey: pullKey).ConfigureAwait(false);

        var logs = string.Join('\n', singleLogger.Events.Select(WinAirReceiver.Diagnostics.JsonLineLogFormatter.Format));

        // 3. Empty file list returns 404.
        var emptyResp = await WithServerAsync(
            emptyProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port => await SendAsync(port, "GET", $"/shortcut/pull?key={pullKey}", [], []).ConfigureAwait(false),
            shortcutPullEnabled: true,
            shortcutPullKey: pullKey).ConfigureAwait(false);

        // 4. Multiple files redirect to /bundle.zip and follow to valid zip archive.
        var multiOk = await WithServerAsync(
            multiProvider,
            new TestMultipartHandler(),
            fileUploadEnabled: false,
            async port =>
            {
                var redirect = await SendAsync(port, "GET", $"/shortcut/pull?key={pullKey}", [], []).ConfigureAwait(false);
                using var client = new HttpClient();
                using var zipResponse = await client.GetAsync($"http://127.0.0.1:{port}/shortcut/pull?key={pullKey}").ConfigureAwait(false);
                var zipBytes = await zipResponse.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                await using var ms = new MemoryStream(zipBytes);
                using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
                return redirect.StatusCode == 302
                    && redirect.Header("Location") == $"/x/{Token}/bundle.zip"
                    && zipResponse.StatusCode == HttpStatusCode.OK
                    && archive.Entries.Count == 2;
            },
            shortcutPullEnabled: true,
            shortcutPullKey: pullKey).ConfigureAwait(false);

        return sanitizedRoute == "/shortcut/pull"
            && disabled.StatusCode == 403
            && singleOk
            && emptyResp.StatusCode == 404
            && multiOk
            && !logs.Contains(pullKey, StringComparison.Ordinal)
            && !logs.Contains(Token, StringComparison.Ordinal);
    }

    private static async Task<WireResponse> SendWithNewServerAsync(
        IFileExchangeProvider provider,
        IUploadHandler handler,
        bool fileUploadEnabled,
        string method,
        string target,
        IReadOnlyList<(string Name, string Value)> headers,
        byte[] body,
        long maxUploadBytes = HttpServer.DefaultMaxUploadBytes)
    {
        return await WithServerAsync(provider, handler, fileUploadEnabled, port => SendAsync(port, method, target, headers, body), maxUploadBytes: maxUploadBytes).ConfigureAwait(false);
    }

    private static async Task<T> WithServerAsync<T>(
        IFileExchangeProvider provider,
        IUploadHandler handler,
        bool fileUploadEnabled,
        Func<int, Task<T>> action,
        TestStructuredLogger? logger = null,
        long maxUploadBytes = HttpServer.DefaultMaxUploadBytes,
        bool shortcutPullEnabled = false,
        string? shortcutPullKey = null)
    {
        var port = GetFreeTcpPort();
        logger ??= new TestStructuredLogger();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            handler,
            fileUploadEnabled,
            maxUploadBytes: maxUploadBytes,
            statusPageEnabled: false,
            fileExchangeProvider: provider,
            shortcutPullEnabled: shortcutPullEnabled,
            shortcutPullKey: shortcutPullKey);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            return await action(port).ConfigureAwait(false);
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await serverTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
        }
    }

    private static async Task<WireResponse> SendAsync(
        int port,
        string method,
        string target,
        IReadOnlyList<(string Name, string Value)> headers,
        byte[] body)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        await using var stream = client.GetStream();
        var request = new StringBuilder()
            .Append(method)
            .Append(' ')
            .Append(target)
            .Append(" HTTP/1.1\r\nHost: 127.0.0.1\r\n");
        foreach (var (name, value) in headers)
        {
            request.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        request.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request.ToString())).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body).ConfigureAwait(false);
        }

        await stream.FlushAsync().ConfigureAwait(false);
        using var response = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            response.Write(buffer, 0, read);
        }

        return WireResponse.Parse(response.ToArray());
    }

    private static string MultipartBody(string boundary, string part)
    {
        return $"--{boundary}\r\n{part}\r\n--{boundary}--\r\n";
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitForPortAsync(int port, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("The W4 HTTP test server did not start listening.");
    }

    private sealed class TestFileExchangeProvider(bool allowUploads) : IFileExchangeProvider
    {
        public FileExchangeSnapshot? Snapshot { get; set; } = new(
            "session",
            DateTimeOffset.UtcNow.AddMinutes(5),
            allowUploads,
            [new SharedFileSnapshot(FileId, "photo.txt", 5, DateTimeOffset.UnixEpoch)]);

        public int RedeemCount { get; private set; }

        private readonly JoinCodeRateLimiter joinCodeRateLimiter = new();

        public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now)
        {
            return Snapshot is not null && string.Equals(token, Token, StringComparison.Ordinal)
                ? Snapshot
                : null;
        }

        public FileExchangeMessageResult SubmitMessage(string token, string text, DateTimeOffset now)
        {
            var current = TryGetSnapshot(token, now);
            if (current is null)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.NotFound);
            }

            if (!current.AllowUploads)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.Forbidden);
            }

            var message = new SharedMessageSnapshot(
                new string('m', FileExchangeSecrets.FileIdLength),
                SharedMessageSender.Remote,
                text,
                now.ToUniversalTime());
            Snapshot = current with { Messages = current.Messages.Append(message).ToArray() };
            return FileExchangeMessageResult.Success(message);
        }

        public ValueTask<FileExchangeOpenResult> OpenReadAsync(string token, string fileId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound));
        }

        public JoinCodeRedemptionResult RedeemJoinCode(string code, string? remoteIp, DateTimeOffset now)
        {
            RedeemCount++;
            if (!joinCodeRateLimiter.TryConsume(remoteIp, now))
            {
                return JoinCodeRedemptionResult.RateLimited();
            }

            return Snapshot is not null
                && now < Snapshot.ExpiresAt
                && FileExchangeSecrets.AreJoinCodesEqual(code, Code)
                ? JoinCodeRedemptionResult.Success(Token)
                : JoinCodeRedemptionResult.Rejected();
        }
    }

    private sealed class BundleTestExchangeProvider : IFileExchangeProvider
    {
        private readonly Dictionary<string, (SharedFileSnapshot Snap, byte[] Bytes)> fileMap;
        private readonly FileExchangeSnapshot snapshot;
        private int activeLeases;
        private int maxConcurrentLeases;

        public BundleTestExchangeProvider((string Id, string Name, byte[] Data)[] items)
        {
            var timestamp = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
            var snapshots = new List<SharedFileSnapshot>(items.Length);
            fileMap = new Dictionary<string, (SharedFileSnapshot, byte[])>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var snap = new SharedFileSnapshot(item.Id, item.Name, item.Data.Length, timestamp);
                snapshots.Add(snap);
                fileMap[item.Id] = (snap, item.Data);
            }

            snapshot = new FileExchangeSnapshot("bundle-session", DateTimeOffset.UtcNow.AddMinutes(5), false, snapshots);
        }

        public int ActiveLeases => Volatile.Read(ref activeLeases);

        public int MaxConcurrentLeases => Volatile.Read(ref maxConcurrentLeases);

        public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now) =>
            string.Equals(token, Token, StringComparison.Ordinal) ? snapshot : null;

        public ValueTask<FileExchangeOpenResult> OpenReadAsync(string token, string fileId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (!string.Equals(token, Token, StringComparison.Ordinal)
                || !fileMap.TryGetValue(fileId, out var entry))
            {
                return ValueTask.FromResult(FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound));
            }

            var current = Interlocked.Increment(ref activeLeases);
            UpdateMax(ref maxConcurrentLeases, current);
            var lease = new SharedFileReadLease(
                new MemoryStream(entry.Bytes, writable: false),
                entry.Snap.Length,
                entry.Snap.DisplayName,
                entry.Snap.LastWriteTimeUtc,
                () =>
                {
                    Interlocked.Decrement(ref activeLeases);
                    return ValueTask.CompletedTask;
                });
            return ValueTask.FromResult(FileExchangeOpenResult.Success(lease));
        }

        public JoinCodeRedemptionResult RedeemJoinCode(string code, string? remoteIp, DateTimeOffset now) =>
            JoinCodeRedemptionResult.Rejected();

        private static void UpdateMax(ref int target, int value)
        {
            int observed;
            do
            {
                observed = Volatile.Read(ref target);
                if (value <= observed)
                {
                    return;
                }
            }
            while (Interlocked.CompareExchange(ref target, value, observed) != observed);
        }
    }

    private sealed class ShortcutPullTestProvider((string Id, string Name, byte[] Data)[] items) : IFileExchangeProvider
    {
        private readonly BundleTestExchangeProvider inner = new(items);

        public string? TryGetActiveDirectToken(DateTimeOffset now) => Token;

        public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now) => inner.TryGetSnapshot(token, now);

        public ValueTask<FileExchangeOpenResult> OpenReadAsync(string token, string fileId, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.OpenReadAsync(token, fileId, now, cancellationToken);

        public JoinCodeRedemptionResult RedeemJoinCode(string code, string? remoteIp, DateTimeOffset now) =>
            inner.RedeemJoinCode(code, remoteIp, now);
    }

    private sealed class TestMultipartHandler : IUploadHandler, IMultipartUploadHandler
    {
        public int MultipartCalls { get; private set; }

        public byte[] LastBody { get; private set; } = [];

        public Task<UploadOutcome> HandleUploadAsync(UploadRequest request, Stream content, CancellationToken cancellationToken)
        {
            return StoreRawAsync(request, content, cancellationToken);
        }

        private static async Task<UploadOutcome> StoreRawAsync(UploadRequest request, Stream content, CancellationToken cancellationToken)
        {
            await content.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
            return UploadOutcome.Stored(request.SuggestedFileName, request.DeclaredLength);
        }

        public async Task<UploadOutcome> HandleMultipartUploadAsync(
            MultipartUploadRequest request,
            MultipartUploadContentReader contentReader,
            CancellationToken cancellationToken)
        {
            MultipartCalls++;
            await using var target = new MemoryStream();
            var result = await contentReader(target, cancellationToken).ConfigureAwait(false);
            LastBody = target.ToArray();
            return UploadOutcome.Stored(result.File.SuggestedFileName, result.File.BytesWritten);
        }
    }

    private sealed class WireResponse
    {
        private WireResponse(int statusCode, Dictionary<string, string> headers, byte[] body)
        {
            StatusCode = statusCode;
            Headers = headers;
            Body = body;
        }

        public int StatusCode { get; }

        public Dictionary<string, string> Headers { get; }

        public byte[] Body { get; }

        public string BodyText => Encoding.UTF8.GetString(Body);

        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public static WireResponse Parse(byte[] bytes)
        {
            var separator = FindHeaderEnd(bytes);
            var headerText = Encoding.ASCII.GetString(bytes, 0, separator);
            var lines = headerText.Split("\r\n", StringSplitOptions.None);
            var status = int.Parse(lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0)
                {
                    headers[line[..colon]] = line[(colon + 1)..].Trim();
                }
            }

            return new WireResponse(status, headers, bytes[(separator + 4)..]);
        }

        private static int FindHeaderEnd(byte[] bytes)
        {
            for (var index = 0; index <= bytes.Length - 4; index++)
            {
                if (bytes[index] == '\r' && bytes[index + 1] == '\n' && bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
                {
                    return index;
                }
            }

            throw new InvalidOperationException("HTTP response headers were incomplete.");
        }
    }
}
