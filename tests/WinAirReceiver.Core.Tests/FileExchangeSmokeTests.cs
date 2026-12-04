// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Text;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;

namespace WinAirReceiver.Core.Tests;

public static class FileExchangeSmokeTests
{
    public static bool EncodesDirectTokenVector()
    {
        var bytes = Enumerable.Range(0, FileExchangeSecrets.DirectTokenByteLength)
            .Select(static value => (byte)value)
            .ToArray();

        return FileExchangeSecrets.EncodeBase64Url(bytes) == "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
    }

    public static bool RejectsInvalidDirectTokenLengthsAndAlphabet()
    {
        var valid = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        var invalidAlphabet = "=" + valid[1..];
        return FileExchangeSecrets.IsValidDirectToken(valid)
            && !FileExchangeSecrets.IsValidDirectToken(valid[..^1])
            && !FileExchangeSecrets.IsValidDirectToken(valid + "A")
            && !FileExchangeSecrets.IsValidDirectToken(invalidAlphabet);
    }

    public static bool EncodesFileIdVector()
    {
        var bytes = Enumerable.Range(0, FileExchangeSecrets.FileIdByteLength)
            .Select(static value => (byte)value)
            .ToArray();

        return FileExchangeSecrets.EncodeBase64Url(bytes) == "AAECAwQFBgcICQoL";
    }

    public static bool ValidatesFileIdAndPreservesOrdinalCase()
    {
        var valid = "AAECAwQFBgcICQoL";
        var changedCase = "aaeCAwQFBgcICQoL";
        return FileExchangeSecrets.IsValidFileId(valid)
            && FileExchangeSecrets.IsValidFileId(changedCase)
            && !string.Equals(valid, changedCase, StringComparison.Ordinal)
            && !FileExchangeSecrets.IsValidFileId(valid[..^1])
            && !FileExchangeSecrets.IsValidFileId(valid + "A")
            && !FileExchangeSecrets.IsValidFileId(valid[..15] + "%");
    }

    public static bool EncodesFixedJoinCodeVector()
    {
        return FileExchangeSecrets.EncodeJoinCode(new byte[] { 0, 1, 2, 3, 4, 5, 6 }) == "000G40R40M"
            && FileExchangeSecrets.IsValidJoinCode("000G40R40M");
    }

    public static bool FormatsJoinCodeForDisplay()
    {
        return FileExchangeSecrets.FormatJoinCode("000g4 0r-40m") == "000G40R40M"
            && FileExchangeSecrets.FormatJoinCode("001234") == "001234";
    }

    public static bool NormalizesJoinCodeWithOnlyAllowedSeparators()
    {
        return FileExchangeSecrets.TryNormalizeJoinCode(" 000g4-0r 40m ", out var normalized)
            && normalized == "000G40R40M";
    }

    public static bool RejectsUnicodeAndMalformedJoinCodes()
    {
        var invalidValues = new[]
        {
            "123",
            "1234567890123",
            "abcd!",
            "１２３４",
            "000G40R40\t",
            "000G40R40\u00a0",
            "000G40R40\0",
            "----",
            new string(' ', 65) + "1234"
        };

        return invalidValues.All(static value => !FileExchangeSecrets.IsValidJoinCode(value));
    }

    public static bool AcceptsShortCustomJoinCodes()
    {
        return FileExchangeSecrets.IsValidJoinCode("1234")
            && FileExchangeSecrets.IsValidJoinCode("abcd0123EF45")
            && FileExchangeSecrets.TryNormalizeJoinCode(" myCode-12 ", out var normalized)
            && normalized == "MYCODE12"
            && FileExchangeSecrets.AreJoinCodesEqual("mycode12", "MYCODE12")
            && FileExchangeSecrets.AreJoinCodesEqual("001234", "001234")
            && !FileExchangeSecrets.AreJoinCodesEqual("001234", "1234")
            && !FileExchangeSecrets.AreJoinCodesEqual("1234", "12345")
            && !FileExchangeSecrets.AreJoinCodesEqual("1234", "1235");
    }

