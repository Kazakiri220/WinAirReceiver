// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Windows;

internal static class FatalErrorReporter
{
    private const string FatalErrorFileName = "fatal-error.txt";
    private static readonly object Gate = new();
    private static string? configDirectory;
    private static Func<string?>? diagnosticsExporter;
    private static bool installed;

    public static void Install(string? configuredDirectory)
    {
        lock (Gate)
        {
            configDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
                ? WindowsReceiverSettingsStore.GetDefaultConfigDirectory()
                : configuredDirectory;

            if (installed)
            {
                return;
            }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, eventArgs) => Report(eventArgs.Exception, "winforms_thread");
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            {
                if (eventArgs.ExceptionObject is Exception ex)
                {
                    Report(ex, "appdomain_unhandled");
                }
            };
            installed = true;
        }
    }

    public static void SetDiagnosticsExporter(Func<string?>? exporter)
    {
        lock (Gate)
        {
            diagnosticsExporter = exporter;
        }
    }

    public static void Report(Exception exception, string source)
    {
        var fatalPath = WriteFatalError(exception, GetConfiguredDirectory(), source);
        ShowFatalError(exception, fatalPath);
    }

    internal static string WriteFatalErrorForTest(Exception exception, string directory, string source)
    {
        return WriteFatalError(exception, directory, source);
    }

    private static string? GetConfiguredDirectory()
    {
        lock (Gate)
        {
            return configDirectory;
        }
    }

    private static string WriteFatalError(Exception exception, string? preferredDirectory, string source)
    {
        var message = SensitiveLogRedactor.RedactText(exception.Message);
        var stackTrace = SensitiveLogRedactor.RedactText(exception.StackTrace ?? "(none)");
        var text = string.Join(
            Environment.NewLine,
            $"timestamp={DateTimeOffset.Now:O}",
            $"source={source}",
            $"exceptionType={exception.GetType().FullName}",
            $"message={message}",
            "stackTrace:",
            stackTrace,
            string.Empty);

        var fatalPath = TryWriteFatalError(preferredDirectory, text);
        if (fatalPath is not null)
        {
            return fatalPath;
        }

        var fallbackPath = Path.Combine(Path.GetTempPath(), "WinAirReceiver-fatal.txt");
        File.WriteAllText(fallbackPath, text);
        return fallbackPath;
    }

    private static string? TryWriteFatalError(string? preferredDirectory, string text)
    {
        if (string.IsNullOrWhiteSpace(preferredDirectory))
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(preferredDirectory);
            var fatalPath = Path.Combine(preferredDirectory, FatalErrorFileName);
            File.WriteAllText(fatalPath, text);
            return fatalPath;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static void ShowFatalError(Exception exception, string fatalPath)
    {
        try
        {
            Func<string?>? exporter;
            lock (Gate)
            {
                exporter = diagnosticsExporter;
            }

            FatalErrorDialog.ShowFatalError(exception, fatalPath, exporter);
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or ObjectDisposedException
            or System.ComponentModel.Win32Exception
            or System.Runtime.InteropServices.ExternalException)
        {
            try
            {
                MessageBox.Show(
                    $"WinAirReceiver encountered a fatal error. Details were written to:{Environment.NewLine}{fatalPath}",
                    "WinAirReceiver",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch (Exception messageEx) when (messageEx is InvalidOperationException
                or ObjectDisposedException
                or System.ComponentModel.Win32Exception)
            {
            }
        }
    }
}
