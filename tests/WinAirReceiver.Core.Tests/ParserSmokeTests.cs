// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Alac;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;
using WinAirReceiver.Sdp;
using WinAirReceiver.Rtp;

namespace WinAirReceiver.Core.Tests;

public static class ParserSmokeTests
{
    public static bool ParsesRtspRequest()
    {
        var request = RtspRequestParser.Parse("OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: AirPlay\r\n\r\n");

        return request.Method == "OPTIONS"
            && request.RequestUri == "*"
            && request.Protocol == "RTSP/1.0"
            && request.GetHeader("cseq") == "1";
    }

    public static bool PreservesRtspRequestBodyBytes()
    {
        byte[] body = [0xff, 0x00, 0x80, 0x41];
        var header = Encoding.ASCII.GetBytes(
            "SET_PARAMETER rtsp://127.0.0.1/stream RTSP/1.0\r\n"
            + "CSeq: 2\r\n"
            + "Content-Type: image/jpeg\r\n"
            + "Content-Length: 4\r\n\r\n");
        var requestBytes = new byte[header.Length + body.Length];
        header.CopyTo(requestBytes, 0);
        body.CopyTo(requestBytes, header.Length);

        var request = RtspRequestParser.Parse(requestBytes);
        return request.Method == "SET_PARAMETER"
            && request.GetHeader("Content-Type") == "image/jpeg"
            && request.BodyBytes.SequenceEqual(body);
    }

    public static async Task<bool> RejectsOversizedRtspContentLengthAsync()
    {
        var request = Encoding.ASCII.GetBytes(
            "SET_PARAMETER rtsp://127.0.0.1/stream RTSP/1.0\r\n"
            + "CSeq: 2\r\n"
            + "Content-Type: image/jpeg\r\n"
            + $"Content-Length: {RtspMessageReader.MaxBodyBytes + 1}\r\n\r\n");
        using var stream = new MemoryStream(request);

        try
        {
            await RtspMessageReader.ReadAsync(stream, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (RtspParseException ex)
        {
            return ex.Message.Contains("exceeds", StringComparison.Ordinal);
        }
    }

    public static async Task<bool> TimesOutWhenRtspRequestStallsMidMessageAsync()
    {
        using var stream = new StallingStream(Encoding.ASCII.GetBytes("OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n"));

        try
        {
            await RtspMessageReader.ReadAsync(stream, CancellationToken.None, TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
            return false;
        }
        catch (RtspParseException ex)
        {
            return ex.Message.Contains("timed out", StringComparison.Ordinal);
        }
    }

    public static bool AuthenticatesDigestQopAuth()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "ANNOUNCE";
        const string uri = "rtsp://127.0.0.1/stream";
        const string nonceCount = "00000001";
        const string clientNonce = "abcdef0123456789";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{nonceCount}:{clientNonce}:auth:{ha2}");
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", qop=auth, nc={nonceCount}, cnonce=\"{clientNonce}\", response=\"{response}\", algorithm=MD5"
            },
            []);

        return authenticator.Authenticate(request).Succeeded;
    }

