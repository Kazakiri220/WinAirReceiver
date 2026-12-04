// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinAirReceiver.Diagnostics;

public static class SensitiveLogRedactor
{
    public const string RedactedValue = "[redacted]";
    private const int MaxDepth = 16;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex AuthorizationHeaderRegex = new(
        @"(?im)(\bauthorization\s*:\s*)([^\r\n]+)",
        RegexOptions.Compiled);
    private static readonly Regex WwwAuthenticateHeaderRegex = new(
        @"(?im)(\bwww-authenticate\s*:\s*)([^\r\n]+)",
        RegexOptions.Compiled);
    private static readonly Regex DigestParameterRegex = new(
        @"(?i)\b(nonce|cnonce|response)\s*=\s*(""[^""]*""|[^,\s]+)",
        RegexOptions.Compiled);
    private static readonly Regex PasswordAssignmentRegex = new(
        @"(?i)\b(password|passcode|passphrase)\s*[:=]\s*(""[^""]*""|[^,\s;]+)",
        RegexOptions.Compiled);

    public static StructuredLogEvent Redact(StructuredLogEvent logEvent)
    {
        return logEvent with
        {
            Details = RedactDetails(logEvent.Details)
        };
    }

    public static IReadOnlyDictionary<string, object?> RedactDetails(IReadOnlyDictionary<string, object?> details)
    {
        return RedactDictionary(details, depth: 0);
    }

