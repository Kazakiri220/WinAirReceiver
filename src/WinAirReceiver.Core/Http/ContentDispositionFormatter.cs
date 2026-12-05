// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Http;

public static class ContentDispositionFormatter
{
    public static string Format(string? displayName) =>
        FormatWithType("attachment", displayName);

    public static string FormatInline(string? displayName) =>
        FormatWithType("inline", displayName);

    private static string FormatWithType(string dispositionType, string? displayName)
    {
        var safeName = FileNameSanitizer.SanitizeForPresentation(displayName);
        if (safeName.Length == 0)
        {
            safeName = "download";
        }

        var fallback = CreateAsciiFallback(safeName);
        return $"{dispositionType}; filename=\"{fallback}\"; filename*=UTF-8''{Encode5987(safeName)}";
    }

    private static string CreateAsciiFallback(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value is >= 0x21 and <= 0x7e)
            {
                var character = (char)rune.Value;
                builder.Append(character is '"' or '\\' ? '_' : character);
            }
            else
            {
                builder.Append('_');
            }
        }

        var fallback = builder.ToString().Trim(' ', '.');
        return fallback.Length == 0 || fallback.All(static character => character is '_' or '-')
            ? "download"
            : fallback;
    }

    private static string Encode5987(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var byteValue in Encoding.UTF8.GetBytes(value))
        {
            if (IsAttrChar(byteValue))
            {
                builder.Append((char)byteValue);
            }
            else
            {
                builder.Append('%');
                builder.Append(byteValue.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    private static bool IsAttrChar(byte value)
    {
        return value is >= (byte)'a' and <= (byte)'z'
            or >= (byte)'A' and <= (byte)'Z'
            or >= (byte)'0' and <= (byte)'9'
            or (byte)'!'
            or (byte)'#'
            or (byte)'$'
            or (byte)'&'
            or (byte)'+'
            or (byte)'-'
            or (byte)'.'
            or (byte)'^'
            or (byte)'_'
            or (byte)'`'
            or (byte)'|'
            or (byte)'~';
    }
}
