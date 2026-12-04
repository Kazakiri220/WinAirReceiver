// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileExchange;

internal sealed record SharedFileSelection(
    string FullPath,
    string DisplayName,
    long Length,
    DateTimeOffset LastWriteTimeUtc);

internal sealed record SharedFileSelectionValidationResult(
    IReadOnlyList<SharedFileSelection> Files,
    string? Error)
{
    public bool Succeeded => Error is null;
}

internal static class SharedFileSelectionValidator
{
    public const int MaxFileCount = 100;
    public const long MaxFileBytes = 64L * 1024 * 1024 * 1024;

    public static SharedFileSelectionValidationResult Validate(IReadOnlyList<string>? paths)
    {
        if (paths is null)
        {
            return Failure("No files were selected.");
        }

        if (paths.Count > MaxFileCount)
        {
            return Failure("Select no more than 100 files.");
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<SharedFileSelection>(paths.Count);
        foreach (var path in paths)
        {
            var safeName = GetSafeName(path);
            string fullPath;
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return Failure("One selected file has no usable name.");
                }

                fullPath = Path.GetFullPath(path);
                if (!Path.IsPathFullyQualified(fullPath) || IsRemotePath(fullPath))
                {
                    return Failure($"Cannot share {safeName}: select a local file.");
                }

                if (!seenPaths.Add(fullPath))
                {
                    continue;
                }

                var attributes = File.GetAttributes(fullPath);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    return Failure($"Cannot share {safeName}: select a file, not a folder.");
                }

                var info = new FileInfo(fullPath);
                if (!info.Exists)
                {
                    return Failure($"Cannot share {safeName}: the file no longer exists.");
                }

                var length = info.Length;
                if (length < 0 || length > MaxFileBytes)
                {
                    return Failure($"Cannot share {safeName}: the file is larger than 64 GiB.");
                }

                var displayName = FileNameSanitizer.SanitizeOrGenerate(Path.GetFileName(fullPath));
                var lastWriteTimeUtc = new DateTimeOffset(
                    DateTime.SpecifyKind(info.LastWriteTimeUtc, DateTimeKind.Utc));
                files.Add(new SharedFileSelection(fullPath, displayName, length, lastWriteTimeUtc));
            }
            catch (Exception ex) when (ex is ArgumentException
                or IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or System.Security.SecurityException)
            {
                return Failure($"Cannot share {safeName}: the file could not be read.");
            }
        }

        return new SharedFileSelectionValidationResult(files, Error: null);
    }

    private static SharedFileSelectionValidationResult Failure(string message) =>
        new(Array.Empty<SharedFileSelection>(), message);

    private static string GetSafeName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "the selected file";
        }

        try
        {
            var basename = Path.GetFileName(path);
            return string.IsNullOrWhiteSpace(basename) ? "the selected file" : basename;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return "the selected file";
        }
    }

    private static bool IsRemotePath(string fullPath)
    {
        if (fullPath.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return true;
        }

        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrWhiteSpace(root))
        {
            return true;
        }

        try
        {
            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
