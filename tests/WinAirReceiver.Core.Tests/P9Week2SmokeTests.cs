// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using System.Text;
using WinAirReceiver.Http;

namespace WinAirReceiver.Core.Tests;

public static class P9Week2SmokeTests
{
    private const string Token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
    private const string FileId = "AAECAwQFBgcICQoL";

    public static bool RangeNoHeaderReturnsFull()
    {
        var result = HttpByteRangeParser.Parse(null, 100);
        return result.Kind == HttpByteRangeKind.Full
            && result.Start == 0
            && result.End == 99
            && result.Length == 100;
    }

    public static bool RangePrefixReturnsRequestedSlice()
    {
        var result = HttpByteRangeParser.Parse("bytes=0-99", 1000);
        return IsRange(result, 0, 99, 100);
    }

    public static bool RangeOpenEndedReturnsToEnd()
    {
        var result = HttpByteRangeParser.Parse("bytes=100-", 256);
        return IsRange(result, 100, 255, 156);
    }

    public static bool RangeSuffixReturnsFinalBytes()
    {
        var result = HttpByteRangeParser.Parse("bytes=-500", 1000);
        return IsRange(result, 500, 999, 500);
    }

    public static bool RangeSuffixLargerThanFileReturnsFullSlice()
    {
        var result = HttpByteRangeParser.Parse("bytes=-500", 100);
        return IsRange(result, 0, 99, 100);
    }

    public static bool RangeExplicitEndIsClamped()
    {
        var result = HttpByteRangeParser.Parse("bytes=50-9999", 100);
        return IsRange(result, 50, 99, 50);
    }

    public static bool RangeStartAtOrPastEndIsUnsatisfiable()
    {
        return HttpByteRangeParser.Parse("bytes=100-100", 100).Kind == HttpByteRangeKind.Unsatisfiable
            && HttpByteRangeParser.Parse("bytes=101-", 100).Kind == HttpByteRangeKind.Unsatisfiable;
    }

    public static bool RangeBackwardsAndZeroSuffixAreUnsatisfiable()
    {
        return HttpByteRangeParser.Parse("bytes=90-10", 100).Kind == HttpByteRangeKind.Unsatisfiable
            && HttpByteRangeParser.Parse("bytes=-0", 100).Kind == HttpByteRangeKind.Unsatisfiable;
    }

    public static bool RangeMalformedNumbersAreUnsatisfiable()
    {
        var values = new[]
        {
            "bytes=",
            "bytes=-",
            "bytes=+-1",
            "bytes=1-+2",
            "bytes=1.5-2",
            "bytes=abc-2",
            "bytes=1- 2",
            "Bytes=1-2"
        };
        return values.All(value => HttpByteRangeParser.Parse(value, 100).Kind == HttpByteRangeKind.Unsatisfiable);
    }

    public static bool RangeMultipleValuesAreUnsatisfiable()
    {
        return HttpByteRangeParser.Parse("bytes=0-1,2-3", 100).Kind == HttpByteRangeKind.Unsatisfiable;
    }

    public static bool RangeLongOverflowIsUnsatisfiable()
    {
        return HttpByteRangeParser.Parse("bytes=9223372036854775808-", long.MaxValue).Kind == HttpByteRangeKind.Unsatisfiable
            && HttpByteRangeParser.Parse("bytes=-9223372036854775808", long.MaxValue).Kind == HttpByteRangeKind.Unsatisfiable;
    }

    public static bool RangeZeroLengthIgnoresHeader()
    {
        var result = HttpByteRangeParser.Parse("bytes=bad", 0);
        return result.Kind == HttpByteRangeKind.Full
            && result.Start == 0
            && result.End == -1
            && result.Length == 0;
    }

    public static bool FormatsAsciiContentDisposition()
    {
        var value = ContentDispositionFormatter.Format("report.txt");
        return value == "attachment; filename=\"report.txt\"; filename*=UTF-8''report.txt";
    }

    public static bool FormatsUnicodeContentDisposition()
    {
        var value = ContentDispositionFormatter.Format("你好😀.txt");
        return value.Contains("filename=\"___.txt\"", StringComparison.Ordinal)
            && value.Contains("filename*=UTF-8''%E4%BD%A0%E5%A5%BD%F0%9F%98%80.txt", StringComparison.Ordinal)
            && !value.Contains('+', StringComparison.Ordinal);
    }

