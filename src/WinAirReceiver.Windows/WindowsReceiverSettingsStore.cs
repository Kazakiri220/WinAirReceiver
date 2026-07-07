// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace WinAirReceiver.Windows;

internal sealed class WindowsReceiverSettingsStore
{
    public const int CurrentSettingsVersion = 2;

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
            var created = NormalizeForSave(new WindowsReceiverSettings());
            Save(created);
            return new WindowsReceiverSettingsLoadResult(created, Created: true, Migrated: false);
        }

        var json = File.ReadAllText(SettingsPath);
        var settings = JsonSerializer.Deserialize<WindowsReceiverSettings>(json, JsonOptions) ?? new WindowsReceiverSettings();
        var legacyPlaintextPassword = ExtractLegacyAirPlayPassword(json);
        var normalized = NormalizeForLoad(settings, legacyPlaintextPassword);
        Save(normalized);
        var migrated = settings.SettingsVersion != CurrentSettingsVersion
            || !string.IsNullOrWhiteSpace(legacyPlaintextPassword)
            || (string.IsNullOrWhiteSpace(settings.ProtectedAirPlayPassword)
                && !string.IsNullOrWhiteSpace(normalized.ProtectedAirPlayPassword));
        return new WindowsReceiverSettingsLoadResult(normalized, Created: false, Migrated: migrated);
    }

    public WindowsReceiverSettings Save(WindowsReceiverSettings settings)
    {
        var normalized = NormalizeForSave(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath) ?? GetDefaultConfigDirectory());
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(normalized, JsonOptions));
        return normalized;
    }

    public WindowsReceiverSettings Reset(string? configDirectory = null)
    {
        var reset = new WindowsReceiverSettings
        {
            ConfigDirectory = string.IsNullOrWhiteSpace(configDirectory) ? GetDefaultConfigDirectory() : configDirectory,
            DevelopmentRaopKeyAutoDetect = false
        };
        var normalized = Save(reset);
        return normalized;
    }

    private static WindowsReceiverSettings NormalizeForLoad(WindowsReceiverSettings settings, string? legacyPlaintextPassword)
    {
        var normalized = NormalizeNonSecret(settings);
        var password = FirstNonWhiteSpace(legacyPlaintextPassword, settings.AirPlayPassword);
        if (password is null
            && !string.IsNullOrWhiteSpace(settings.ProtectedAirPlayPassword)
            && WindowsDataProtector.TryUnprotectString(settings.ProtectedAirPlayPassword, out var unprotectedPassword))
        {
            password = string.IsNullOrWhiteSpace(unprotectedPassword) ? null : unprotectedPassword;
        }

        var protectedPassword = password is null ? null : WindowsDataProtector.ProtectString(password);
        return normalized with
        {
            AirPlayPassword = password,
            ProtectedAirPlayPassword = protectedPassword
        };
    }

    private static WindowsReceiverSettings NormalizeForSave(WindowsReceiverSettings settings)
    {
        var normalized = NormalizeNonSecret(settings);
        var password = string.IsNullOrWhiteSpace(settings.AirPlayPassword) ? null : settings.AirPlayPassword;
        var protectedPassword = password is null ? null : WindowsDataProtector.ProtectString(password);
        return normalized with
        {
            AirPlayPassword = password,
            ProtectedAirPlayPassword = protectedPassword
        };
    }

    private static WindowsReceiverSettings NormalizeNonSecret(WindowsReceiverSettings settings)
    {
        return settings with
        {
            SettingsVersion = CurrentSettingsVersion,
            ReceiverName = string.IsNullOrWhiteSpace(settings.ReceiverName)
                ? ReceiverDefaults.DefaultReceiverName
                : settings.ReceiverName,
            RtspPort = settings.RtspPort <= 0 ? ReceiverDefaults.DefaultRtspPort : settings.RtspPort,
            InterfaceAddress = string.IsNullOrWhiteSpace(settings.InterfaceAddress) ? null : settings.InterfaceAddress,
            ConfigDirectory = string.IsNullOrWhiteSpace(settings.ConfigDirectory)
                ? GetDefaultConfigDirectory()
                : settings.ConfigDirectory,
            RaopKeyFile = ResolveRaopKeyFile(settings.RaopKeyFile, settings.DevelopmentRaopKeyAutoDetect),
            DevelopmentRaopKeyAutoDetect = settings.DevelopmentRaopKeyAutoDetect,
            AirPlayPassword = null,
            ProtectedAirPlayPassword = null,
            AudioOutputDeviceId = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
                ? null
                : settings.AudioOutputDeviceId,
            FollowDefaultAudioOutputDevice = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
        };
    }

    private static string? ExtractLegacyAirPlayPassword(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "airPlayPassword", StringComparison.OrdinalIgnoreCase)
                    || property.Value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var value = property.Value.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string? FirstNonWhiteSpace(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string? ResolveRaopKeyFile(string? configuredPath, bool developmentAutoDetect)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }

        if (!developmentAutoDetect)
        {
            return null;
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

internal sealed record WindowsReceiverSettingsLoadResult(WindowsReceiverSettings Settings, bool Created, bool Migrated);
