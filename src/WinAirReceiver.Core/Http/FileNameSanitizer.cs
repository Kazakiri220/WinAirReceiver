// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WinAirReceiver.Http;

public static class FileNameSanitizer
{
    private const int MaxFileNameCharacters = 180;
    private static readonly char[] InvalidWindowsFileNameCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9"
    };

    public static string SanitizeOrGenerate(string? suggestedFileName)
    {
        return SanitizeOrGenerate(suggestedFileName, DateTimeOffset.Now, RandomNumberGenerator.GetInt32(0, 0x10000));
    }

    internal static string SanitizeOrGenerate(string? suggestedFileName, DateTimeOffset timestamp, int suffix)
    {
        var sanitized = Sanitize(suggestedFileName);
        return sanitized.Length == 0 ? Generate(timestamp, suffix) : sanitized;
    }

    internal static string SanitizeForPresentation(string? suggestedFileName)
    {
        return Sanitize(suggestedFileName);
    }

    private static string Sanitize(string? suggestedFileName)
    {
        if (string.IsNullOrWhiteSpace(suggestedFileName))
        {
            return string.Empty;
        }

        var basename = suggestedFileName.Replace('\\', '/');
        var slash = basename.LastIndexOf('/');
        if (slash >= 0)
        {
            basename = basename[(slash + 1)..];
        }

        basename = ReplaceUnsafeCharacters(basename).Trim().TrimEnd('.', ' ');
        while (basename.Contains("..", StringComparison.Ordinal))
        {
            basename = basename.Replace("..", ".", StringComparison.Ordinal);
        }

        basename = basename.Trim('.', ' ');
        if (basename.Length == 0)
        {
            return string.Empty;
        }

        var dot = basename.LastIndexOf('.');
        var stem = dot <= 0 ? basename : basename[..dot];
        var extension = dot <= 0 || dot == basename.Length - 1 ? ".bin" : basename[dot..];
        stem = stem.Trim('.', ' ');
        if (stem.Length == 0)
        {
            return string.Empty;
        }

        if (ReservedDeviceNames.Contains(stem))
        {
            stem = "_" + stem;
        }

        if (extension.Length == 0 || extension == ".")
        {
            extension = ".bin";
        }

        return TrimToMaxLength(stem, extension);
    }

    private static string ReplaceUnsafeCharacters(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (ShouldStripRune(rune))
            {
                continue;
            }

            if (IsInvalidFileNameRune(rune))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }

        return builder.ToString();
    }

    private static bool ShouldStripRune(Rune rune)
    {
        if (rune.Value <= char.MaxValue)
        {
            var c = (char)rune.Value;
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            return category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate;
        }

        return false;
    }

    private static bool IsInvalidFileNameRune(Rune rune)
    {
        return rune.Value <= char.MaxValue
            && InvalidWindowsFileNameCharacters.Contains((char)rune.Value);
    }

    private static string TrimToMaxLength(string stem, string extension)
    {
        if (stem.Length + extension.Length <= MaxFileNameCharacters)
        {
            return stem + extension;
        }

        var maxStemLength = Math.Max(1, MaxFileNameCharacters - extension.Length);
        var builder = new StringBuilder(maxStemLength);
        foreach (var rune in stem.EnumerateRunes())
        {
            if (builder.Length + rune.Utf16SequenceLength > maxStemLength)
            {
                break;
            }

            builder.Append(rune.ToString());
        }

        return builder + extension;
    }

    private static string Generate(DateTimeOffset timestamp, int suffix)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"upload-{timestamp:yyyyMMdd-HHmmss}-{suffix & 0xffff:x4}.bin");
    }
}