    public static bool FormatsHostileContentDispositionSafely()
    {
        var value = ContentDispositionFormatter.Format("..\\a\"b/c?.txt ");
        return !value.Contains('\r')
            && !value.Contains('\n')
            && value.Contains("filename=\"c_.txt\"", StringComparison.Ordinal)
            && value.Contains("filename*=UTF-8''c_.txt", StringComparison.Ordinal);
    }

    public static bool FormatsEmptyAndControlNamesDeterministically()
    {
        var empty = ContentDispositionFormatter.Format(string.Empty);
        var controls = ContentDispositionFormatter.Format("\r\n\0\t");
        return empty == "attachment; filename=\"download\"; filename*=UTF-8''download"
            && controls == empty;
    }

    public static async Task<bool> RejectsResponseHeaderInjectionBeforeWritingAsync()
    {
        var invalidValue = HttpResponse.Text(200, "OK", "body", new Dictionary<string, string>
        {
            ["X-Test"] = "ok\r\nInjected: yes"
        });
        await using var destination = new MemoryStream();
        try
        {
            await HttpServer.WriteResponseAsync(destination, invalidValue, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (InvalidOperationException)
        {
            if (destination.Length != 0)
            {
                return false;
            }
        }

        var invalidName = HttpResponse.Text(200, "OK", "body", new Dictionary<string, string>
        {
            ["Bad Name"] = "value"
        });
        try
        {
            await HttpServer.WriteResponseAsync(destination, invalidName, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (InvalidOperationException)
        {
            return destination.Length == 0;
        }
    }

    public static async Task<bool> StreamsBoundarySizedSlicesExactlyAsync()
    {
        foreach (var length in new[] { 0, 1, 127 * 1024, 128 * 1024, 128 * 1024 + 1 })
        {
            var source = new PatternReadStream(length);
            var releaseCount = 0;
            var lease = CreateLease(source, length, () => releaseCount++);
            await using var body = new FileSliceResponseBody(lease, 0, length);
            await using var destination = new MemoryStream();
            await body.WriteToAsync(destination, CancellationToken.None).ConfigureAwait(false);
            var expected = PatternBytes(length);
            if (!destination.ToArray().SequenceEqual(expected)
                || source.MaximumReadRequest > FileSliceResponseBody.CopyBufferSize
                || releaseCount != 1)
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<bool> StreamsNonzeroRangeWithOneSeekAsync()
    {
        const long start = 37;
        const long length = 128 * 1024 + 17;
        var source = new PatternReadStream(200_000);
        var lease = CreateLease(source, source.Length, () => { });
        await using var body = new FileSliceResponseBody(lease, start, length);
        await using var destination = new MemoryStream();
        await body.WriteToAsync(destination, CancellationToken.None).ConfigureAwait(false);
        var expected = PatternBytes(source.Length).Skip((int)start).Take((int)length).ToArray();
        return source.SeekCount == 1 && destination.ToArray().SequenceEqual(expected);
    }

    public static async Task<bool> StreamsVirtualLargeSourceWithBoundedCancellationAsync()
    {
        var source = new PatternReadStream((long)int.MaxValue + 100_000);
        var releaseCount = 0;
        var lease = CreateLease(source, source.Length, () => releaseCount++);
        await using var body = new FileSliceResponseBody(lease, 0, source.Length);
        using var cancellation = new CancellationTokenSource();
        await using var destination = new CancellingWriteStream(cancellation, cancelAfterWrites: 2);
        try
        {
            await body.WriteToAsync(destination, cancellation.Token).ConfigureAwait(false);
            return false;
        }
        catch (OperationCanceledException)
        {
            return source.MaximumReadRequest <= FileSliceResponseBody.CopyBufferSize
                && destination.MaximumWriteRequest <= FileSliceResponseBody.CopyBufferSize
                && releaseCount == 1;
        }
    }

    public static async Task<bool> ReleasesLeaseAfterEarlyEndOfStreamAsync()
    {
        var releaseCount = 0;
        var lease = CreateLease(new MemoryStream([1, 2, 3]), 5, () => releaseCount++);
        await using var body = new FileSliceResponseBody(lease, 0, 5);
        await using var destination = new MemoryStream();
        try
        {
            await body.WriteToAsync(destination, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (EndOfStreamException)
        {
            await body.DisposeAsync().ConfigureAwait(false);
            return releaseCount == 1;
        }
    }

    public static async Task<bool> ReleasesLeaseAfterDestinationFailureAsync()
    {
        var releaseCount = 0;
        var lease = CreateLease(new MemoryStream([1, 2, 3]), 3, () => releaseCount++);
        await using var body = new FileSliceResponseBody(lease, 0, 3);
        await using var destination = new ThrowingWriteStream();
        try
        {
            await body.WriteToAsync(destination, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (IOException)
        {
            await body.DisposeAsync().ConfigureAwait(false);
            return releaseCount == 1;
        }
    }

    public static async Task<bool> DisposesStreamingResponseExactlyOnceAsync()
    {
        var releaseCount = 0;
        var lease = CreateLease(new MemoryStream([1]), 1, () => releaseCount++);
        var response = HttpResponse.Stream(200, "OK", null, lease, 0, 1);
        await response.DisposeAsync().ConfigureAwait(false);
        await response.DisposeAsync().ConfigureAwait(false);
        return releaseCount == 1;
    }

    public static async Task<bool> DownloadsFullFileWithSafeHeadersAsync()
    {
        var data = PatternBytes(513);
        var provider = new FakeFileExchangeProvider(data, "photo.txt");
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/different-name.bin", []).ConfigureAwait(false);
            return response.StatusCode == 200
                && response.Body.SequenceEqual(data)
                && response.Header("Content-Length") == data.Length.ToString()
                && response.Header("Content-Type") == "application/octet-stream"
                && response.Header("Accept-Ranges") == "bytes"
                && response.Header("Content-Disposition")?.Contains("photo.txt", StringComparison.Ordinal) == true
                && response.Header("Last-Modified") == "Thu, 01 Jan 1970 00:00:00 GMT"
                && response.Header("Cache-Control") == "no-store"
                && response.Header("Referrer-Policy") == "no-referrer"
                && response.Header("X-Content-Type-Options") == "nosniff"
                && response.Header("X-Frame-Options") == "DENY"
                && provider.OpenCount == 1
                && provider.ReleaseCount == 1;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> DownloadsPrefixOpenAndSuffixRangesAsync()
    {
        var data = PatternBytes(1000);
        var provider = new FakeFileExchangeProvider(data, "range.bin");
        return await WithServerAsync(provider, async port =>
        {
            var prefix = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/ignored", [("Range", "bytes=10-19")]).ConfigureAwait(false);
            var open = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/ignored", [("Range", "bytes=990-")]).ConfigureAwait(false);
            var suffix = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/ignored", [("Range", "bytes=-17")]).ConfigureAwait(false);
            return prefix.StatusCode == 206
                && prefix.Body.SequenceEqual(data[10..20])
                && prefix.Header("Content-Length") == "10"
                && prefix.Header("Content-Range") == "bytes 10-19/1000"
                && prefix.Header("Content-Disposition") is not null
                && open.StatusCode == 206
                && open.Body.SequenceEqual(data[990..])
                && open.Header("Content-Range") == "bytes 990-999/1000"
                && suffix.StatusCode == 206
                && suffix.Body.SequenceEqual(data[^17..])
                && suffix.Header("Content-Range") == "bytes 983-999/1000";
        }).ConfigureAwait(false);
    }

    public static async Task<bool> FourActiveDownloadsUseCapAndRecoverAsync()
    {
        var data = PatternBytes(64);
        var provider = new FakeFileExchangeProvider(data, "busy.bin")
        {
            MaxActiveDownloads = 4
        };
        provider.StreamFactory = () => new GatedReadStream(data, provider.HeldReadGate.Task);
        return await WithServerAsync(provider, async port =>
        {
            var activeRequests = Enumerable.Range(0, 4)
                .Select(_ => SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/busy.bin", []))
                .ToArray();
            for (var attempt = 0; attempt < 100 && provider.ActiveLeaseCount < 4; attempt++)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }

            var fifth = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/busy.bin", []).ConfigureAwait(false);
            provider.ReleaseHeldReads();
            var completed = await Task.WhenAll(activeRequests).ConfigureAwait(false);
            var retry = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/busy.bin", []).ConfigureAwait(false);
            return provider.ActiveLeaseCount == 0
                && completed.All(response => response.StatusCode == 200)
                && fifth.StatusCode == 429
                && fifth.Header("Retry-After") == "2"
                && retry.StatusCode == 200
                && provider.ReleaseCount == 5;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> HeadMatchesGetAndHasNoBodyAsync()
    {
        var data = PatternBytes(257);
        var provider = new FakeFileExchangeProvider(data, "head.bin");
        return await WithServerAsync(provider, async port =>
        {
            var fullGet = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/head.bin", []).ConfigureAwait(false);
            var fullHead = await SendAsync(port, "HEAD", $"/x/{Token}/files/{FileId}/head.bin", []).ConfigureAwait(false);
            var get = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/head.bin", [("Range", "bytes=2-9")]).ConfigureAwait(false);
            var head = await SendAsync(port, "HEAD", $"/x/{Token}/files/{FileId}/head.bin", [("Range", "bytes=2-9")]).ConfigureAwait(false);
            return fullGet.StatusCode == 200
                && fullHead.StatusCode == fullGet.StatusCode
                && fullHead.Body.Length == 0
                && fullHead.Headers.SequenceEqual(fullGet.Headers)
                && get.StatusCode == 206
                && head.StatusCode == get.StatusCode
                && head.Body.Length == 0
                && head.Headers.SequenceEqual(get.Headers)
                && head.Header("Content-Length") == "8"
                && provider.ReleaseCount == 4;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> FailedTransferDoesNotKillListenerAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(8), "failure.bin")
        {
            StreamFactory = static () => new ThrowingReadStream()
        };
        var logger = new TestStructuredLogger();
        return await WithServerAsync(provider, logger, async port =>
        {
            var failed = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/failure.bin", []).ConfigureAwait(false);
            var next = await SendAsync(port, "GET", $"/x/{Token}/", []).ConfigureAwait(false);
            return failed.StatusCode == 200
                && failed.Body.Length == 0
                && next.StatusCode == 200
                && provider.ReleaseCount == 1
                && logger.Events.Any(item => item.Event == "http_response_write_failed");
        }).ConfigureAwait(false);
    }

    public static async Task<bool> PresentationNameDoesNotAuthorizeAnotherFileAsync()
    {
        var data = Encoding.UTF8.GetBytes("authoritative file");
        var provider = new FakeFileExchangeProvider(data, "real.txt");
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/other-name.txt", []).ConfigureAwait(false);
            return response.StatusCode == 200
                && response.Body.SequenceEqual(data)
                && provider.OpenCount == 1;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> RejectsMalformedRangeBeforeProviderOpenAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(100), "range.bin");
        return await WithServerAsync(provider, async port =>
        {
            var malformed = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/range.bin", [("Range", "bytes=1-2,3-4")]).ConfigureAwait(false);
            var duplicate = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/range.bin",
                [("Range", "bytes=1-2"), ("Range", "bytes=3-4")]).ConfigureAwait(false);
            var unsatisfiable = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/range.bin",
                [("Range", "bytes=100-")]).ConfigureAwait(false);
            return malformed.StatusCode == 416
                && malformed.Header("Content-Range") == "bytes */100"
                && duplicate.StatusCode == 416
                && unsatisfiable.StatusCode == 416
                && provider.OpenCount == 0;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> ZeroLengthRangeReturnsNormalEmptyResponseAsync()
    {
        var provider = new FakeFileExchangeProvider([], "empty.bin");
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/empty.bin", [("Range", "bytes=bad")]).ConfigureAwait(false);
            return response.StatusCode == 200
                && response.Body.Length == 0
                && response.Header("Content-Length") == "0"
                && response.Header("Content-Range") is null
                && provider.OpenCount == 1
                && provider.ReleaseCount == 1;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> UnknownFileIdReturnsGenericNotFoundAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(2), "data.bin");
        const string unknownId = "AAECAwQFBgcICQoM";
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/files/{unknownId}/data.bin", []).ConfigureAwait(false);
            return response.StatusCode == 404
                && response.Body.SequenceEqual(Encoding.UTF8.GetBytes("Not found."))
                && provider.OpenCount == 0;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> MapsDownloadProviderOutcomesAsync()
    {
        var changed = await DownloadOutcomeAsync(FileExchangeOpenStatus.Changed, 410).ConfigureAwait(false);
        var unavailable = await DownloadOutcomeAsync(FileExchangeOpenStatus.Unavailable, 503).ConfigureAwait(false);
        var limited = await DownloadOutcomeAsync(FileExchangeOpenStatus.TooManyDownloads, 429).ConfigureAwait(false);
        return changed && unavailable && limited;
    }

    public static async Task<bool> RendersSafeExchangePageAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(3), "<script>alert(1)</script>.txt");
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/", []).ConfigureAwait(false);
            var html = Encoding.UTF8.GetString(response.Body);
            return response.StatusCode == 200
                && html.Contains("File exchange", StringComparison.Ordinal)
                && html.Contains("No files", StringComparison.Ordinal) == false
                && !html.Contains("<script>alert", StringComparison.OrdinalIgnoreCase)
                && html.Contains("Content-Security-Policy", StringComparison.Ordinal) == false
                && response.Header("Cache-Control") == "no-store"
                && response.Header("Referrer-Policy") == "no-referrer"
                && response.Header("X-Content-Type-Options") == "nosniff"
                && response.Header("X-Frame-Options") == "DENY"
                && response.Header("Content-Security-Policy")?.Contains("default-src 'none'", StringComparison.Ordinal) == true;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> InvalidAndExpiredTokensShareNotFoundResponseAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(2), "data.bin")
        {
            Snapshot = null
        };
        return await WithServerAsync(provider, async port =>
        {
            var validButExpired = await SendAsync(port, "GET", $"/x/{Token}/", []).ConfigureAwait(false);
            var invalid = await SendAsync(port, "GET", "/x/invalid-token/", []).ConfigureAwait(false);
            return validButExpired.StatusCode == 404
                && invalid.StatusCode == 404
                && validButExpired.Body.SequenceEqual(invalid.Body)
                && provider.OpenCount == 0;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> UnsupportedMethodsReturnExactAllowAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(2), "data.bin");
        return await WithServerAsync(provider, async port =>
        {
            var page = await SendAsync(port, "POST", $"/x/{Token}/", []).ConfigureAwait(false);
            var file = await SendAsync(port, "POST", $"/x/{Token}/files/{FileId}/data.bin", []).ConfigureAwait(false);
            return page.StatusCode == 405
                && page.Header("Allow") == "GET"
                && file.StatusCode == 405
                && file.Header("Allow") == "GET, HEAD"
                && provider.OpenCount == 0;
        }).ConfigureAwait(false);
    }

    public static async Task<bool> ExchangeFailureLogsUseSanitizedRouteAsync()
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(10), "data.bin")
        {
            Snapshot = new FileExchangeSnapshot(
                "session",
                DateTimeOffset.UtcNow.AddMinutes(5),
                false,
                [new SharedFileSnapshot(FileId, "data.bin", -1, DateTimeOffset.UnixEpoch)])
        };
        var logger = new TestStructuredLogger();
        return await WithServerAsync(provider, logger, async port =>
        {
            var response = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/known.txt?secret=not-for-logs",
                []).ConfigureAwait(false);
            var events = logger.Events;
            var formatted = string.Join('\n', events.Select(WinAirReceiver.Diagnostics.JsonLineLogFormatter.Format));
            return response.StatusCode == 500
                && events.Any(item => item.Event == "http_request_failed"
                    && Equals(item.Details.GetValueOrDefault("path"), "/x/{token}/files/{fileId}"))
                && events.Any(item => item.Event == "http_response"
                    && Equals(item.Details.GetValueOrDefault("path"), "/x/{token}/files/{fileId}"))
                && events.Any(item => item.Event == "http_request"
                    && Equals(item.Details.GetValueOrDefault("path"), "/x/{token}/files/{fileId}"))
                && !formatted.Contains(Token, StringComparison.Ordinal)
                && !formatted.Contains(FileId, StringComparison.Ordinal)
                && !formatted.Contains("not-for-logs", StringComparison.Ordinal);
        }).ConfigureAwait(false);
    }

    private static bool IsRange(HttpByteRangeResult result, long start, long end, long length)
    {
        return result.Kind == HttpByteRangeKind.Partial
            && result.Start == start
            && result.End == end
            && result.Length == length;
    }

    private static byte[] PatternBytes(long length)
    {
        if (length > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var result = new byte[(int)length];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = (byte)index;
        }

        return result;
    }

    private static SharedFileReadLease CreateLease(Stream stream, long length, Action release)
    {
        return new SharedFileReadLease(
            stream,
            length,
            "data.bin",
            DateTimeOffset.UnixEpoch,
            () =>
            {
                release();
                return ValueTask.CompletedTask;
            });
    }

    private static async Task<bool> DownloadOutcomeAsync(FileExchangeOpenStatus status, int expectedStatus)
    {
        var provider = new FakeFileExchangeProvider(PatternBytes(3), "data.bin")
        {
            OpenStatus = status
        };
        return await WithServerAsync(provider, async port =>
        {
            var response = await SendAsync(port, "GET", $"/x/{Token}/files/{FileId}/data.bin", []).ConfigureAwait(false);
            return response.StatusCode == expectedStatus
                && (status != FileExchangeOpenStatus.TooManyDownloads || response.Header("Retry-After") == "2")
                && provider.ReleaseCount == 0;
        }).ConfigureAwait(false);
    }

    private static async Task<bool> WithServerAsync(
        FakeFileExchangeProvider provider,
        Func<int, Task<bool>> action)
    {
        return await WithServerAsync(provider, new TestStructuredLogger(), action).ConfigureAwait(false);
    }

    private static async Task<bool> WithServerAsync(
        FakeFileExchangeProvider provider,
        TestStructuredLogger logger,
        Func<int, Task<bool>> action)
    {
        var port = GetFreeTcpPort();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            new NoopUploadHandler(),
            fileUploadEnabled: false,
            fileExchangeProvider: provider);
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
        IReadOnlyList<(string Name, string Value)> headers)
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
        var requestBytes = Encoding.ASCII.GetBytes(request.ToString());
        await stream.WriteAsync(requestBytes).ConfigureAwait(false);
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

        throw new TimeoutException("The W2 HTTP test server did not start listening.");
    }

    private sealed class FakeFileExchangeProvider(byte[] data, string displayName) : IFileExchangeProvider
    {
        public FileExchangeSnapshot? Snapshot { get; set; } = new(
            "session",
            DateTimeOffset.UtcNow.AddMinutes(5),
            false,
            [new SharedFileSnapshot(FileId, displayName, data.Length, DateTimeOffset.UnixEpoch)]);

        public FileExchangeOpenStatus OpenStatus { get; set; } = FileExchangeOpenStatus.Success;

        public Func<Stream>? StreamFactory { get; set; }

        public int? MaxActiveDownloads { get; set; }

        public TaskCompletionSource<bool> HeldReadGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int OpenCount => Volatile.Read(ref openCount);

        public int ReleaseCount => Volatile.Read(ref releaseCount);

        public int ActiveLeaseCount
        {
            get
            {
                lock (leaseGate)
                {
                    return activeLeaseCount;
                }
            }
        }

        private readonly object leaseGate = new();
        private int activeLeaseCount;
        private int openCount;
        private int releaseCount;

        public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now)
        {
            return string.Equals(token, Token, StringComparison.Ordinal) ? Snapshot : null;
        }

        public ValueTask<FileExchangeOpenResult> OpenReadAsync(
            string token,
            string fileId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref openCount);
            if (!string.Equals(token, Token, StringComparison.Ordinal)
                || !string.Equals(fileId, FileId, StringComparison.Ordinal)
                || Snapshot is null)
            {
                return ValueTask.FromResult(FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound));
            }

            if (OpenStatus != FileExchangeOpenStatus.Success)
            {
                return ValueTask.FromResult(FileExchangeOpenResult.Failure(OpenStatus));
            }

            lock (leaseGate)
            {
                if (MaxActiveDownloads is int maximum && activeLeaseCount >= maximum)
                {
                    return ValueTask.FromResult(FileExchangeOpenResult.Failure(FileExchangeOpenStatus.TooManyDownloads));
                }

                activeLeaseCount++;
            }

            var metadata = Snapshot.Files.Single(file => file.FileId == FileId);
            var stream = StreamFactory?.Invoke() ?? new MemoryStream(data.ToArray());
            var lease = new SharedFileReadLease(
                stream,
                metadata.Length,
                metadata.DisplayName,
                metadata.LastWriteTimeUtc,
                () =>
                {
                    Interlocked.Increment(ref releaseCount);
                    lock (leaseGate)
                    {
                        activeLeaseCount--;
                    }

                    return ValueTask.CompletedTask;
                });
            return ValueTask.FromResult(FileExchangeOpenResult.Success(lease));
        }

        public JoinCodeRedemptionResult RedeemJoinCode(string code, string? remoteIp, DateTimeOffset now)
        {
            return JoinCodeRedemptionResult.Rejected();
        }

        public void ReleaseHeldReads()
        {
            HeldReadGate.TrySetResult(true);
        }
    }

    private sealed class NoopUploadHandler : IUploadHandler
    {
        public Task<UploadOutcome> HandleUploadAsync(UploadRequest request, Stream content, CancellationToken cancellationToken)
        {
            return Task.FromResult(UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Uploads are not part of this test."));
        }
    }

    private sealed class PatternReadStream(long length) : Stream
    {
        private long position;

        public int MaximumReadRequest { get; private set; }

        public int SeekCount { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (position >= length || buffer.Length == 0)
            {
                return ValueTask.FromResult(0);
            }

            var count = (int)Math.Min(buffer.Length, length - position);
            MaximumReadRequest = Math.Max(MaximumReadRequest, count);
            for (var index = 0; index < count; index++)
            {
                buffer.Span[index] = (byte)(position + index);
            }

            position += count;
            return ValueTask.FromResult(count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var next = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(position + offset),
                SeekOrigin.End => checked(length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (next < 0 || next > length)
            {
                throw new IOException("Invalid virtual stream position.");
            }

            position = next;
            SeekCount++;
            return position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CancellingWriteStream(CancellationTokenSource cancellation, int cancelAfterWrites) : Stream
    {
        private int writes;

        public int MaximumWriteRequest { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => 0;

        public override long Position { get; set; }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override void Write(byte[] buffer, int offset, int count) => Record(count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Record(buffer.Length);
            return ValueTask.CompletedTask;
        }

        private void Record(int count)
        {
            MaximumWriteRequest = Math.Max(MaximumWriteRequest, count);
            if (++writes >= cancelAfterWrites)
            {
                cancellation.Cancel();
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class ThrowingWriteStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => 0;

        public override long Position { get; set; }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("synthetic destination failure");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            throw new IOException("synthetic destination failure");
        }
    }

    private sealed class ThrowingReadStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 0;

        public override long Position { get; set; }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("synthetic source failure");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            throw new IOException("synthetic source failure");
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class GatedReadStream(byte[] data, Task gate) : Stream
    {
        private int offset;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position
        {
            get => offset;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public async override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (offset >= data.Length || buffer.Length == 0)
            {
                return 0;
            }

            var count = Math.Min(buffer.Length, data.Length - offset);
            data.AsMemory(offset, count).CopyTo(buffer);
            offset += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed record WireResponse(int StatusCode, IReadOnlyDictionary<string, string> Headers, byte[] Body)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public static WireResponse Parse(byte[] bytes)
        {
            var separator = FindHeaderEnd(bytes);
            if (separator < 0)
            {
                throw new InvalidOperationException("HTTP response did not contain a header terminator.");
            }

            var headerText = Encoding.ASCII.GetString(bytes, 0, separator);
            var lines = headerText.Split("\r\n", StringSplitOptions.None);
            var statusParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            var status = int.Parse(statusParts[1], System.Globalization.CultureInfo.InvariantCulture);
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
                if (bytes[index] == '\r' && bytes[index + 1] == '\n'
                    && bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
                {
                    return index;
                }
            }

            return -1;
        }
    }
}
