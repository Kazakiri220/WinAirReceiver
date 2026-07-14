// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Http;

public static class MultipartFormReader
{
    public const int DefaultMaxPartHeaderBytes = 16 * 1024;
    public const long DefaultMaxNonFilePartBytes = 64 * 1024;
    private const int MaxBoundaryBytes = 200;
    private const int MaxBoundaryLineBytes = MaxBoundaryBytes + 8;

    public static async Task<MultipartFormReadResult> ReadFirstFileAsync(
        Stream content,
        string contentType,
        Stream destination,
        long maxFileBytes,
        CancellationToken cancellationToken,
        int maxPartHeaderBytes = DefaultMaxPartHeaderBytes,
        long maxNonFilePartBytes = DefaultMaxNonFilePartBytes)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(contentType);
        ArgumentNullException.ThrowIfNull(destination);
        if (maxFileBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileBytes), "Multipart file size limit cannot be negative.");
        }

        if (maxPartHeaderBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPartHeaderBytes), "Multipart part header limit must be positive.");
        }

        if (maxNonFilePartBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxNonFilePartBytes), "Multipart non-file part limit cannot be negative.");
        }

        var boundary = ParseBoundary(contentType);
        var reader = new MultipartByteReader(content);
        var firstLine = await ReadAsciiLineAsync(reader, MaxBoundaryLineBytes, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(firstLine, "--" + boundary, StringComparison.Ordinal))
        {
            throw new MultipartFormParseException("Multipart body did not start with the expected boundary.");
        }

        MultipartFilePart? firstFile = null;
        var finalBoundaryReached = false;
        var additionalFilePartEncountered = false;

        while (!finalBoundaryReached)
        {
            var headers = await ReadPartHeadersAsync(reader, maxPartHeaderBytes, cancellationToken).ConfigureAwait(false);
            var part = MultipartPartHeaders.From(headers);
            if (part.FileName is not null)
            {
                if (firstFile is not null)
                {
                    additionalFilePartEncountered = true;
                    break;
                }

                var suggestedFileName = FileNameSanitizer.SanitizeOrGenerate(part.FileName);
                var body = await ReadPartBodyUntilBoundaryAsync(
                    reader,
                    boundary,
                    destination,
                    maxFileBytes,
                    cancellationToken).ConfigureAwait(false);
                firstFile = new MultipartFilePart(part.Name, suggestedFileName, part.ContentType, body.BytesWritten);
                finalBoundaryReached = body.FinalBoundaryReached;
                continue;
            }

            var skipped = await ReadPartBodyUntilBoundaryAsync(
                reader,
                boundary,
                destination: null,
                maxPartBytes: maxNonFilePartBytes,
                cancellationToken).ConfigureAwait(false);
            finalBoundaryReached = skipped.FinalBoundaryReached;
        }

        if (firstFile is null)
        {
            throw new MultipartFormParseException("Multipart body did not contain a file part.");
        }

        return new MultipartFormReadResult(firstFile, additionalFilePartEncountered, finalBoundaryReached);
    }

    private static string ParseBoundary(string contentType)
    {
        var parameters = ParseSemicolonParameters(contentType, out var mediaType);
        if (!string.Equals(mediaType, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            throw new MultipartFormParseException("Content-Type is not multipart/form-data.");
        }

        if (!parameters.TryGetValue("boundary", out var boundary) || string.IsNullOrWhiteSpace(boundary))
        {
            throw new MultipartFormParseException("Multipart boundary is missing.");
        }

        if (boundary.Length > MaxBoundaryBytes
            || boundary.Any(static c => c is '\r' or '\n')
            || boundary.StartsWith("--", StringComparison.Ordinal))
        {
            throw new MultipartFormParseException("Multipart boundary is invalid.");
        }

        return boundary;
    }

    private static async Task<IReadOnlyDictionary<string, string>> ReadPartHeadersAsync(
        MultipartByteReader reader,
        int maxPartHeaderBytes,
        CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var totalBytes = 0;
        while (true)
        {
            var line = await ReadAsciiLineAsync(reader, maxPartHeaderBytes - totalBytes, cancellationToken).ConfigureAwait(false);
            totalBytes += line.Length + 2;
            if (totalBytes > maxPartHeaderBytes)
            {
                throw new MultipartFormParseException("Multipart part headers are too large.");
            }

            if (line.Length == 0)
            {
                return headers;
            }

            if (char.IsWhiteSpace(line[0]))
            {
                throw new MultipartFormParseException("Multipart folded part headers are not supported.");
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                throw new MultipartFormParseException("Multipart part header is malformed.");
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Length == 0)
            {
                throw new MultipartFormParseException("Multipart part header name is empty.");
            }

            headers[name] = value;
        }
    }

    private static async Task<PartBodyReadResult> ReadPartBodyUntilBoundaryAsync(
        MultipartByteReader reader,
        string boundary,
        Stream? destination,
        long maxPartBytes,
        CancellationToken cancellationToken)
    {
        var delimiter = Encoding.ASCII.GetBytes("\r\n--" + boundary);
        var pending = new List<byte>(delimiter.Length + 1);
        var output = new byte[8192];
        var outputCount = 0;
        long bytesWritten = 0;

        while (true)
        {
            var value = await reader.ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (value < 0)
            {
                throw new MultipartFormParseException("Multipart body ended before the final boundary.");
            }

            pending.Add((byte)value);
            while (!IsPrefix(delimiter, pending))
            {
                EmitByte(pending[0]);
                pending.RemoveAt(0);
            }

            if (pending.Count == delimiter.Length)
            {
                if (outputCount > 0 && destination is not null)
                {
                    await destination.WriteAsync(output.AsMemory(0, outputCount), cancellationToken).ConfigureAwait(false);
                }

                var final = await ReadBoundarySuffixAsync(reader, cancellationToken).ConfigureAwait(false);
                return new PartBodyReadResult(bytesWritten, final);
            }
        }

        void EmitByte(byte value)
        {
            if (bytesWritten == maxPartBytes)
            {
                throw new MultipartFormParseException("Multipart part body is too large.");
            }

            bytesWritten++;
            if (destination is null)
            {
                return;
            }

            output[outputCount++] = value;
            if (outputCount == output.Length)
            {
                destination.Write(output, 0, outputCount);
                outputCount = 0;
            }
        }
    }

    private static async Task<bool> ReadBoundarySuffixAsync(MultipartByteReader reader, CancellationToken cancellationToken)
    {
        var line = await ReadAsciiLineAsync(reader, MaxBoundaryLineBytes, cancellationToken).ConfigureAwait(false);
        return line switch
        {
            "" => false,
            "--" => true,
            _ => throw new MultipartFormParseException("Multipart boundary suffix is malformed.")
        };
    }

    private static bool IsPrefix(byte[] value, List<byte> candidate)
    {
        if (candidate.Count > value.Length)
        {
            return false;
        }

        for (var i = 0; i < candidate.Count; i++)
        {
            if (candidate[i] != value[i])
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<string> ReadAsciiLineAsync(
        MultipartByteReader reader,
        int maxLineBytes,
        CancellationToken cancellationToken)
    {
        if (maxLineBytes <= 0)
        {
            throw new MultipartFormParseException("Multipart line is too large.");
        }

        var bytes = new List<byte>(Math.Min(maxLineBytes, 256));
        while (true)
        {
            var value = await reader.ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (value < 0)
            {
                throw new MultipartFormParseException("Multipart body ended mid-line.");
            }

            if (value == '\n')
            {
                if (bytes.Count > 0 && bytes[^1] == '\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add((byte)value);
            if (bytes.Count > maxLineBytes)
            {
                throw new MultipartFormParseException("Multipart line is too large.");
            }
        }
    }

    private static Dictionary<string, string> ParseSemicolonParameters(string value, out string firstSegment)
    {
        var segments = SplitSemicolonSegments(value);
        firstSegment = segments.Count == 0 ? string.Empty : segments[0].Trim();
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var segment in segments.Skip(1))
        {
            var equals = segment.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var name = segment[..equals].Trim();
            var parameterValue = Unquote(segment[(equals + 1)..].Trim());
            if (name.Length > 0)
            {
                parameters[name] = parameterValue;
            }
        }

        return parameters;
    }

    private static List<string> SplitSemicolonSegments(string value)
    {
        var segments = new List<string>();
        var start = 0;
        var inQuote = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '"' && (i == 0 || value[i - 1] != '\\'))
            {
                inQuote = !inQuote;
            }
            else if (value[i] == ';' && !inQuote)
            {
                segments.Add(value[start..i]);
                start = i + 1;
            }
        }

        segments.Add(value[start..]);
        return segments;
    }

    private static string Unquote(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
        {
            return value;
        }

        var inner = value[1..^1];
        return inner.Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);
    }

    private static string? DecodeExtendedFilename(string value)
    {
        var first = value.IndexOf('\'');
        var second = first < 0 ? -1 : value.IndexOf('\'', first + 1);
        if (first <= 0 || second < 0)
        {
            return null;
        }

        var charset = value[..first];
        if (!string.Equals(charset, "utf-8", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return Uri.UnescapeDataString(value[(second + 1)..]);
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    private sealed class MultipartByteReader(Stream stream)
    {
        private readonly byte[] buffer = new byte[4096];
        private int offset;
        private int count;

        public async ValueTask<int> ReadByteAsync(CancellationToken cancellationToken)
        {
            if (offset >= count)
            {
                count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                offset = 0;
                if (count == 0)
                {
                    return -1;
                }
            }

            return buffer[offset++];
        }
    }

    private sealed record MultipartPartHeaders(string? Name, string? FileName, string? ContentType)
    {
        public static MultipartPartHeaders From(IReadOnlyDictionary<string, string> headers)
        {
            headers.TryGetValue("Content-Disposition", out var disposition);
            headers.TryGetValue("Content-Type", out var contentType);
            if (disposition is null)
            {
                return new MultipartPartHeaders(null, null, contentType);
            }

            var parameters = ParseSemicolonParameters(disposition, out var dispositionType);
            if (!string.Equals(dispositionType, "form-data", StringComparison.OrdinalIgnoreCase))
            {
                return new MultipartPartHeaders(null, null, contentType);
            }

            parameters.TryGetValue("name", out var name);
            parameters.TryGetValue("filename", out var filename);
            if (parameters.TryGetValue("filename*", out var extendedFilename))
            {
                filename = DecodeExtendedFilename(extendedFilename) ?? filename;
            }

            filename = string.IsNullOrWhiteSpace(filename) ? null : filename;
            return new MultipartPartHeaders(name, filename, contentType);
        }
    }

    private sealed record PartBodyReadResult(long BytesWritten, bool FinalBoundaryReached);
}

public sealed record MultipartFilePart(
    string? FieldName,
    string SuggestedFileName,
    string? ContentType,
    long BytesWritten);

public sealed record MultipartFormReadResult(
    MultipartFilePart File,
    bool AdditionalFilePartEncountered,
    bool FinalBoundaryReached);
