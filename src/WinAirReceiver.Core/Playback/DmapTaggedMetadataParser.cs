// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;

namespace WinAirReceiver.Playback;

public static class DmapTaggedMetadataParser
{
    private const int MaximumDepth = 8;

    public static bool TryParse(ReadOnlySpan<byte> payload, out NowPlayingMetadata metadata, out int tagCount, out string? error)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        tagCount = 0;
        error = null;

        if (!TryParseTags(payload, 0, values, ref tagCount, out error))
        {
            metadata = new NowPlayingMetadata(null, null, null, null, null);
            return false;
        }

        metadata = new NowPlayingMetadata(
            Get(values, "minm"),
            Get(values, "asar"),
            Get(values, "asal"),
            Get(values, "asgn"),
            Get(values, "ascp"));
        return true;
    }

    private static bool TryParseTags(
        ReadOnlySpan<byte> payload,
        int depth,
        Dictionary<string, string> values,
        ref int tagCount,
        out string? error)
    {
        error = null;
        if (depth > MaximumDepth)
        {
            error = "DMAP metadata nesting is too deep.";
            return false;
        }

        var offset = 0;
        while (offset < payload.Length)
        {
            if (payload.Length - offset < 8)
            {
                error = "DMAP tag header is truncated.";
                return false;
            }

            var tag = Encoding.ASCII.GetString(payload.Slice(offset, 4));
            var length = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(offset + 4, 4));
            offset += 8;

            if (length > payload.Length - offset)
            {
                error = $"DMAP tag {tag} length exceeds the remaining payload.";
                return false;
            }

            tagCount++;
            var data = payload.Slice(offset, checked((int)length));
            if (IsContainerTag(tag))
            {
                if (!TryParseTags(data, depth + 1, values, ref tagCount, out error))
                {
                    return false;
                }
            }
            else if (IsTextTag(tag))
            {
                values[tag] = DecodeText(data);
            }

            offset += checked((int)length);
        }

        return true;
    }

    private static bool IsContainerTag(string tag)
    {
        return string.Equals(tag, "mlit", StringComparison.Ordinal)
            || string.Equals(tag, "mdcl", StringComparison.Ordinal)
            || string.Equals(tag, "cmst", StringComparison.Ordinal);
    }

    private static bool IsTextTag(string tag)
    {
        return string.Equals(tag, "minm", StringComparison.Ordinal)
            || string.Equals(tag, "asar", StringComparison.Ordinal)
            || string.Equals(tag, "asal", StringComparison.Ordinal)
            || string.Equals(tag, "asgn", StringComparison.Ordinal)
            || string.Equals(tag, "ascp", StringComparison.Ordinal)
            || string.Equals(tag, "ascm", StringComparison.Ordinal);
    }

    private static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0').Trim();
    }

    private static string? Get(Dictionary<string, string> values, string key)
    {
        return values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    }
}