    public static bool AuthenticatesDigestWithAirPlayCompatibleFallbacks()
    {
        const string password = "digest-password";
        const string realm = "raop";
        const string method = "OPTIONS";
        const string requestUri = "*";
        const string headerUri = "rtsp://127.0.0.1/stream";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"iTunes:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{requestUri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var request = new RtspRequest(
            method,
            requestUri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"AirPlay\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{headerUri}\", response=\"{response}\""
            },
            []);

        return authenticator.Authenticate(request).Succeeded;
    }

    public static bool AuthenticatesDigestWithReceiverNameRealm()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "Windows AirPlay";
        const string method = "OPTIONS";
        const string uri = "*";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\""
            },
            []);

        return authenticator.Authenticate(request).Succeeded
            && authenticator.CreateChallengeHeader().Contains("realm=\"Windows AirPlay\"", StringComparison.Ordinal);
    }

    public static bool AuthenticatesDigestWithUppercaseIntermediateHashes()
    {
        const string password = "12";
        const string username = "iPhone";
        const string realm = "Windows AirPlay";
        const string method = "OPTIONS";
        const string uri = "*";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}").ToUpperInvariant();
        var ha2 = Md5Hex($"{method}:{uri}").ToUpperInvariant();
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}").ToUpperInvariant();
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\""
            },
            []);

        return authenticator.Authenticate(request).Succeeded;
    }

    public static bool RejectsDigestWithWrongPassword()
    {
        const string configuredPassword = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "ANNOUNCE";
        const string uri = "rtsp://127.0.0.1/stream";
        const string nonceCount = "00000001";
        const string clientNonce = "abcdef0123456789";
        var authenticator = new RtspDigestAuthenticator(configuredPassword, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:not-the-configured-password");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{nonceCount}:{clientNonce}:auth:{ha2}");
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", qop=auth, nc={nonceCount}, cnonce=\"{clientNonce}\", response=\"{response}\", algorithm=MD5"
            },
            []);

        var result = authenticator.Authenticate(request);
        return !result.Succeeded && result.FailureReason == "digest_response_mismatch_qop";
    }

    public static bool RejectsDigestWithTamperedResponse()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "OPTIONS";
        const string uri = "*";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var tamperedResponse = (response[0] == '0' ? "1" : "0") + response[1..];
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{tamperedResponse}\""
            },
            []);

        var result = authenticator.Authenticate(request);
        return !result.Succeeded && result.FailureReason == "digest_response_mismatch";
    }

    public static bool RejectsDigestWithUnknownNonce()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "OPTIONS";
        const string uri = "*";
        const string nonce = "00112233445566778899aabbccddeeff";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\""
            },
            []);

        var result = authenticator.Authenticate(request);
        return !result.Succeeded && result.FailureReason == "invalid_nonce";
    }

    public static bool RejectsDigestNonceReplayAfterSuccessfulAuthentication()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "OPTIONS";
        const string uri = "*";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var request = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\""
            },
            []);

        var first = authenticator.Authenticate(request);
        var replay = authenticator.Authenticate(request);
        return first.Succeeded
            && !replay.Succeeded
            && replay.FailureReason == "invalid_nonce";
    }

    public static bool FailedDigestAttemptDoesNotConsumeNonce()
    {
        const string password = "digest-password";
        const string username = "iTunes";
        const string realm = "raop";
        const string method = "OPTIONS";
        const string uri = "*";
        var authenticator = new RtspDigestAuthenticator(password, realm);
        var nonce = ExtractDigestParameter(authenticator.CreateChallengeHeader(), "nonce");
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var correctResponse = Md5Hex($"{ha1}:{nonce}:{ha2}");
        var failedRequest = new RtspRequest(
            method,
            uri,
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"00000000000000000000000000000000\""
            },
            []);
        var correctRequest = failedRequest with
        {
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{correctResponse}\""
            }
        };

        var failed = authenticator.Authenticate(failedRequest);
        var correct = authenticator.Authenticate(correctRequest);
        return !failed.Succeeded
            && failed.FailureReason == "digest_response_mismatch"
            && correct.Succeeded;
    }

    public static bool RejectsBasicAuthorizationEvenWithCorrectPassword()
    {
        const string password = "digest-password";
        var authenticator = new RtspDigestAuthenticator(password);
        var basicValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"iTunes:{password}"));
        var request = new RtspRequest(
            "OPTIONS",
            "*",
            "RTSP/1.0",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = $"Basic {basicValue}"
            },
            []);

        var result = authenticator.Authenticate(request);
        return !result.Succeeded
            && result.FailureReason == "unsupported_authorization_scheme";
    }

    public static bool FormatsStructuredLogsWithSensitiveRedaction()
    {
        const string password = "log-redaction-password";
        const string nonce = "nonce-value-123";
        const string clientNonce = "client-nonce-456";
        const string digestResponse = "digest-response-789";
        const string authorizationHeader = "Digest username=\"AirPlay\", realm=\"Windows AirPlay\", nonce=\"nonce-value-123\", uri=\"*\", cnonce=\"client-nonce-456\", response=\"digest-response-789\"";
        const string privateKeyMaterial = "PRIVATEKEYMATERIAL";
        var logEvent = new StructuredLogEvent(
            DateTimeOffset.UtcNow,
            "information",
            "rtsp",
            "session-1",
            "127.0.0.1",
            "security_redaction_test",
            new Dictionary<string, object?>
            {
                ["Authorization"] = authorizationHeader,
                ["AirPlayPassword"] = password,
                ["nonce"] = nonce,
                ["cnonce"] = clientNonce,
                ["response"] = digestResponse,
                ["WWW-Authenticate"] = "Digest realm=\"Windows AirPlay\", nonce=\"server-nonce-secret\"",
                ["RaopKeyFile"] = @"G:\repo\.secrets\raop-key.b64",
                ["privateKey"] = privateKeyMaterial,
                ["AirPlayPasswordConfigured"] = true,
                ["hasAuthorization"] = true,
                ["nonceLength"] = nonce.Length,
                ["responseLength"] = digestResponse.Length,
                ["diagnostics"] = new Dictionary<string, object?>
                {
                    ["digestResponse"] = digestResponse,
                    ["clientNonce"] = clientNonce,
                    ["hasClientNonce"] = true,
                    ["candidateCount"] = 4
                },
                ["rawLine"] = "Authorization: Basic secret-basic-token",
                ["items"] = new object?[]
                {
                    new Dictionary<string, object?> { ["keyBlob"] = privateKeyMaterial },
                    "password=inline-password"
                }
            });

        var formatted = JsonLineLogFormatter.Format(logEvent);
        return DoesNotContainAny(
                formatted,
                password,
                nonce,
                clientNonce,
                digestResponse,
                authorizationHeader,
                "server-nonce-secret",
                "secret-basic-token",
                "inline-password",
                ".secrets",
                "raop-key.b64",
                privateKeyMaterial)
            && formatted.Contains(SensitiveLogRedactor.RedactedValue, StringComparison.Ordinal)
            && formatted.Contains("AirPlayPasswordConfigured", StringComparison.Ordinal)
            && formatted.Contains("hasAuthorization", StringComparison.Ordinal)
            && formatted.Contains("nonceLength", StringComparison.Ordinal)
            && formatted.Contains("responseLength", StringComparison.Ordinal);
    }

    public static bool RedactsSensitiveValuesFromExistingJsonLogLine()
    {
        const string rawLine = "{\"event\":\"manual\",\"details\":{\"Authorization\":\"Digest username=\\\"AirPlay\\\", nonce=\\\"json-nonce\\\", response=\\\"json-response\\\"\",\"AirPlayPassword\":\"json-password\",\"AirPlayPasswordConfigured\":true,\"nonceLength\":32,\"nested\":{\"WWW-Authenticate\":\"Digest realm=\\\"raop\\\", nonce=\\\"server-json-nonce\\\"\",\"RaopKeyFile\":\"G:\\\\repo\\\\.secrets\\\\raop-key.b64\"}}}";
        var redacted = JsonLineLogFormatter.RedactJsonLine(rawLine);

        return DoesNotContainAny(
                redacted,
                "json-nonce",
                "json-response",
                "json-password",
                "server-json-nonce",
                ".secrets",
                "raop-key.b64")
            && redacted.Contains(SensitiveLogRedactor.RedactedValue, StringComparison.Ordinal)
            && redacted.Contains("AirPlayPasswordConfigured", StringComparison.Ordinal)
            && redacted.Contains("nonceLength", StringComparison.Ordinal);
    }


    public static bool ParsesSdpAttributes()
    {
        var session = SdpParser.Parse("v=0\r\na=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\na=aesiv:abc\r\n");
        var fmtp = RaopFmtp.Parse(session.GetAttribute("fmtp") ?? string.Empty);

        return session.GetAttribute("aesiv") == "abc"
            && fmtp.SamplesPerFrame == 352
            && fmtp.SampleSize == 16
            && fmtp.SampleRate == 44100;
    }

    public static bool RejectsFmtpWithExcessiveSamplesPerFrame()
    {
        var fmtp = RaopFmtp.Parse($"96 {int.MaxValue} 0 16 40 10 14 2 255 0 0 44100");

        return !RaopAudioFormat.TryCreate(fmtp, out var format, out var error)
            && format is null
            && error is not null
            && error.Contains("samples-per-frame", StringComparison.Ordinal);
    }

    public static bool RejectsFmtpWithZeroSampleRate()
    {
        var fmtp = RaopFmtp.Parse("96 352 0 16 40 10 14 2 255 0 0 0");

        return !RaopAudioFormat.TryCreate(fmtp, out var format, out var error)
            && format is null
            && error is not null
            && error.Contains("sample rate", StringComparison.Ordinal);
    }

    public static bool RejectsFmtpWithUnsupportedSampleSizeAndChannels()
    {
        var fmtp24Bit = RaopFmtp.Parse("96 352 0 24 40 10 14 2 255 0 0 44100");
        var fmtpFourChannel = RaopFmtp.Parse("96 352 0 16 40 10 14 4 255 0 0 44100");

        return !RaopAudioFormat.TryCreate(fmtp24Bit, out _, out var sampleSizeError)
            && sampleSizeError is not null
            && sampleSizeError.Contains("sample size", StringComparison.Ordinal)
            && !RaopAudioFormat.TryCreate(fmtpFourChannel, out _, out var channelError)
            && channelError is not null
            && channelError.Contains("channel count", StringComparison.Ordinal);
    }

    public static bool RejectsFmtpValueOverflowAsFormatException()
    {
        try
        {
            RaopFmtp.Parse("96 99999999999 0 16 40 10 14 2 255 0 0 44100");
            return false;
        }
        catch (FormatException)
        {
            return true;
        }
    }

    public static bool ParsesRtpHeader()
    {
        Span<byte> packet = stackalloc byte[12]
        {
            0x80, 0x60, 0x12, 0x34,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08
        };

        return RtpPacketHeader.TryParse(packet, out var header)
            && header.Version == 2
            && header.PayloadType == 0x60
            && header.SequenceNumber == 0x1234
            && header.Timestamp == 0x01020304
            && header.Ssrc == 0x05060708;
    }

    public static bool ExtractsRtpPayloadRange()
    {
        Span<byte> packet = stackalloc byte[25]
        {
            0xb0, 0x60, 0x12, 0x34,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08,
            0xab, 0xcd, 0x00, 0x01,
            0x10, 0x20, 0x30, 0x40,
            0xaa, 0xbb, 0xcc,
            0x00, 0x02
        };

        return RtpPacketHeader.TryGetPayloadRange(packet, out var header, out var payloadOffset, out var payloadLength)
            && header.Padding
            && header.Extension
            && payloadOffset == 20
            && payloadLength == 3;
    }

    public static bool ParsesDmapTaggedMetadata()
    {
        var payload = DmapContainer(
            "mlit",
            DmapText("minm", "Track Title"),
            DmapText("asar", "Track Artist"),
            DmapText("asal", "Track Album"));

        return DmapTaggedMetadataParser.TryParse(payload, out var metadata, out var tagCount, out var error)
            && error is null
            && tagCount == 4
            && metadata.Title == "Track Title"
            && metadata.Artist == "Track Artist"
            && metadata.Album == "Track Album";
    }

    public static bool RejectsMalformedDmapTaggedMetadata()
    {
        byte[] payload =
        [
            0x6d, 0x69, 0x6e, 0x6d,
            0x00, 0x00, 0x00, 0x08,
            0x41
        ];

        return !DmapTaggedMetadataParser.TryParse(payload, out _, out _, out var error)
            && error is not null
            && error.Contains("length exceeds", StringComparison.Ordinal);
    }

    public static bool DecryptsRaopAesBlocksAndPreservesTrailingBytes()
    {
        var key = Hex("2b7e151628aed2a6abf7158809cf4f3c");
        var iv = Hex("000102030405060708090a0b0c0d0e0f");
        var encrypted = Hex("7649abac8119b246cee98e9b12e9197d010203");
        var expectedPlainBlock = Hex("6bc1bee22e409f96e93d7e117393172a");

        var decryptor = new RaopAesCbcAudioDecryptor(key, iv);
        var decrypted = decryptor.Decrypt(encrypted);

        return decrypted.EncryptedBlockBytes == 16
            && decrypted.TrailingPlainBytes == 3
            && decrypted.Frame.AsSpan(0, 16).SequenceEqual(expectedPlainBlock)
            && decrypted.Frame.AsSpan(16).SequenceEqual(encrypted.AsSpan(16));
    }

    public static bool DecryptsRaopAesSessionKeyFromBcryptPrivateBlob()
    {
        using var rsa = RSA.Create(2048);
        var parameters = rsa.ExportParameters(true);
        var keyBlob = CreateBcryptRsaFullPrivateBlob(parameters);
        var sessionKey = Hex("00112233445566778899aabbccddeeff");
        var encrypted = rsa.Encrypt(sessionKey, RSAEncryptionPadding.OaepSHA1);

        using var decryptor = new BcryptRaopAesKeyDecryptor(keyBlob);
        var decrypted = decryptor.DecryptAesKey(encrypted);

        return decrypted.SequenceEqual(sessionKey);
    }

    public static bool LoadsBundledRaopCompatibilityKeyAndDecryptsKnownSessionKey()
    {
        const int expectedBytes = 1179;
        const string expectedSha256 = "afac3fe4921c0981019adbc62c01c4d76c5e304540381970c99b5aa383b77a35";
        var expectedSessionKey = Hex("00112233445566778899aabbccddeeff");
        var encryptedSessionKey = Convert.FromBase64String(
            "s1lMtGlyvtYkJXzRCIslHC1fhnDX1cC5i1e/MAhbuB9X5Z3R9sXOWKDPj48GIlR6T5Yhy3ypFrHMfHQI7iNriNpaZ/oyfngSqVVMgUMwMN7CNE0s6UcMDqeqTFHq1fGJ3Cyb382WiQjzXsv+QSq/25pg6WQvpJcWUw3AZB42Buz7ZbBo7IZ2hZyqfK9LGSKWIMdRW8/r7ffBDNajT+MbSjtfWdN+hnWEFBgXMgw8whUdw0KW3VZZXOs4A/jgjEGEWCpx/Ul+gYyFxB5uW/lxW1kIvNqeqcXPyRaOBtRjXFZaK4dKxC9IsiXLKAN78FtifpjQeiGmdZB7EW5LYCBOrA==");

        var result = RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(null);
        using var decryptor = new BcryptRaopAesKeyDecryptor(result.KeyBlob);
        var decrypted = decryptor.DecryptAesKey(encryptedSessionKey);
        var sha256 = Convert.ToHexString(SHA256.HashData(result.KeyBlob)).ToLowerInvariant();

        return result.Source == RaopPrivateKeyLoader.BundledCompatibilitySource
            && result.BundledRaopCompatibilityKey
            && result.Bytes == expectedBytes
            && string.Equals(sha256, expectedSha256, StringComparison.Ordinal)
            && decrypted.SequenceEqual(expectedSessionKey);
    }

    public static bool RejectsMissingConfiguredRaopKeyWithoutBundledFallback()
    {
        try
        {
            RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(Path.Combine(
                Path.GetTempPath(),
                "WinAirReceiver-missing-raop-key.b64"));
            return false;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains("not found", StringComparison.Ordinal)
                && ex.Message.Contains("Clear the RAOP key file setting", StringComparison.Ordinal);
        }
    }

    public static bool RejectsMalformedConfiguredRaopKeyWithRecoveryHint()
    {
        var path = Path.Combine(Path.GetTempPath(), $"WinAirReceiver-malformed-raop-key-{Guid.NewGuid():N}.b64");
        try
        {
            File.WriteAllText(path, Convert.ToBase64String([0x01, 0x02, 0x03]));
            RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(path);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains("malformed", StringComparison.Ordinal)
                && ex.Message.Contains("Clear the RAOP key file setting", StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public static bool ParsesAlacFrameHeaderMetadata()
    {
        var fmtp = RaopFmtp.Parse("96 352 0 16 40 10 14 2 255 0 0 44100");
        if (!RaopAudioFormat.TryCreate(fmtp, out var format, out _) || format is null)
        {
            return false;
        }

        var bits = "001"
            + "0000"
            + "000000000000"
            + "1"
            + "00"
            + "1"
            + Convert.ToString(100, 2).PadLeft(32, '0');

        var frame = BitsToBytes(bits);
        return AlacFrameHeaderParser.TryParse(frame, format, out var metadata, out _)
            && metadata is not null
            && metadata.ElementType == AlacChannelElementType.ChannelPair
            && metadata.ChannelCount == 2
            && metadata.SampleCount == 100
            && metadata.IsPartialFrame
            && !metadata.IsCompressed
            && metadata.ExpectedPcmBytes == 400;
    }

    public static bool RejectsAlacPartialFrameSampleCountAboveSamplesPerFrame()
    {
        var fmtp = RaopFmtp.Parse("96 352 0 16 40 10 14 2 255 0 0 44100");
        if (!RaopAudioFormat.TryCreate(fmtp, out var format, out _) || format is null)
        {
            return false;
        }

        var oversizedFrame = BitsToBytes(PartialFrameHeaderBits(353));
        var fullFrame = BitsToBytes(PartialFrameHeaderBits(352));

        return !AlacFrameHeaderParser.TryParse(oversizedFrame, format, out var oversizedMetadata, out var oversizedError)
            && oversizedMetadata is null
            && oversizedError is not null
            && !AlacFrameDecoder.TryDecode(oversizedFrame, format, out var decoded, out var decodeError)
            && decoded is null
            && decodeError is not null
            && AlacFrameHeaderParser.TryParse(fullFrame, format, out var fullMetadata, out _)
            && fullMetadata is not null
            && fullMetadata.SampleCount == 352;
    }

    public static bool DecodesUncompressedAlacFrameToPcm()
    {
        var samples = new (short Left, short Right)[]
        {
            (-32768, 0),
            (1234, -1234),
            (32767, -1)
        };
        var format = AlacTestFrames.CreateFormat(samples.Length);
        var frame = AlacTestFrames.CreateUncompressedStereoFrame(samples);
        var expectedPcm = AlacTestFrames.CreateExpectedPcm(samples);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.SampleCount == samples.Length
            && decoded.Pcm.SampleCount == samples.Length
            && decoded.Pcm.ChannelCount == 2
            && decoded.Pcm.BitsPerSample == 16
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -32768
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 32767
            && decoded.Pcm.ChannelStatistics[0].PeakAbsoluteSample == 32768
            && decoded.Pcm.ChannelStatistics[1].ZeroSampleCount == 1;
    }

    public static bool DecodesUncompressedMonoAlacFrameToPcm()
    {
        short[] samples = [-12, 0, 34];
        var format = AlacTestFrames.CreateFormat(samples.Length, channels: 1);
        var frame = AlacTestFrames.CreateUncompressedMonoFrame(samples);
        var expectedPcm = AlacTestFrames.CreateExpectedPcm(samples);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.ElementType == AlacChannelElementType.SingleChannel
            && decoded.Pcm.ChannelCount == 1
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -12
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 34
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 1;
    }

    public static bool DecodesCompressedAlacZeroFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4);
        var frame = AlacTestFrames.CreateCompressedStereoZeroFrame(4);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.IsCompressed
            && decoded.Pcm.InterleavedLittleEndianBytes.Length == 16
            && decoded.Pcm.InterleavedLittleEndianBytes.All(static b => b == 0)
            && decoded.Pcm.ChannelStatistics.Count == 2
            && decoded.Pcm.ChannelStatistics.All(static s => s.ZeroSampleCount == 4);
    }

    public static bool DecodesCompressedMonoAlacZeroFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4, channels: 1);
        var frame = AlacTestFrames.CreateCompressedMonoZeroFrame(4);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.ElementType == AlacChannelElementType.SingleChannel
            && decoded.Metadata.IsCompressed
            && decoded.Pcm.ChannelCount == 1
            && decoded.Pcm.InterleavedLittleEndianBytes.Length == 8
            && decoded.Pcm.InterleavedLittleEndianBytes.All(static b => b == 0)
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 4;
    }

    public static bool DecodesCompressedAlacNonZeroResidualsToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4);
        var frame = AlacTestFrames.CreateCompressedStereoSimpleFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((2, -2), (0, 0), (0, 0), (0, 0));

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 2
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 3
            && decoded.Pcm.ChannelStatistics[1].MinimumSample == -2
            && decoded.Pcm.ChannelStatistics[1].ZeroSampleCount == 3;
    }

    public static bool DecodesCompressedAlacK2ExtraBitsWithoutBitDrift()
    {
        var format = new RaopAudioFormat(
            PayloadType: 96,
            SamplesPerFrame: 2,
            CompatibleVersion: 0,
            SampleSize: 16,
            Pb: 40,
            Mb: 512,
            Kb: 14,
            Channels: 1,
            MaxRun: 255,
            MaxFrameBytes: 0,
            AverageBitRate: 0,
            SampleRate: 44100);
        var frame = AlacTestFrames.CreateCompressedMonoK2ExtraBitsFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((short)-3, (short)1);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -3
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 1;
    }

    public static bool DecodesCompressedAlacStereoDecorrelatedFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(1);
        var frame = AlacTestFrames.CreateCompressedStereoDecorrelatedSingleSampleFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((4, 2));

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].FirstSample == 4
            && decoded.Pcm.ChannelStatistics[1].FirstSample == 2;
    }

    private static byte[] Hex(string value)
    {
        var bytes = new byte[value.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    private static string Md5Hex(string value)
    {
        return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }

    private static bool DoesNotContainAny(string value, params string[] forbiddenValues)
    {
        return forbiddenValues.All(forbiddenValue => !value.Contains(forbiddenValue, StringComparison.Ordinal));
    }

    private static string ExtractDigestParameter(string headerValue, string parameterName)
    {
        var value = headerValue.Trim();
        if (value.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Digest ".Length..];
        }

        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = part[..separator].Trim();
            if (!string.Equals(name, parameterName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parameterValue = part[(separator + 1)..].Trim();
            if (parameterValue.Length >= 2 && parameterValue[0] == '"' && parameterValue[^1] == '"')
            {
                parameterValue = parameterValue[1..^1];
            }

            return parameterValue;
        }

        return string.Empty;
    }

    private static byte[] DmapText(string tag, string value)
    {
        return DmapTag(tag, Encoding.UTF8.GetBytes(value));
    }

    private static byte[] DmapContainer(string tag, params byte[][] children)
    {
        return DmapTag(tag, children.SelectMany(static child => child).ToArray());
    }

    private static byte[] DmapTag(string tag, byte[] payload)
    {
        var bytes = new byte[8 + payload.Length];
        Encoding.ASCII.GetBytes(tag).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4, 4), checked((uint)payload.Length));
        payload.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] BitsToBytes(string bits)
    {
        var bytes = new byte[(bits.Length + 7) / 8];
        for (var i = 0; i < bits.Length; i++)
        {
            if (bits[i] == '1')
            {
                bytes[i / 8] |= (byte)(1 << (7 - (i % 8)));
            }
        }

        return bytes;
    }

    private static string PartialFrameHeaderBits(int sampleCount)
    {
        return "001"
            + "0000"
            + "000000000000"
            + "1"
            + "00"
            + "1"
            + Convert.ToString(sampleCount, 2).PadLeft(32, '0');
    }

    private static byte[] CreateBcryptRsaFullPrivateBlob(RSAParameters parameters)
    {
        var modulusBytes = parameters.Modulus?.Length ?? throw new InvalidOperationException("RSA modulus is missing.");
        var primeBytes = modulusBytes / 2;
        var exponent = parameters.Exponent ?? throw new InvalidOperationException("RSA public exponent is missing.");
        var components = new[]
        {
            exponent,
            PadLeft(parameters.Modulus, modulusBytes),
            PadLeft(parameters.P, primeBytes),
            PadLeft(parameters.Q, primeBytes),
            PadLeft(parameters.DP, primeBytes),
            PadLeft(parameters.DQ, primeBytes),
            PadLeft(parameters.InverseQ, primeBytes),
            PadLeft(parameters.D, modulusBytes)
        };

        var blobLength = 24 + components.Sum(static c => c.Length);
        var blob = new byte[blobLength];
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(0, 4), 0x33415352);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4, 4), checked((uint)(modulusBytes * 8)));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8, 4), checked((uint)exponent.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12, 4), checked((uint)modulusBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(16, 4), checked((uint)primeBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(20, 4), checked((uint)primeBytes));

        var offset = 24;
        foreach (var component in components)
        {
            component.CopyTo(blob.AsSpan(offset));
            offset += component.Length;
        }

        return blob;
    }

    private static byte[] PadLeft(byte[]? value, int length)
    {
        if (value is null)
        {
            throw new InvalidOperationException("RSA private component is missing.");
        }

        if (value.Length == length)
        {
            return value;
        }

        if (value.Length > length)
        {
            return value[^length..];
        }

        var padded = new byte[length];
        value.CopyTo(padded.AsSpan(length - value.Length));
        return padded;
    }

    private sealed class StallingStream : Stream
    {
        private readonly byte[] initialBytes;
        private bool initialBytesServed;

        public StallingStream(byte[] initialBytes)
        {
            this.initialBytes = initialBytes;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!initialBytesServed)
            {
                initialBytesServed = true;
                var count = Math.Min(buffer.Length, initialBytes.Length);
                initialBytes.AsSpan(0, count).CopyTo(buffer.Span);
                return count;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
