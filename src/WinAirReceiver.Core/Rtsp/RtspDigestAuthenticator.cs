// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace WinAirReceiver.Rtsp;

public sealed class RtspDigestAuthenticator : IRtspRequestAuthenticator
{
    private static readonly TimeSpan NonceLifetime = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, DateTimeOffset> nonces = new(StringComparer.Ordinal);
    private readonly string password;
    private readonly string realm;

    public RtspDigestAuthenticator(string password, string realm = "raop")
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("RTSP password must not be empty.", nameof(password));
        }

        if (string.IsNullOrWhiteSpace(realm))
        {
            throw new ArgumentException("RTSP authentication realm must not be empty.", nameof(realm));
        }

        this.password = password;
        this.realm = realm;
    }

    public bool IsEnabled => true;

    public RtspAuthenticationResult Authenticate(RtspRequest request)
    {
        var authorization = request.GetHeader("Authorization");
        if (string.IsNullOrWhiteSpace(authorization))
        {
            return RtspAuthenticationResult.Failed("missing_authorization");
        }

        if (!TrySplitScheme(authorization, out var scheme, out var value))
        {
            return RtspAuthenticationResult.Failed("invalid_authorization");
        }

        if (string.Equals(scheme, "Digest", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateDigest(request, value);
        }

        if (string.Equals(scheme, "Basic", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateBasic(value);
        }

        return RtspAuthenticationResult.Failed("unsupported_authorization_scheme");
    }

    public string CreateChallengeHeader()
    {
        CleanupExpiredNonces();
        var nonce = CreateNonce();
        nonces[nonce] = DateTimeOffset.UtcNow.Add(NonceLifetime);
        return $"Digest realm=\"{EscapeQuotedValue(realm)}\", nonce=\"{nonce}\"";
    }

    private RtspAuthenticationResult AuthenticateDigest(RtspRequest request, string value)
    {
        var parameters = ParseParameters(value);
        parameters.TryGetValue("username", out var username);
        username ??= string.Empty;

        if (!parameters.TryGetValue("realm", out var requestRealm)
            || !string.Equals(requestRealm, realm, StringComparison.Ordinal))
        {
            return RtspAuthenticationResult.Failed("realm_mismatch");
        }

        if (!parameters.TryGetValue("nonce", out var nonce)
            || !IsKnownFreshNonce(nonce))
        {
            return RtspAuthenticationResult.Failed("invalid_nonce");
        }

        if (!parameters.TryGetValue("uri", out var uri)
            || string.IsNullOrWhiteSpace(uri))
        {
            return RtspAuthenticationResult.Failed("missing_digest_uri");
        }

        if (parameters.TryGetValue("algorithm", out var algorithm)
            && !string.Equals(algorithm, "MD5", StringComparison.OrdinalIgnoreCase))
        {
            return RtspAuthenticationResult.Failed("unsupported_digest_algorithm");
        }

        if (!parameters.TryGetValue("response", out var response)
            || string.IsNullOrWhiteSpace(response))
        {
            return RtspAuthenticationResult.Failed("missing_digest_response");
        }

        var usernameCandidates = CreateDistinctCandidates(username, string.Empty, "iTunes", "AirPlay", "AirTunes");
        var realmCandidates = CreateDistinctCandidates(requestRealm, realm, "raop");
        var uriCandidates = CreateDistinctCandidates(uri, request.RequestUri, "*");
        var methodCandidates = CreateDistinctCandidates(request.Method, request.Method.ToUpperInvariant(), request.Method.ToLowerInvariant());
        var passwordEncodings = new[] { Encoding.UTF8, Encoding.Latin1, Encoding.Unicode, Encoding.BigEndianUnicode };
        var qopProvided = parameters.TryGetValue("qop", out var qop) && !string.IsNullOrWhiteSpace(qop);
        var intermediateDigestCaseCandidateCount = 2;
        var expectedResponses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidateUsername in usernameCandidates)
        {
            foreach (var candidateRealm in realmCandidates)
            {
                foreach (var candidateMethod in methodCandidates)
                {
                    foreach (var candidateUri in uriCandidates)
                    {
                        foreach (var encoding in passwordEncodings)
                        {
                            AddLegacyDigestResponses(
                                expectedResponses,
                                Md5Hex($"{candidateUsername}:{candidateRealm}:{password}", encoding),
                                nonce,
                                Md5Hex($"{candidateMethod}:{candidateUri}", Encoding.ASCII));
                        }
                    }
                }
            }
        }

        if (qopProvided)
        {
            var qopValue = qop!;
            if (!string.Equals(qop, "auth", StringComparison.OrdinalIgnoreCase))
            {
                return RtspAuthenticationResult.Failed("unsupported_digest_qop");
            }

            if (!parameters.TryGetValue("nc", out var nonceCount)
                || !parameters.TryGetValue("cnonce", out var clientNonce)
                || string.IsNullOrWhiteSpace(nonceCount)
                || string.IsNullOrWhiteSpace(clientNonce))
            {
                return RtspAuthenticationResult.Failed("missing_digest_qop_fields");
            }

            foreach (var candidateUsername in usernameCandidates)
            {
                foreach (var candidateRealm in realmCandidates)
                {
                    foreach (var candidateMethod in methodCandidates)
                    {
                        foreach (var candidateUri in uriCandidates)
                        {
                            foreach (var encoding in passwordEncodings)
                            {
                                AddQopDigestResponses(
                                    expectedResponses,
                                    Md5Hex($"{candidateUsername}:{candidateRealm}:{password}", encoding),
                                    nonce,
                                    nonceCount,
                                    clientNonce,
                                    qopValue,
                                    Md5Hex($"{candidateMethod}:{candidateUri}", Encoding.ASCII));
                            }
                        }
                    }
                }
            }
        }

        return expectedResponses.Any(expectedResponse => FixedTimeEqualsHex(expectedResponse, response))
            ? RtspAuthenticationResult.Success
            : RtspAuthenticationResult.Failed(
                qopProvided ? "digest_response_mismatch_qop" : "digest_response_mismatch",
                new Dictionary<string, object?>
                {
                    ["usernameLength"] = username.Length,
                    ["realmLength"] = requestRealm.Length,
                    ["nonceLength"] = nonce.Length,
                    ["uriLength"] = uri.Length,
                    ["requestUriLength"] = request.RequestUri.Length,
                    ["responseLength"] = response.Trim().Length,
                    ["hasQop"] = qopProvided,
                    ["hasNonceCount"] = parameters.ContainsKey("nc"),
                    ["hasClientNonce"] = parameters.ContainsKey("cnonce"),
                    ["usernameCandidateCount"] = usernameCandidates.Length,
                    ["realmCandidateCount"] = realmCandidates.Length,
                    ["uriCandidateCount"] = uriCandidates.Length,
                    ["methodCandidateCount"] = methodCandidates.Length,
                    ["encodingCandidateCount"] = passwordEncodings.Length,
                    ["intermediateDigestCaseCandidateCount"] = intermediateDigestCaseCandidateCount,
                    ["candidateCount"] = expectedResponses.Count
                });
    }

    private static void AddLegacyDigestResponses(HashSet<string> responses, string ha1, string nonce, string ha2)
    {
        responses.Add(Md5Hex($"{ha1}:{nonce}:{ha2}", Encoding.ASCII));
        responses.Add(Md5Hex($"{ha1.ToUpperInvariant()}:{nonce}:{ha2.ToUpperInvariant()}", Encoding.ASCII));
    }

    private static void AddQopDigestResponses(
        HashSet<string> responses,
        string ha1,
        string nonce,
        string nonceCount,
        string clientNonce,
        string qop,
        string ha2)
    {
        responses.Add(Md5Hex($"{ha1}:{nonce}:{nonceCount}:{clientNonce}:{qop}:{ha2}", Encoding.ASCII));
        responses.Add(Md5Hex($"{ha1.ToUpperInvariant()}:{nonce}:{nonceCount}:{clientNonce}:{qop}:{ha2.ToUpperInvariant()}", Encoding.ASCII));
    }

    private RtspAuthenticationResult AuthenticateBasic(string value)
    {
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(value.Trim()));
            var separator = decoded.IndexOf(':');
            var decodedPassword = separator >= 0 ? decoded[(separator + 1)..] : decoded;
            return FixedTimeEqualsText(password, decodedPassword)
                ? RtspAuthenticationResult.Success
                : RtspAuthenticationResult.Failed("basic_password_mismatch");
        }
        catch (FormatException)
        {
            return RtspAuthenticationResult.Failed("invalid_basic_authorization");
        }
    }

    private bool IsKnownFreshNonce(string nonce)
    {
        if (!nonces.TryGetValue(nonce, out var expiresAt))
        {
            return false;
        }

        if (expiresAt >= DateTimeOffset.UtcNow)
        {
            return true;
        }

        nonces.TryRemove(nonce, out _);
        return false;
    }

    private void CleanupExpiredNonces()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (nonce, expiresAt) in nonces)
        {
            if (expiresAt < now)
            {
                nonces.TryRemove(nonce, out _);
            }
        }
    }

    private static string CreateNonce()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool TrySplitScheme(string authorization, out string scheme, out string value)
    {
        var separator = authorization.IndexOf(' ');
        if (separator <= 0 || separator == authorization.Length - 1)
        {
            scheme = string.Empty;
            value = string.Empty;
            return false;
        }

        scheme = authorization[..separator].Trim();
        value = authorization[(separator + 1)..].Trim();
        return scheme.Length > 0 && value.Length > 0;
    }

    private static Dictionary<string, string> ParseParameters(string value)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        while (index < value.Length)
        {
            while (index < value.Length && (value[index] == ',' || char.IsWhiteSpace(value[index])))
            {
                index++;
            }

            var keyStart = index;
            while (index < value.Length && value[index] != '=' && value[index] != ',')
            {
                index++;
            }

            if (index >= value.Length || value[index] != '=')
            {
                while (index < value.Length && value[index] != ',')
                {
                    index++;
                }

                continue;
            }

            var key = value[keyStart..index].Trim();
            index++;

            string parameterValue;
            if (index < value.Length && value[index] == '"')
            {
                index++;
                var builder = new StringBuilder();
                while (index < value.Length)
                {
                    var current = value[index++];
                    if (current == '\\' && index < value.Length)
                    {
                        builder.Append(value[index++]);
                        continue;
                    }

                    if (current == '"')
                    {
                        break;
                    }

                    builder.Append(current);
                }

                parameterValue = builder.ToString();
            }
            else
            {
                var valueStart = index;
                while (index < value.Length && value[index] != ',')
                {
                    index++;
                }

                parameterValue = value[valueStart..index].Trim();
            }

            if (key.Length > 0)
            {
                parameters[key] = parameterValue;
            }
        }

        return parameters;
    }

    private static string Md5Hex(string value, Encoding encoding)
    {
        return Convert.ToHexString(MD5.HashData(encoding.GetBytes(value))).ToLowerInvariant();
    }

    private static string[] CreateDistinctCandidates(params string[] values)
    {
        return values.Where(static value => value is not null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool FixedTimeEqualsHex(string expectedHex, string actualHex)
    {
        var expected = Encoding.ASCII.GetBytes(expectedHex.ToLowerInvariant());
        var actual = Encoding.ASCII.GetBytes(actualHex.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static bool FixedTimeEqualsText(string expected, string actual)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static string EscapeQuotedValue(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    }
}
