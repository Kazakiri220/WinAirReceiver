// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace WinAirReceiver.Windows.FileReceive;

internal static class WindowsKnownFolders
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string GetDefaultReceiveFolder()
    {
        var downloads = TryGetKnownFolderPath(DownloadsFolderId);
        if (!string.IsNullOrWhiteSpace(downloads))
        {
            return Path.Combine(downloads, ReceiverDefaults.ProductName);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        return Path.Combine(localAppData, ReceiverDefaults.ProductName, "Received Files");
    }

    private static string? TryGetKnownFolderPath(Guid folderId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var result = SHGetKnownFolderPath(folderId, 0, IntPtr.Zero, out var path);
        if (result != 0 || path == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(path);
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        in Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);
}