    public static bool ComparesNormalizedJoinCodesWithFixedLengthInputs()
    {
        return FileExchangeSecrets.AreJoinCodesEqual("000g4-0r40m", "000G40R40M")
            && !FileExchangeSecrets.AreJoinCodesEqual("000G40R40M", "000G40R40N")
            && !FileExchangeSecrets.AreJoinCodesEqual("000G40R40", "000G40R40M")
            && !FileExchangeSecrets.AreJoinCodesEqual("000G40R40M", "000G40R40I");
    }

    public static bool GeneratesCryptographicCredentialShapes()
    {
        var token = FileExchangeSecrets.GenerateDirectToken();
        var fileId = FileExchangeSecrets.GenerateFileId();
        var sessionId = FileExchangeSecrets.GenerateSessionId();
        var joinCode = FileExchangeSecrets.GenerateJoinCode();
        return FileExchangeSecrets.IsValidDirectToken(token)
            && FileExchangeSecrets.IsValidFileId(fileId)
            && FileExchangeSecrets.IsValidSessionId(sessionId)
            && FileExchangeSecrets.IsValidJoinCode(joinCode)
            && token.Length == FileExchangeSecrets.DirectTokenLength
            && fileId.Length == FileExchangeSecrets.FileIdLength
            && sessionId.Length == FileExchangeSecrets.SessionIdLength
            && joinCode.Length == FileExchangeSecrets.JoinCodeLength
            && joinCode.All(char.IsAsciiDigit);
    }

    public static bool ContractsContainOnlyHostNeutralFileMetadata()
    {
        var contractTypes = new[]
        {
            typeof(FileExchangeSnapshot),
            typeof(SharedFileSnapshot),
            typeof(SharedFileReadLease),
            typeof(IFileExchangeProvider)
        };

        return contractTypes
            .SelectMany(static type => type.GetProperties())
            .All(static property => !property.Name.Contains("Path", StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<bool> ReadLeaseReleasesExactlyOnceAsync()
    {
        var releaseCount = 0;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));
        var lease = new SharedFileReadLease(
            stream,
            length: 7,
            displayName: "payload.txt",
            lastWriteTimeUtc: DateTimeOffset.UnixEpoch,
            releaseAsync: () =>
            {
                releaseCount++;
                return ValueTask.CompletedTask;
            });

        await lease.DisposeAsync().ConfigureAwait(false);
        await lease.DisposeAsync().ConfigureAwait(false);
        return releaseCount == 1 && !stream.CanRead;
    }

    public static bool JoinResultDoesNotExposeSuccessTokenInPresentation()
    {
        var token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        var result = JoinCodeRedemptionResult.Success(token);
        return result.Status == JoinCodeRedemptionStatus.Success
            && result.Token == token
            && result.ToString() == nameof(JoinCodeRedemptionStatus.Success)
            && !result.ToString().Contains(token, StringComparison.Ordinal);
    }

    public static bool AllowsFiveJoinAttemptsPerAddressThenRejects()
    {
        var limiter = new JoinCodeRateLimiter();
        var now = DateTimeOffset.UtcNow;
        return Enumerable.Range(0, 5).All(_ => limiter.TryConsume("192.0.2.1", now))
            && !limiter.TryConsume("192.0.2.1", now);
    }

    public static bool EnforcesGlobalJoinAttemptLimit()
    {
        var limiter = new JoinCodeRateLimiter();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 50; index++)
        {
            var address = $"10.0.{index / 256}.{index % 256}";
            if (!limiter.TryConsume(address, now))
            {
                return false;
            }
        }

        return !limiter.TryConsume("203.0.113.1", now);
    }

