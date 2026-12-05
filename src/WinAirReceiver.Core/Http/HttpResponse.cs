// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;

namespace WinAirReceiver.Http;

public sealed record HttpResponse(
    int StatusCode,
    string ReasonPhrase,
    IReadOnlyDictionary<string, string> Headers,
    byte[] Body) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private int disposed;

    internal IHttpResponseBody? StreamingBody { get; init; }

    internal bool SuppressBody { get; init; }

    public long ContentLength => StreamingBody?.Length ?? Body.LongLength;

    internal bool IsChunkedStreaming => StreamingBody is not null && StreamingBody.Length is null;

    public static HttpResponse Text(
        int statusCode,
        string reasonPhrase,
        string body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        responseHeaders["Content-Type"] = "text/plain; charset=utf-8";
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, Encoding.UTF8.GetBytes(body));
    }

    public static HttpResponse Html(
        int statusCode,
        string reasonPhrase,
        string body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        responseHeaders["Content-Type"] = "text/html; charset=utf-8";
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, Encoding.UTF8.GetBytes(body));
    }

    public static HttpResponse Json(
        int statusCode,
        string reasonPhrase,
        object body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        responseHeaders["Content-Type"] = "application/json; charset=utf-8";
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, JsonSerializer.SerializeToUtf8Bytes(body, JsonOptions));
    }

    public static HttpResponse Bytes(
        int statusCode,
        string reasonPhrase,
        string contentType,
        byte[] body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        responseHeaders["Content-Type"] = contentType;
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, body.ToArray());
    }

    public static HttpResponse Empty(
        int statusCode,
        string reasonPhrase,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, []);
    }

    public static HttpResponse Stream(
        int statusCode,
        string reasonPhrase,
        IReadOnlyDictionary<string, string>? headers,
        SharedFileReadLease lease,
        long start,
        long length,
        bool suppressBody = false)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, [])
        {
            StreamingBody = new FileSliceResponseBody(lease, start, length),
            SuppressBody = suppressBody
        };
    }

    internal static HttpResponse ChunkedStream(
        int statusCode,
        string reasonPhrase,
        IReadOnlyDictionary<string, string>? headers,
        IHttpResponseBody body,
        bool suppressBody = false)
    {
        ArgumentNullException.ThrowIfNull(body);
        var responseHeaders = headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        return new HttpResponse(statusCode, reasonPhrase, responseHeaders, [])
        {
            StreamingBody = body,
            SuppressBody = suppressBody
        };
    }

    public ValueTask DisposeAsync()
    {
        return Interlocked.Exchange(ref disposed, 1) == 0 && StreamingBody is not null
            ? StreamingBody.DisposeAsync()
            : ValueTask.CompletedTask;
    }
}
