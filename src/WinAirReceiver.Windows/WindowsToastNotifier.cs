// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace WinAirReceiver.Windows;

internal sealed class WindowsToastNotifier(
    string appUserModelId,
    Func<bool> notificationsAvailable,
    Action<Exception>? failureReporter) : IToastNotifier
{
    private readonly string appUserModelId = appUserModelId;
    private readonly Func<bool> notificationsAvailable = notificationsAvailable;
    private readonly Action<Exception>? failureReporter = failureReporter;
    private int failureReported;

    public bool Show(ToastKind kind, string title, string message)
    {
        if (!notificationsAvailable())
        {
            return false;
        }

        try
        {
            var document = new XmlDocument();
            document.LoadXml($"<toast><visual><binding template=\"ToastGeneric\"><text>{Escape(title)}</text><text>{Escape(message)}</text></binding></visual></toast>");
            var notifier = ToastNotificationManager.CreateToastNotifier(appUserModelId);
            notifier.Show(new ToastNotification(document));
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException
            or UnauthorizedAccessException
            or ArgumentException)
        {
            if (Interlocked.Exchange(ref failureReported, 1) == 0)
            {
                failureReporter?.Invoke(ex);
            }

            return false;
        }
    }

    private static string Escape(string value)
    {
        return SecurityElement.Escape(value) ?? string.Empty;
    }
}