    public static bool ResetsJoinWindowAtExactlySixtySeconds()
    {
        var limiter = new JoinCodeRateLimiter();
        var start = new DateTimeOffset(2026, 8, 21, 12, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < 5; index++)
        {
            if (!limiter.TryConsume("192.0.2.2", start))
            {
                return false;
            }
        }

        return !limiter.TryConsume("192.0.2.2", start.AddMilliseconds(59_999))
            && limiter.TryConsume("192.0.2.2", start.AddMinutes(1));
    }

    public static bool SharesOneBoundedBucketForUnknownAddresses()
    {
        var limiter = new JoinCodeRateLimiter();
        var now = DateTimeOffset.UtcNow;
        return Enumerable.Range(0, 5).All(_ => limiter.TryConsume(null, now))
            && !limiter.TryConsume("not-an-ip-address", now)
            && limiter.TrackedAddressCount == 1;
    }

    public static bool PrunesExpiredAddressBucketsWithoutGrowingPastCap()
    {
        var limiter = new JoinCodeRateLimiter(maxTrackedAddressBuckets: 2);
        var start = new DateTimeOffset(2026, 8, 21, 12, 0, 0, TimeSpan.Zero);
        return limiter.TryConsume("192.0.2.10", start)
            && limiter.TryConsume("192.0.2.11", start)
            && !limiter.TryConsume("192.0.2.12", start)
            && limiter.TrackedAddressCount == 2
            && limiter.TryConsume("192.0.2.12", start.AddMinutes(1))
            && limiter.TrackedAddressCount == 1;
    }

    public static bool ConcurrentJoinAttemptsCannotBypassPerAddressLimit()
    {
        var limiter = new JoinCodeRateLimiter();
        var successCount = 0;
        Parallel.For(0, 100, _ =>
        {
            if (limiter.TryConsume("192.0.2.20", DateTimeOffset.UtcNow))
            {
                Interlocked.Increment(ref successCount);
            }
        });

        return successCount == JoinCodeRateLimiter.DefaultMaxAttemptsPerAddress
            && limiter.TrackedAddressCount == 1;
    }

    public static bool ParsesExactExchangeRouteShapes()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";

