// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

public static class HttpRouteLogSanitizer
{
    public static string Sanitize(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "/";
        }

        var queryStart = path.IndexOf('?');
        if (queryStart >= 0)
        {
            path = path[..queryStart];
        }

        if (path.Length == 0)
        {
            return "/";
        }

        if (path.Length > FileExchangeRouteParser.MaxRouteLength
            || path.Any(char.IsControl))
        {
            return "[invalid-route]";
        }

        if (path.StartsWith("/x/", StringComparison.Ordinal))
        {
            var segments = path.Split('/', StringSplitOptions.None);
            if (segments.Length > 3
                && string.Equals(segments[3], "files", StringComparison.Ordinal))
            {
                return "/x/{token}/files/{fileId}";
            }

            if (segments.Length > 3
                && string.Equals(segments[3], "preview", StringComparison.Ordinal))
            {
                return "/x/{token}/preview/{fileId}";
            }

            if (segments.Length > 3
                && string.Equals(segments[3], "upload", StringComparison.Ordinal))
            {
                return "/x/{token}/upload";
            }

            if (segments.Length > 3
                && string.Equals(segments[3], "messages", StringComparison.Ordinal))
            {
                return "/x/{token}/messages";
            }

            if (segments.Length > 3
                && string.Equals(segments[3], "state", StringComparison.Ordinal))
            {
                return "/x/{token}/state";
            }

            if (segments.Length > 3
                && string.Equals(segments[3], "bundle.zip", StringComparison.Ordinal))
            {
                return "/x/{token}/bundle.zip";
            }

            return "/x/{token}";
        }

        if (path.StartsWith("/exchange/join", StringComparison.Ordinal))
        {
            return "/exchange/join";
        }

        return path;
    }
}
