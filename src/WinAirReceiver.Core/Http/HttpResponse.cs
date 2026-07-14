// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;

namespace WinAirReceiver.Http;

public sealed record HttpResponse(
    int StatusCode,
    string ReasonPhrase,
    IReadOnlyDictionary<string, string> Headers,
    byte[] Body)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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
}
