// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;

namespace WinAirReceiver.Http;

public static class FormUrlEncodedParser
{
    public const int MaxBodyBytes = 1024;
    public const int MaxDecodedFieldLength = 64;
    public const int MaxMessageBodyBytes = 96 * 1024;
    public const int MaxMessageCharacters = 16384;
    public const int MaxMessageUtf8Bytes = 32 * 1024;

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static bool TryParseJoinCode(ReadOnlySpan<byte> body, out string code)
    {
        code = string.Empty;
        if (body.Length == 0 || body.Length > MaxBodyBytes)
        {
            return false;
        }

        var foundCode = false;
        var fieldStart = 0;
        while (fieldStart < body.Length)
        {
            var relativeEnd = body[fieldStart..].IndexOf((byte)'&');
            var fieldEnd = relativeEnd < 0 ? body.Length : fieldStart + relativeEnd;
            if (fieldEnd <= fieldStart)
            {
                return false;
            }

            var field = body[fieldStart..fieldEnd];
            var equals = field.IndexOf((byte)'=');
            if (equals <= 0
                || !TryDecode(field[..equals], out var name)
                || !TryDecode(field[(equals + 1)..], out var value)
                || !string.Equals(name, "code", StringComparison.Ordinal)
                || foundCode
                || string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            foundCode = true;
            code = value;
            if (relativeEnd < 0)
            {
                break;
            }

            fieldStart = fieldEnd + 1;
            if (fieldStart >= body.Length)
            {
                return false;
            }
        }

        return foundCode;
    }

    public static bool TryParseMessageForm(ReadOnlySpan<byte> body, out string text)
    {
        text = string.Empty;
        if (body.Length == 0 || body.Length > MaxMessageBodyBytes)
        {
            return false;
        }

        var foundText = false;
        var rawText = string.Empty;
        var fieldStart = 0;
        while (fieldStart < body.Length)
        {
            var relativeEnd = body[fieldStart..].IndexOf((byte)'&');
            var fieldEnd = relativeEnd < 0 ? body.Length : fieldStart + relativeEnd;
            if (fieldEnd <= fieldStart)
            {
                return false;
            }

            var field = body[fieldStart..fieldEnd];
            var equals = field.IndexOf((byte)'=');
            if (equals <= 0
                || !TryDecodeBytes(field[..equals], MaxDecodedFieldLength, allowMultiline: false, out var name)
                || !string.Equals(name, "text", StringComparison.Ordinal)
                || foundText
                || !TryDecodeBytes(field[(equals + 1)..], MaxMessageCharacters * 2, allowMultiline: true, out rawText))
            {
                return false;
            }

            foundText = true;
            if (relativeEnd < 0)
            {
                break;
            }

            fieldStart = fieldEnd + 1;
            if (fieldStart >= body.Length)
            {
                return false;
            }
        }

        return foundText && TryNormalizeMessageText(rawText, out text);
    }

    public static bool TryParseMessageJson(ReadOnlySpan<byte> body, out string text)
    {
        text = string.Empty;
        if (body.Length == 0 || body.Length > MaxMessageBodyBytes)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!doc.RootElement.TryGetProperty("text", out var prop) || prop.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            return TryNormalizeMessageText(prop.GetString(), out text);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryNormalizeMessageText(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var sb = new StringBuilder(Math.Min(raw.Length, MaxMessageCharacters));
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '\r')
            {
                if (i + 1 < raw.Length && raw[i + 1] == '\n')
                {
                    i++;
                }

                sb.Append('\n');
                continue;
            }

            if (c is '\n' or '\t')
            {
                sb.Append(c);
                continue;
            }

            if (char.IsControl(c))
            {
                return false;
            }

            sb.Append(c);
        }

        var candidate = sb.ToString().Trim();
        if (candidate.Length == 0
            || candidate.Length > MaxMessageCharacters
            || Encoding.UTF8.GetByteCount(candidate) > MaxMessageUtf8Bytes)
        {
            return false;
        }

        normalized = candidate;
        return true;
    }

    private static bool TryDecode(ReadOnlySpan<byte> encoded, out string value)
    {
        return TryDecodeBytes(encoded, MaxDecodedFieldLength, allowMultiline: false, out value)
            && value.Length > 0;
    }

    private static bool TryDecodeBytes(ReadOnlySpan<byte> encoded, int maxChars, bool allowMultiline, out string value)
    {
        value = string.Empty;
        if (encoded.Length > MaxMessageBodyBytes)
        {
            return false;
        }

        var decoded = new byte[encoded.Length];
        var decodedLength = 0;
        for (var index = 0; index < encoded.Length; index++)
        {
            var current = encoded[index];
            if (current == (byte)'+')
            {
                decoded[decodedLength++] = (byte)' ';
                continue;
            }

            if (current == (byte)'%')
            {
                if (index + 2 >= encoded.Length
                    || !TryHex(encoded[index + 1], out var high)
                    || !TryHex(encoded[index + 2], out var low))
                {
                    return false;
                }

                decoded[decodedLength++] = (byte)((high << 4) | low);
                index += 2;
                continue;
            }

            decoded[decodedLength++] = current;
        }

        try
        {
            value = StrictUtf8.GetString(decoded, 0, decodedLength);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        if (value.Length > maxChars)
        {
            return false;
        }

        return allowMultiline
            ? value.All(static character => character is '\r' or '\n' or '\t' || !char.IsControl(character))
            : value.All(static character => !char.IsControl(character));
    }

    private static bool TryHex(byte value, out int result)
    {
        result = value switch
        {
            >= (byte)'0' and <= (byte)'9' => value - (byte)'0',
            >= (byte)'A' and <= (byte)'F' => value - (byte)'A' + 10,
            >= (byte)'a' and <= (byte)'f' => value - (byte)'a' + 10,
            _ => -1
        };
        return result >= 0;
    }
}
