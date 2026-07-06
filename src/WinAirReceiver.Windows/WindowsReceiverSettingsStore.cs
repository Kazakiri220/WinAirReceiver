// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace WinAirReceiver.Windows;

internal sealed class WindowsReceiverSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public WindowsReceiverSettingsStore()
        : this(Path.Combine(GetDefaultConfigDirectory(), "settings.json"))
    {
    }

    public WindowsReceiverSettingsStore(string settingsPath)
    {
        SettingsPath = settingsPath;
    }

    public string SettingsPath { get; }

    public static string GetDefaultConfigDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        return Path.Combine(appData, ReceiverDefaults.ProductName);
    }

    public WindowsReceiverSettingsLoadResult LoadOrCreate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath) ?? GetDefaultConfigDirectory());

        if (!File.Exists(SettingsPath))
        {
            var created = Normalize(new WindowsReceiverSettings());
            Save(created);
            return new WindowsReceiverSettingsLoadResult(created, Created: true);
        }

        var json = File.ReadAllText(SettingsPath);
        var settings = JsonSerializer.Deserialize<WindowsReceiverSettings>(json, JsonOptions) ?? new WindowsReceiverSettings();
        var normalized = Normalize(settings);
        Save(normalized);
        return new WindowsReceiverSettingsLoadResult(normalized, Created: false);
    }

    public void Save(WindowsReceiverSettings settings)
    {
        var normalized = Normalize(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath) ?? GetDefaultConfigDirectory());
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(normalized, JsonOptions));
    }

    private static WindowsReceiverSettings Normalize(WindowsReceiverSettings settings)
    {
        return settings with
        {
            ReceiverName = string.IsNullOrWhiteSpace(settings.ReceiverName)
                ? ReceiverDefaults.DefaultReceiverName
                : settings.ReceiverName,
            RtspPort = settings.RtspPort <= 0 ? ReceiverDefaults.DefaultRtspPort : settings.RtspPort,
            InterfaceAddress = string.IsNullOrWhiteSpace(settings.InterfaceAddress) ? null : settings.InterfaceAddress,
            ConfigDirectory = string.IsNullOrWhiteSpace(settings.ConfigDirectory)
                ? GetDefaultConfigDirectory()
                : settings.ConfigDirectory,
            RaopKeyFile = ResolveRaopKeyFile(settings.RaopKeyFile),
            AudioOutputDeviceId = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
                ? null
                : settings.AudioOutputDeviceId,
            FollowDefaultAudioOutputDevice = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
        };
    }

    private static string? ResolveRaopKeyFile(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }

        return FindDevelopmentRaopKeyFile();
    }

    private static string? FindDevelopmentRaopKeyFile()
    {
        foreach (var startDirectory in GetRaopKeySearchRoots())
        {
            var directory = new DirectoryInfo(startDirectory);
            for (var i = 0; i < 8 && directory is not null; i++)
            {
                var candidate = Path.Combine(directory.FullName, ".secrets", "raop-key.b64");
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }
        }

        return null;
    }

    private static IEnumerable<string> GetRaopKeySearchRoots()
    {
        yield return Environment.CurrentDirectory;
        yield return AppContext.BaseDirectory;
    }
}

internal sealed record WindowsReceiverSettingsLoadResult(WindowsReceiverSettings Settings, bool Created);