    public static string RedactJsonLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return line;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var redacted = RedactJsonElement(null, document.RootElement, depth: 0);
            return JsonSerializer.Serialize(redacted, JsonOptions);
        }
        catch (JsonException)
        {
            return RedactSensitiveText(line);
        }
    }

    public static string RedactText(string value)
    {
        return RedactSensitiveText(value);
    }

    private static Dictionary<string, object?> RedactDictionary(IReadOnlyDictionary<string, object?> details, int depth)
    {
        var redacted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in details)
        {
            redacted[key] = RedactValue(key, value, depth + 1);
        }

        return redacted;
    }

    private static object? RedactValue(string? key, object? value, int depth)
    {
        if (value is null)
        {
            return null;
        }

        if (IsSensitiveKey(key))
        {
            return RedactedValue;
        }

        if (depth > MaxDepth)
        {
            return "[redacted-depth-limit]";
        }

        return value switch
        {
            string stringValue => RedactSensitiveText(stringValue),
            JsonElement jsonElement => RedactJsonElement(key, jsonElement, depth + 1),
            IReadOnlyDictionary<string, object?> dictionary => RedactDictionary(dictionary, depth + 1),
            IDictionary dictionary => RedactDictionary(dictionary, depth + 1),
            IEnumerable enumerable when value is not string => RedactEnumerable(enumerable, depth + 1),
            _ => value
        };
    }

    private static object? RedactJsonElement(string? key, JsonElement element, int depth)
    {
        if (IsSensitiveKey(key))
        {
            return element.ValueKind == JsonValueKind.Null ? null : RedactedValue;
        }

        if (depth > MaxDepth)
        {
            return "[redacted-depth-limit]";
        }

        return element.ValueKind switch
        {
            JsonValueKind.Object => RedactJsonObject(element, depth + 1),
            JsonValueKind.Array => element.EnumerateArray()
                .Select(item => RedactJsonElement(null, item, depth + 1))
                .ToArray(),
            JsonValueKind.String => RedactSensitiveText(element.GetString() ?? string.Empty),
            JsonValueKind.Number when element.TryGetInt64(out var longValue) => longValue,
            JsonValueKind.Number when element.TryGetDouble(out var doubleValue) => doubleValue,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }

    private static Dictionary<string, object?> RedactJsonObject(JsonElement element, int depth)
    {
        var redacted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            redacted[property.Name] = RedactJsonElement(property.Name, property.Value, depth + 1);
        }

        return redacted;
    }

    private static Dictionary<string, object?> RedactDictionary(IDictionary dictionary, int depth)
    {
        var redacted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in dictionary)
        {
            var key = entry.Key?.ToString() ?? string.Empty;
            redacted[key] = RedactValue(key, entry.Value, depth + 1);
        }

        return redacted;
    }

    private static object?[] RedactEnumerable(IEnumerable enumerable, int depth)
    {
        var redacted = new List<object?>();
        foreach (var value in enumerable)
        {
            redacted.Add(RedactValue(null, value, depth + 1));
        }

        return redacted.ToArray();
    }

    private static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var normalized = NormalizeKey(key);
        if (IsSafeDiagnosticKey(normalized))
        {
            return false;
        }

        if (normalized.Contains("password", StringComparison.Ordinal)
            || normalized.Contains("passcode", StringComparison.Ordinal)
            || normalized.Contains("passphrase", StringComparison.Ordinal)
            || normalized.Contains("authorization", StringComparison.Ordinal)
            || normalized.Contains("wwwauthenticate", StringComparison.Ordinal)
            || normalized.Contains("secret", StringComparison.Ordinal)
            || normalized.Contains("token", StringComparison.Ordinal))
        {
            return true;
        }

        return normalized is "nonce"
            or "cnonce"
            or "clientnonce"
            or "servernonce"
            or "digest"
            or "digestresponse"
            or "response"
            or "rsaaeskey"
            or "aeskey"
            or "aesiv"
            or "raopkey"
            or "raopkeyfile"
            or "raopkeypath"
            or "raopprivatekey"
            or "privatekey"
            or "privatekeyblob"
            or "keyblob"
            or "keyfile"
            or "keypath"
            or "keymaterial"
            or "applechallenge"
            or "appleresponse"
            or "dacpid"
            or "activeremote"
            or "code"
            or "joincode"
            or "fileid"
            or "sessionid"
            or "shareurl"
            or "directurl"
            or "filepath"
            or "fullpath"
            or "filename"
            or "displayname"
            or "messagetext"
            or "clipboardtext"
            or "sharedtext";
    }

    private static bool IsSafeDiagnosticKey(string normalized)
    {
        return normalized.StartsWith("has", StringComparison.Ordinal)
            || normalized.EndsWith("length", StringComparison.Ordinal)
            || normalized.EndsWith("count", StringComparison.Ordinal)
            || normalized.EndsWith("candidatecount", StringComparison.Ordinal)
            || normalized.EndsWith("bytes", StringComparison.Ordinal)
            || normalized.EndsWith("bytecount", StringComparison.Ordinal)
            || normalized.EndsWith("configured", StringComparison.Ordinal)
            || normalized.EndsWith("enabled", StringComparison.Ordinal)
            || normalized.EndsWith("ready", StringComparison.Ordinal)
            || normalized.EndsWith("present", StringComparison.Ordinal);
    }

    private static string NormalizeKey(string key)
    {
        var normalized = new char[key.Length];
        var length = 0;
        foreach (var c in key)
        {
            if (char.IsLetterOrDigit(c))
            {
                normalized[length++] = char.ToLowerInvariant(c);
            }
        }

        return new string(normalized, 0, length);
    }

    private static string RedactSensitiveText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (ContainsSecretPath(value) || LooksLikePrivateKeyMaterial(value))
        {
            return RedactedValue;
        }

        var redacted = AuthorizationHeaderRegex.Replace(value, "$1" + RedactedValue);
        redacted = WwwAuthenticateHeaderRegex.Replace(redacted, "$1" + RedactedValue);
        redacted = DigestParameterRegex.Replace(redacted, match => $"{match.Groups[1].Value}={RedactedValue}");
        redacted = PasswordAssignmentRegex.Replace(redacted, match => $"{match.Groups[1].Value}={RedactedValue}");
        return redacted;
    }

    private static bool ContainsSecretPath(string value)
    {
        return value.Contains(".secrets", StringComparison.OrdinalIgnoreCase)
            || value.Contains("raop-key.b64", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikePrivateKeyMaterial(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Contains("BEGIN PRIVATE KEY", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("BEGIN RSA PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.Length < 160)
        {
            return false;
        }

        var base64Chars = 0;
        foreach (var c in trimmed)
        {
            if (char.IsLetterOrDigit(c) || c is '+' or '/' or '=' or '\r' or '\n')
            {
                base64Chars++;
            }
        }

        return base64Chars >= trimmed.Length * 0.95;
    }
}
