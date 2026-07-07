// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public sealed record RtspResponse(int StatusCode, string ReasonPhrase, IReadOnlyDictionary<string, string> Headers, string Body = "")
{
    public static RtspResponse Ok(IReadOnlyDictionary<string, string>? headers = null, string body = "")
    {
        return new RtspResponse(200, "OK", headers ?? new Dictionary<string, string>(), body);
    }

    public static RtspResponse Unauthorized(IReadOnlyDictionary<string, string>? headers = null)
    {
        return new RtspResponse(401, "Unauthorized", headers ?? new Dictionary<string, string>());
    }

    public static RtspResponse NotImplemented(IReadOnlyDictionary<string, string>? headers = null)
    {
        return new RtspResponse(501, "Not Implemented", headers ?? new Dictionary<string, string>());
    }
}
