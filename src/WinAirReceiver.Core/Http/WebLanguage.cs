// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace WinAirReceiver.Http;

public enum WebUiLanguage
{
    English,
    Chinese
}

public static class WebLanguage
{
    public static WebUiLanguage Detect(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TryDetectFromQuery(request.Query, out var queryLanguage))
        {
            return queryLanguage;
        }

        return DetectFromAcceptLanguage(request.GetHeader("Accept-Language"));
    }

    public static WebUiLanguage DetectFromAcceptLanguage(string? acceptLanguage)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguage))
        {
            return WebUiLanguage.English;
        }

        var bestZh = -1.0;
        var bestEn = -1.0;
        foreach (var rawItem in acceptLanguage.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawItem.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            var tag = parts[0];
            var quality = 1.0;
            for (var i = 1; i < parts.Length; i++)
            {
                if (parts[i].StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(parts[i][2..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
                {
                    quality = Math.Clamp(parsed, 0.0, 1.0);
                }
            }

            if (quality <= 0)
            {
                continue;
            }

            if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                bestZh = Math.Max(bestZh, quality);
            }
            else if (tag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                bestEn = Math.Max(bestEn, quality);
            }
        }

        return bestZh > 0 && bestZh >= bestEn ? WebUiLanguage.Chinese : WebUiLanguage.English;
    }

    private static bool TryDetectFromQuery(string query, out WebUiLanguage language)
    {
        language = WebUiLanguage.English;
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            if (!string.Equals(part[..equals], "lang", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = part[(equals + 1)..];
            if (value.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                language = WebUiLanguage.Chinese;
                return true;
            }

            if (value.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                language = WebUiLanguage.English;
                return true;
            }
        }

        return false;
    }
}