        return FileExchangeRouteParser.TryParse("POST", "/exchange/join", out var join)
            && join.Kind == FileExchangeRouteKind.Join
            && join.Token is null
            && FileExchangeRouteParser.TryParse("GET", $"/x/{token}/", out var page)
            && page.Kind == FileExchangeRouteKind.Page
            && page.Token == token
            && FileExchangeRouteParser.TryParse("GET", $"/x/{token}/files/{fileId}/photo%20%C3%A7.txt", out var file)
            && file.Kind == FileExchangeRouteKind.File
            && file.Token == token
            && file.FileId == fileId
            && file.PresentationName == "photo ç.txt"
            && FileExchangeRouteParser.TryParse("HEAD", $"/x/{token}/files/{fileId}/photo.txt", out var head)
            && head.Kind == FileExchangeRouteKind.File
            && FileExchangeRouteParser.TryParse("POST", $"/x/{token}/upload", out var upload)
            && upload.Kind == FileExchangeRouteKind.Upload;
    }

    public static bool RejectsHostileExchangeRoutesBeforeLookup()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";
        var cases = new[]
        {
            ("GET", $"/x/{token[..31]}/"),
            ("GET", $"/x/{token}/files/{fileId[..15]}/name.txt"),
            ("GET", $"/x/{token}/files/{fileId}/.."),
            ("GET", $"/x/{token}/files/{fileId}/%2e%2e"),
            ("GET", $"/x/{token}/files/{fileId}/%2Fsecret.txt"),
            ("GET", $"/x/{token}/files/{fileId}/%5Csecret.txt"),
            ("GET", $"/x/{token}/files/{fileId}/C%3Asecret.txt"),
            ("GET", $"/x/{token}/files/{fileId}/bad%2"),
            ("GET", $"/x/{token}/files/{fileId}/bad%00name"),
            ("GET", $"/x/{token}/files/{fileId}/name/extra"),
            ("GET", $"/x/{token}/files/{fileId}/name?code=secret"),
            ("GET", $"/x/{token}/files/{fileId}/..\\secret.txt"),
            ("PUT", $"/x/{token}/upload"),
            ("POST", $"/x/{token}/"),
            ("GET", $"/x/{token}/files/{fileId}"),
            ("GET", $"/x/{token}/unknown")
        };

        return cases.All(item => !FileExchangeRouteParser.TryParse(item.Item1, item.Item2, out _));
    }

    public static bool RouteCredentialsRemainOrdinalAndOpaque()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";
        var changedToken = "a" + token[1..];
        var changedFileId = "a" + fileId[1..];
        return FileExchangeRouteParser.TryParse("GET", $"/x/{changedToken}/files/{changedFileId}/name.txt", out var route)
            && !string.Equals(route.Token, token, StringComparison.Ordinal)
            && !string.Equals(route.FileId, fileId, StringComparison.Ordinal)
            && route.PresentationName == "name.txt";
    }

    public static bool SanitizesExchangeRoutesBeforeLogging()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";
        const string code = "000G40R40M";
        var page = HttpRouteLogSanitizer.Sanitize($"/x/{token}/");
        var file = HttpRouteLogSanitizer.Sanitize($"/x/{token}/files/{fileId}/known%2Fname.txt?code={code}");
        var upload = HttpRouteLogSanitizer.Sanitize($"/x/{token}/upload/{code}");
        var join = HttpRouteLogSanitizer.Sanitize($"/exchange/join?code={code}");
        var malformed = HttpRouteLogSanitizer.Sanitize($"/x/{token}/files/{fileId}/%ZZ/{code}");

        return page == "/x/{token}"
            && file == "/x/{token}/files/{fileId}"
            && upload == "/x/{token}/upload"
            && join == "/exchange/join"
            && malformed == "/x/{token}/files/{fileId}"
            && !string.Join('|', new[] { page, file, upload, join, malformed })
                .Contains(token, StringComparison.Ordinal)
            && !string.Join('|', new[] { page, file, upload, join, malformed })
                .Contains(fileId, StringComparison.Ordinal)
            && !string.Join('|', new[] { page, file, upload, join, malformed })
                .Contains(code, StringComparison.Ordinal);
    }

    public static bool RedactsNestedExchangeFieldsFromJsonLogs()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";
        const string code = "000G40R40M";
        const string path = "C:\\P9KnownPath\\known.txt";
        var logEvent = new StructuredLogEvent(
            DateTimeOffset.UnixEpoch,
            "information",
            LogStages.FileExchange,
            null,
            "192.0.2.1",
            "file_exchange_test",
            new Dictionary<string, object?>
            {
                ["token"] = token,
                ["nested"] = new Dictionary<string, object?>
                {
                    ["CODE"] = code,
                    ["shareUrl"] = $"http://127.0.0.1/x/{token}/",
                    ["filePath"] = path,
                    ["fileId"] = fileId,
                    ["safeCount"] = 2
                },
                ["items"] = new object?[]
                {
                    new Dictionary<string, object?> { ["fullPath"] = path }
                }
            });
        var formatted = JsonLineLogFormatter.Format(logEvent);
        var rawJson = "{\"details\":{\"token\":\""
            + token
            + "\",\"nested\":{\"joinCode\":\""
            + code
            + "\"}}}";
        var redactedJson = JsonLineLogFormatter.RedactJsonLine(rawJson);

        return DoesNotContainAny(formatted, token, fileId, code, path)
            && DoesNotContainAny(redactedJson, token, code)
            && formatted.Contains(SensitiveLogRedactor.RedactedValue, StringComparison.Ordinal)
            && formatted.Contains("safeCount", StringComparison.Ordinal)
            && redactedJson.Contains(SensitiveLogRedactor.RedactedValue, StringComparison.Ordinal);
    }

    private static bool DoesNotContainAny(string value, params string[] forbidden)
    {
        return forbidden.All(item => !value.Contains(item, StringComparison.Ordinal));
    }

    public static bool QrCodeEncoderProducesValidMatrixAndSvg()
    {
        var url = "http://192.168.50.194:8080/x/AAECAwQFBgcICQoLDA0ODxAREhMUFRYX/";
        var matrix = WinAirReceiver.Http.QrCodeEncoder.Encode(url);
        if (matrix.Version is < 3 or > 6 || matrix.Size != 17 + (4 * matrix.Version))
        {
            return false;
        }

        // Verify top-left, top-right, and bottom-left finder centers and corners are dark.
        var s = matrix.Size;
        var findersValid = matrix.GetModule(0, 0)
            && matrix.GetModule(3, 3)
            && matrix.GetModule(s - 1, 0)
            && matrix.GetModule(s - 4, 3)
            && matrix.GetModule(0, s - 1)
            && matrix.GetModule(3, s - 4)
            && !matrix.GetModule(1, 1);

        var svg = matrix.ToSvgString();
        var oversizedRejected = false;
        try
        {
            _ = WinAirReceiver.Http.QrCodeEncoder.Encode(new string('a', WinAirReceiver.Http.QrCodeEncoder.MaxPayloadBytes + 1));
        }
        catch (ArgumentOutOfRangeException)
        {
            oversizedRejected = true;
        }

        return findersValid
            && svg.StartsWith("<svg ", StringComparison.Ordinal)
            && svg.Contains("</svg>", StringComparison.Ordinal)
            && oversizedRejected;
    }

    public static bool WebLanguageDetectsAcceptLanguageAndQueryOverride()
    {
        var zhRequest = new WinAirReceiver.Http.HttpRequest(
            "GET",
            "/",
            "/",
            string.Empty,
            "HTTP/1.1",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Accept-Language"] = ["zh-CN,zh;q=0.9,en;q=0.8"]
            },
            []);
        var enRequest = new WinAirReceiver.Http.HttpRequest(
            "GET",
            "/",
            "/",
            string.Empty,
            "HTTP/1.1",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Accept-Language"] = ["en-US,en;q=0.9"]
            },
            []);
        var overrideRequest = new WinAirReceiver.Http.HttpRequest(
            "GET",
            "/?lang=zh",
            "/",
            "lang=zh",
            "HTTP/1.1",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Accept-Language"] = ["en-US,en;q=0.9"]
            },
            []);

        var zhHtml = WinAirReceiver.Http.FileExchangePageRenderer.Render(
            "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX",
            new WinAirReceiver.Http.FileExchangeSnapshot(
                "session",
                DateTimeOffset.UtcNow.AddMinutes(10),
                true,
                [new WinAirReceiver.Http.SharedFileSnapshot("AAECAwQFBgcICQoL", "测试<tag>.txt", 10, DateTimeOffset.UnixEpoch)]),
            WinAirReceiver.Http.WebUiLanguage.Chinese);

        return WinAirReceiver.Http.WebLanguage.Detect(zhRequest) == WinAirReceiver.Http.WebUiLanguage.Chinese
            && WinAirReceiver.Http.WebLanguage.Detect(enRequest) == WinAirReceiver.Http.WebUiLanguage.English
            && WinAirReceiver.Http.WebLanguage.Detect(overrideRequest) == WinAirReceiver.Http.WebUiLanguage.Chinese
            && WinAirReceiver.Http.WebLanguage.DetectFromAcceptLanguage(null) == WinAirReceiver.Http.WebUiLanguage.English
            && zhHtml.Contains("文件与信息互传", StringComparison.Ordinal)
            && zhHtml.Contains("测试_tag_.txt", StringComparison.Ordinal)
            && !zhHtml.Contains("测试<tag>.txt", StringComparison.Ordinal);
    }
}
