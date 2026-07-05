// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Rtsp;

internal static class RtspMessageReader
{
    public static async Task<RtspRequest?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new List<byte>(4096);
        var readBuffer = new byte[1024];
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(readBuffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return buffer.Count == 0 ? null : throw new RtspParseException("RTSP stream ended mid-request.");
            }

            buffer.AddRange(readBuffer.AsSpan(0, read).ToArray());
            headerEnd = IndexOfHeaderEnd(buffer);

            if (buffer.Count > 1024 * 1024)
            {
                throw new RtspParseException("RTSP request header is too large.");
            }
        }

        var headerText = Encoding.UTF8.GetString(buffer.Take(headerEnd).ToArray());
        var contentLength = GetContentLength(headerText);
        var totalLength = headerEnd + 4 + contentLength;

        while (buffer.Count < totalLength)
        {
            var read = await stream.ReadAsync(readBuffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new RtspParseException("RTSP stream ended mid-body.");
            }

            buffer.AddRange(readBuffer.AsSpan(0, read).ToArray());
        }

        return RtspRequestParser.Parse(buffer.Take(totalLength).ToArray());
    }

    private static int IndexOfHeaderEnd(List<byte> buffer)
    {
        for (var i = 0; i <= buffer.Count - 4; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static int GetContentLength(string headerText)
    {
        var lines = headerText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            if (string.Equals(line[..colon].Trim(), "Content-Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line[(colon + 1)..].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var length))
            {
                return length;
            }
        }

        return 0;
    }
}