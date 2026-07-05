// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Rtsp;

public static class RtspRequestParser
{
    public static RtspRequest Parse(ReadOnlySpan<byte> bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);
        return Parse(text);
    }

    public static RtspRequest Parse(string text)
    {
        var headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var separatorLength = 4;

        if (headerEnd < 0)
        {
            headerEnd = text.IndexOf("\n\n", StringComparison.Ordinal);
            separatorLength = 2;
        }

        var headerText = headerEnd >= 0 ? text[..headerEnd] : text;
        var body = headerEnd >= 0 ? text[(headerEnd + separatorLength)..] : string.Empty;
        var lines = headerText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            throw new RtspParseException("RTSP request line is missing.");
        }

        var requestLine = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 3)
        {
            throw new RtspParseException($"Invalid RTSP request line: {lines[0]}");
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                throw new RtspParseException($"Invalid RTSP header line: {line}");
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            headers[name] = value;
        }

        return new RtspRequest(requestLine[0], requestLine[1], requestLine[2], headers, body);
    }
}