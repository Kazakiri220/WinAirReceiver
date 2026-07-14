// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

public sealed class HttpRequest
{
    public HttpRequest(
        string method,
        string target,
        string path,
        string query,
        string version,
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        byte[] bodyPrefix)
    {
        Method = method;
        Target = target;
        Path = path;
        Query = query;
        Version = version;
        Headers = headers;
        BodyPrefix = bodyPrefix;
    }

    public string Method { get; }

    public string Target { get; }

    public string Path { get; }

    public string Query { get; }

    public string Version { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; }

    public byte[] BodyPrefix { get; }

    public IReadOnlyList<string> GetHeaderValues(string name)
    {
        return Headers.TryGetValue(name, out var values) ? values : Array.Empty<string>();
    }

    public string? GetHeader(string name)
    {
        var values = GetHeaderValues(name);
        return values.Count == 0 ? null : values[0];
    }
}
