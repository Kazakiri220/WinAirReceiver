// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Http;

public static class HttpMessageReader
{
    internal const int MaxHeaderBytes = 64 * 1024;
    internal static readonly TimeSpan DefaultRequestReadTimeout = TimeSpan.FromSeconds(30);

    public static async Task<HttpRequest?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken,
        TimeSpan? requestReadTimeout = null)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = new List<byte>(4096);
        var readBuffer = new byte[1024];
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await ReadChunkAsync(stream, readBuffer, timeoutSource, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return buffer.Count == 0 ? null : throw new HttpParseException("HTTP stream ended mid-request.");
            }

            if (buffer.Count == 0)
            {
                timeoutSource.CancelAfter(requestReadTimeout ?? DefaultRequestReadTimeout);
            }

            buffer.AddRange(readBuffer.AsSpan(0, read).ToArray());
            if (buffer.Count > MaxHeaderBytes)
            {
                throw new HttpParseException("HTTP request header is too large.");
            }

            headerEnd = IndexOfHeaderEnd(buffer);
        }

        var headerText = Encoding.ASCII.GetString(buffer.Take(headerEnd).ToArray());
        var bodyPrefix = buffer.Skip(headerEnd + 4).ToArray();
        return Parse(headerText, bodyPrefix);
    }

    private static async Task<int> ReadChunkAsync(
        Stream stream,
        byte[] readBuffer,
        CancellationTokenSource timeoutSource,
        CancellationToken cancellationToken)
    {
        try
        {
            return await stream.ReadAsync(readBuffer, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpParseException("HTTP request read timed out.");
        }
    }

    private static HttpRequest Parse(string headerText, byte[] bodyPrefix)
    {
        var lines = headerText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            throw new HttpParseException("HTTP request line is missing.");
        }

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 3)
        {
            throw new HttpParseException("HTTP request line is malformed.");
        }

        var method = requestLine[0].Trim();
        var target = requestLine[1].Trim();
        var version = requestLine[2].Trim();
        if (!version.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpParseException("HTTP version is malformed.");
        }

        var headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0)
            {
                continue;
            }

            if (char.IsWhiteSpace(line[0]))
            {
                throw new HttpParseException("HTTP folded headers are not supported.");
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                throw new HttpParseException("HTTP header line is malformed.");
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Length == 0)
            {
                throw new HttpParseException("HTTP header name is empty.");
            }

            if (!headers.TryGetValue(name, out var values))
            {
                values = [];
                headers[name] = values;
            }

            values.Add(value);
        }

        var (path, query) = SplitTarget(target);
        return new HttpRequest(
            method,
            target,
            path,
            query,
            version,
            headers.ToDictionary(
                static pair => pair.Key,
                static pair => (IReadOnlyList<string>)pair.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase),
            bodyPrefix);
    }

    private static (string Path, string Query) SplitTarget(string target)
    {
        var origin = target;
        if (Uri.TryCreate(target, UriKind.Absolute, out var absoluteUri))
        {
            origin = absoluteUri.PathAndQuery;
        }

        var question = origin.IndexOf('?');
        var path = question < 0 ? origin : origin[..question];
        var query = question < 0 ? string.Empty : origin[(question + 1)..];
        return (string.IsNullOrWhiteSpace(path) ? "/" : path, query);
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
}
