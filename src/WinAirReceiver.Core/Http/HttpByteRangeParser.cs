// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace WinAirReceiver.Http;

public enum HttpByteRangeKind
{
    Full,
    Partial,
    Unsatisfiable
}

public readonly record struct HttpByteRangeResult(
    HttpByteRangeKind Kind,
    long Start,
    long End,
    long Length)
{
    public bool IsSatisfiable => Kind is HttpByteRangeKind.Full or HttpByteRangeKind.Partial;
}

public static class HttpByteRangeParser
{
    public static HttpByteRangeResult Parse(string? rangeHeader, long fileLength)
    {
        if (fileLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fileLength));
        }

        if (fileLength == 0 || rangeHeader is null)
        {
            return Full(fileLength);
        }

        var value = rangeHeader.Trim(' ', '\t');
        if (!value.StartsWith("bytes=", StringComparison.Ordinal)
            || value.Length == "bytes=".Length)
        {
            return Unsatisfiable();
        }

        var specification = value["bytes=".Length..];
        if (specification.Contains(',', StringComparison.Ordinal))
        {
            return Unsatisfiable();
        }

        var separator = specification.IndexOf('-');
        if (separator < 0 || separator != specification.LastIndexOf('-'))
        {
            return Unsatisfiable();
        }

        var left = specification[..separator];
        var right = specification[(separator + 1)..];
        if (left.Length == 0)
        {
            if (!TryParseNonNegative(right, out var suffixLength) || suffixLength == 0)
            {
                return Unsatisfiable();
            }

            var start = suffixLength >= fileLength ? 0 : checked(fileLength - suffixLength);
            return Partial(start, checked(fileLength - start));
        }

        if (!TryParseNonNegative(left, out var rangeStart) || rangeStart >= fileLength)
        {
            return Unsatisfiable();
        }

        var rangeEnd = fileLength - 1;
        if (right.Length > 0)
        {
            if (!TryParseNonNegative(right, out rangeEnd) || rangeEnd < rangeStart)
            {
                return Unsatisfiable();
            }

            rangeEnd = Math.Min(rangeEnd, fileLength - 1);
        }

        return Partial(rangeStart, checked(rangeEnd - rangeStart + 1));
    }

    private static bool TryParseNonNegative(string value, out long result)
    {
        result = 0;
        return value.Length > 0
            && value[0] != '+'
            && value[0] != '-'
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }

    private static HttpByteRangeResult Full(long fileLength) =>
        new(HttpByteRangeKind.Full, 0, fileLength == 0 ? -1 : fileLength - 1, fileLength);

    private static HttpByteRangeResult Partial(long start, long length) =>
        new(HttpByteRangeKind.Partial, start, checked(start + length - 1), length);

    private static HttpByteRangeResult Unsatisfiable() =>
        new(HttpByteRangeKind.Unsatisfiable, 0, -1, 0);
}
