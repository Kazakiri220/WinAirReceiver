// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

public enum FileExchangeRouteKind
{
    Join,
    Page,
    State,
    Messages,
    Bundle,
    Preview,
    File,
    Upload
}

public readonly record struct FileExchangeRoute(
    FileExchangeRouteKind Kind,
    string? Token,
    string? FileId,
    string? PresentationName);

public static class FileExchangeRouteParser
{
    public const int MaxRouteLength = 4096;

    public static bool TryParse(string? method, string? path, out FileExchangeRoute route)
    {
        route = default;
        if (string.IsNullOrEmpty(method)
            || !TryParsePath(path, out route))
        {
            return false;
        }

        return IsMethodAllowed(route.Kind, method);
    }

    public static bool TryParsePath(string? path, out FileExchangeRoute route)
    {
        route = default;
        if (string.IsNullOrEmpty(path)
            || path.Length > MaxRouteLength
            || ContainsControlCharacter(path))
        {
            return false;
        }

        if (string.Equals(path, "/exchange/join", StringComparison.Ordinal))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.Join, null, null, null);
            return true;
        }

        if (!path.StartsWith("/x/", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = path.Split('/', StringSplitOptions.None);
        if (segments.Length < 4
            || !string.IsNullOrEmpty(segments[0])
            || !string.Equals(segments[1], "x", StringComparison.Ordinal)
            || !FileExchangeSecrets.IsValidDirectToken(segments[2]))
        {
            return false;
        }

        var token = segments[2];
        if (segments.Length == 4
            && string.IsNullOrEmpty(segments[3]))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.Page, token, null, null);
            return true;
        }

        if (segments.Length == 4
            && string.Equals(segments[3], "upload", StringComparison.Ordinal))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.Upload, token, null, null);
            return true;
        }

        if (segments.Length == 4
            && string.Equals(segments[3], "state", StringComparison.Ordinal))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.State, token, null, null);
            return true;
        }

        if (segments.Length == 4
            && string.Equals(segments[3], "messages", StringComparison.Ordinal))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.Messages, token, null, null);
            return true;
        }

        if (segments.Length == 4
            && string.Equals(segments[3], "bundle.zip", StringComparison.Ordinal))
        {
            route = new FileExchangeRoute(FileExchangeRouteKind.Bundle, token, null, null);
            return true;
        }

        if (segments.Length != 6
            || !(string.Equals(segments[3], "files", StringComparison.Ordinal)
                || string.Equals(segments[3], "preview", StringComparison.Ordinal))
            || !FileExchangeSecrets.IsValidFileId(segments[4])
            || !IsValidPresentationName(segments[5], out var presentationName))
        {
            return false;
        }

        var kind = string.Equals(segments[3], "preview", StringComparison.Ordinal)
            ? FileExchangeRouteKind.Preview
            : FileExchangeRouteKind.File;
        route = new FileExchangeRoute(kind, token, segments[4], presentationName);
        return true;
    }

    public static string AllowedMethods(FileExchangeRouteKind kind)
    {
        return kind switch
        {
            FileExchangeRouteKind.Join => "POST",
            FileExchangeRouteKind.Page => "GET",
            FileExchangeRouteKind.State => "GET",
            FileExchangeRouteKind.Messages => "POST",
            FileExchangeRouteKind.Bundle => "GET, HEAD",
            FileExchangeRouteKind.Preview => "GET, HEAD",
            FileExchangeRouteKind.File => "GET, HEAD",
            FileExchangeRouteKind.Upload => "POST",
            _ => string.Empty
        };
    }

    private static bool IsMethodAllowed(FileExchangeRouteKind kind, string method)
    {
        return kind switch
        {
            FileExchangeRouteKind.Join => string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.Page => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.State => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.Messages => string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.Bundle => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.Preview => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.File => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase),
            FileExchangeRouteKind.Upload => string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool IsValidPresentationName(string value, out string decoded)
    {
        decoded = string.Empty;
        if (string.IsNullOrEmpty(value)
            || string.Equals(value, ".", StringComparison.Ordinal)
            || string.Equals(value, "..", StringComparison.Ordinal))
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character is '/' or '\\' or '?' or '#')
            {
                return false;
            }

            if (character == '%')
            {
                if (index + 2 >= value.Length
                    || !IsHex(value[index + 1])
                    || !IsHex(value[index + 2]))
                {
                    return false;
                }

                index += 2;
            }
        }

        try
        {
            decoded = Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(decoded)
            || string.Equals(decoded, ".", StringComparison.Ordinal)
            || string.Equals(decoded, "..", StringComparison.Ordinal)
            || LooksLikeDrivePath(decoded))
        {
            return false;
        }

        foreach (var character in decoded)
        {
            if (character is '/' or '\\' or '?' or '#'
                || char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsControlCharacter(string value)
    {
        return value.Any(char.IsControl);
    }

    private static bool LooksLikeDrivePath(string value)
    {
        return value.Length >= 2
            && ((value[0] is >= 'A' and <= 'Z') || (value[0] is >= 'a' and <= 'z'))
            && value[1] == ':';
    }

    private static bool IsHex(char value)
    {
        return (value is >= '0' and <= '9')
            || (value is >= 'A' and <= 'F')
            || (value is >= 'a' and <= 'f');
    }
}
