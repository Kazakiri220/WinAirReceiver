// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WinAirReceiver.Http;

public static class FileExchangeSecrets
{
    public const int DirectTokenByteLength = 24;
    public const int DirectTokenLength = 32;
    public const int FileIdByteLength = 12;
    public const int FileIdLength = 16;
    public const int SessionIdByteLength = 16;
    public const int SessionIdLength = 22;
    public const int JoinCodeLength = 6;
    public const int MinJoinCodeLength = 4;
    public const int MaxJoinCodeLength = 12;
    public const int JoinCodeRandomByteLength = 7;
    public const string JoinCodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private const ulong JoinCodeValueMask = (1UL << 50) - 1;

    public static string GenerateDirectToken() =>
        EncodeBase64Url(RandomNumberGenerator.GetBytes(DirectTokenByteLength));

    public static string GenerateFileId() =>
        EncodeBase64Url(RandomNumberGenerator.GetBytes(FileIdByteLength));

    public static string GenerateSessionId() =>
        EncodeBase64Url(RandomNumberGenerator.GetBytes(SessionIdByteLength));

    public static string GenerateJoinCode() =>
        RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    public static string EncodeBase64Url(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string EncodeJoinCode(ReadOnlySpan<byte> randomBytes)
    {
        if (randomBytes.Length != JoinCodeRandomByteLength)
        {
            throw new ArgumentException($"Join-code input must contain exactly {JoinCodeRandomByteLength} bytes.", nameof(randomBytes));
        }

        ulong value = 0;
        foreach (var randomByte in randomBytes)
        {
            value = (value << 8) | randomByte;
        }

        return EncodeJoinCode(value >> 6);
    }

    public static string EncodeJoinCode(ulong randomBits)
    {
        if (randomBits > JoinCodeValueMask)
        {
            throw new ArgumentOutOfRangeException(nameof(randomBits), "Join-code input must contain at most 50 random bits.");
        }

        return string.Create(10, randomBits, static (destination, value) =>
        {
            for (var index = 0; index < destination.Length; index++)
            {
                var shift = (destination.Length - index - 1) * 5;
                destination[index] = JoinCodeAlphabet[(int)((value >> shift) & 0x1f)];
            }
        });
    }

    public static bool IsValidDirectToken(string? value) =>
        IsValidBase64Url(value, DirectTokenLength);

    public static bool IsValidFileId(string? value) =>
        IsValidBase64Url(value, FileIdLength);

    public static bool IsValidSessionId(string? value) =>
        IsValidBase64Url(value, SessionIdLength);

    public static bool IsValidJoinCode(string? value) =>
        TryNormalizeJoinCode(value, out _);

    public static bool TryNormalizeJoinCode(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length > FormUrlEncodedParser.MaxDecodedFieldLength)
        {
            return false;
        }

        Span<char> buffer = stackalloc char[MaxJoinCodeLength];
        var length = 0;
        foreach (var character in value)
        {
            if (character is ' ' or '-')
            {
                continue;
            }

            if (character > 0x7f || length == MaxJoinCodeLength)
            {
                return false;
            }

            var upper = char.ToUpperInvariant(character);
            if (!(upper is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            {
                return false;
            }

            buffer[length++] = upper;
        }

        if (length < MinJoinCodeLength)
        {
            return false;
        }

        normalized = new string(buffer[..length]);
        return true;
    }

    public static string FormatJoinCode(string value)
    {
        if (!TryNormalizeJoinCode(value, out var normalized))
        {
            throw new FormatException("The join code is not valid.");
        }

        return normalized;
    }

    public static bool AreJoinCodesEqual(string? left, string? right)
    {
        if (!TryNormalizeJoinCode(left, out var normalizedLeft)
            || !TryNormalizeJoinCode(right, out var normalizedRight))
        {
            return false;
        }

        Span<byte> leftBytes = stackalloc byte[MaxJoinCodeLength + 1];
        Span<byte> rightBytes = stackalloc byte[MaxJoinCodeLength + 1];
        leftBytes.Clear();
        rightBytes.Clear();
        Encoding.ASCII.GetBytes(normalizedLeft, leftBytes);
        Encoding.ASCII.GetBytes(normalizedRight, rightBytes);
        leftBytes[^1] = (byte)normalizedLeft.Length;
        rightBytes[^1] = (byte)normalizedRight.Length;
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static bool IsValidBase64Url(string? value, int expectedLength)
    {
        if (value is null || value.Length != expectedLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!((character is >= 'A' and <= 'Z')
                || (character is >= 'a' and <= 'z')
                || (character is >= '0' and <= '9')
                || character is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
