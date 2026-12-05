// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;

namespace WinAirReceiver.Http;

internal static class PreviewContentTypeResolver
{
    private static readonly Dictionary<string, string> InlineMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
        [".heic"] = "image/heic",
        [".heif"] = "image/heif",
        [".avif"] = "image/avif",

        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain; charset=utf-8",
        [".log"] = "text/plain; charset=utf-8",
        [".md"] = "text/plain; charset=utf-8",
        [".csv"] = "text/plain; charset=utf-8",
        [".tsv"] = "text/plain; charset=utf-8",
        [".json"] = "text/plain; charset=utf-8",
        [".ini"] = "text/plain; charset=utf-8",
        [".cfg"] = "text/plain; charset=utf-8",
        [".yml"] = "text/plain; charset=utf-8",
        [".yaml"] = "text/plain; charset=utf-8",
        [".rtf"] = "application/rtf",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".ppt"] = "application/vnd.ms-powerpoint",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".ics"] = "text/calendar; charset=utf-8",
        [".vcf"] = "text/vcard; charset=utf-8",

        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".wav"] = "audio/wav",
        [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",

        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".webm"] = "video/webm"
    };

    public static bool CanPreviewInline(string? displayName) =>
        TryResolveInlineContentType(displayName, out _);

    public static bool TryResolveInlineContentType(
        string? displayName,
        [NotNullWhen(true)] out string? contentType)
    {
        contentType = null;
        var safeName = FileNameSanitizer.SanitizeForPresentation(displayName);
        if (safeName.Length == 0)
        {
            return false;
        }

        var extension = Path.GetExtension(safeName);
        if (string.IsNullOrEmpty(extension))
        {
            return false;
        }

        return InlineMimeTypes.TryGetValue(extension, out contentType);
    }
}
