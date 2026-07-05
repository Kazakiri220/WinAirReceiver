// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Rtsp;

internal static class RtspMessageWriter
{
    public static async Task WriteAsync(Stream stream, RtspRequest request, RtspResponse response, CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(response.Body);
        var builder = new StringBuilder();
        builder.Append("RTSP/1.0 ").Append(response.StatusCode).Append(' ').Append(response.ReasonPhrase).Append("\r\n");

        if (request.GetHeader("CSeq") is { Length: > 0 } cseq)
        {
            builder.Append("CSeq: ").Append(cseq).Append("\r\n");
        }

        builder.Append("Server: AirTunes/105.1\r\n");
        builder.Append("Audio-Jack-Status: connected; type=analog\r\n");

        foreach (var (name, value) in response.Headers)
        {
            builder.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        builder.Append("Content-Length: ").Append(bodyBytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
        builder.Append("\r\n");

        var headerBytes = Encoding.UTF8.GetBytes(builder.ToString());
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        if (bodyBytes.Length > 0)
        {
            await stream.WriteAsync(bodyBytes, cancellationToken).ConfigureAwait(false);
        }
    }
}