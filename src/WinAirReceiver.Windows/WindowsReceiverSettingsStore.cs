// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using WinAirReceiver.Http;
using WinAirReceiver.Windows.FileReceive;

namespace WinAirReceiver.Windows;

internal sealed class WindowsReceiverSettingsStore
{
    public const int CurrentSettingsVersion = 6;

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
        var normalized = NormalizeForLoad(settings, legacyPlaintextPassword, out var validationChanged);
        var migrated = settings.SettingsVersion != CurrentSettingsVersion
            || !string.IsNullOrWhiteSpace(legacyPlaintextPassword)
            || (string.IsNullOrWhiteSpace(settings.ProtectedAirPlayPassword)
                && !string.IsNullOrWhiteSpace(normalized.ProtectedAirPlayPassword))
            || (string.IsNullOrWhiteSpace(settings.ProtectedMqttPassword)
                && !string.IsNullOrWhiteSpace(normalized.ProtectedMqttPassword));
        if (!validationChanged)
        {
            Save(normalized);
        }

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
            ConfigDirectory = string.IsNullOrWhiteSpace(configDirectory) ? GetDefaultConfigDirectory() : configDirectory
        };
        var normalized = Save(reset);
        return normalized;
    }

    private static WindowsReceiverSettings NormalizeForLoad(
        WindowsReceiverSettings settings,
        string? legacyPlaintextPassword,
        out bool validationChanged)
    {
        var normalized = NormalizeNonSecret(settings, out validationChanged);
        var password = FirstNonWhiteSpace(legacyPlaintextPassword, settings.AirPlayPassword);
        if (password is null
            && !string.IsNullOrWhiteSpace(settings.ProtectedAirPlayPassword)
            && WindowsDataProtector.TryUnprotectString(settings.ProtectedAirPlayPassword, out var unprotectedPassword))
        {
            password = string.IsNullOrWhiteSpace(unprotectedPassword) ? null : unprotectedPassword;
        }

        var protectedPassword = password is null ? null : WindowsDataProtector.ProtectString(password);
        var mqttPassword = UnprotectPassword(settings.MqttPassword, settings.ProtectedMqttPassword);
        if (string.IsNullOrWhiteSpace(normalized.MqttUsername))
        {
            mqttPassword = null;
        }

        var rawPullKey = UnprotectPassword(settings.ShortcutPullKey, settings.ProtectedShortcutPullKey);
        var shortcutPullKey = FileExchangeSecrets.IsValidFileId(rawPullKey)
            ? rawPullKey
            : (normalized.ShortcutPullEnabled ? FileExchangeSecrets.GenerateFileId() : null);

        return normalized with
        {
            AirPlayPassword = password,
            ProtectedAirPlayPassword = protectedPassword,
            MqttPassword = mqttPassword,
            ProtectedMqttPassword = mqttPassword is null ? null : WindowsDataProtector.ProtectString(mqttPassword),
            ShortcutPullKey = shortcutPullKey,
            ProtectedShortcutPullKey = shortcutPullKey is null ? null : WindowsDataProtector.ProtectString(shortcutPullKey)
        };
    }

    private static WindowsReceiverSettings NormalizeForSave(WindowsReceiverSettings settings)
    {
        var normalized = NormalizeNonSecret(settings, out _);
        var password = string.IsNullOrWhiteSpace(settings.AirPlayPassword) ? null : settings.AirPlayPassword;
        var protectedPassword = password is null ? null : WindowsDataProtector.ProtectString(password);
        var mqttPassword = string.IsNullOrWhiteSpace(normalized.MqttUsername)
            || string.IsNullOrWhiteSpace(settings.MqttPassword)
            ? null
            : settings.MqttPassword;
        var rawPullKey = string.IsNullOrWhiteSpace(settings.ShortcutPullKey) ? null : settings.ShortcutPullKey.Trim();
        var shortcutPullKey = FileExchangeSecrets.IsValidFileId(rawPullKey)
            ? rawPullKey
            : (normalized.ShortcutPullEnabled ? FileExchangeSecrets.GenerateFileId() : null);
        return normalized with
        {
            AirPlayPassword = password,
            ProtectedAirPlayPassword = protectedPassword,
            MqttPassword = mqttPassword,
            ProtectedMqttPassword = mqttPassword is null ? null : WindowsDataProtector.ProtectString(mqttPassword),
            ShortcutPullKey = shortcutPullKey,
            ProtectedShortcutPullKey = shortcutPullKey is null ? null : WindowsDataProtector.ProtectString(shortcutPullKey)
        };
    }

    private static WindowsReceiverSettings NormalizeNonSecret(WindowsReceiverSettings settings, out bool validationChanged)
    {
        var warnings = new List<string>();
        var receiverName = NormalizeReceiverName(settings.ReceiverName, warnings);
        var rtspPort = NormalizeRtspPort(settings.RtspPort, warnings, out var portChanged);
        validationChanged = !string.Equals(receiverName, settings.ReceiverName, StringComparison.Ordinal)
            || portChanged;
        var httpPort = NormalizePort(settings.HttpPort, ReceiverDefaults.DefaultHttpPort, "HTTP", warnings, out var httpPortChanged);
        var receiveFolder = string.IsNullOrWhiteSpace(settings.ReceiveFolder)
            ? WindowsKnownFolders.GetDefaultReceiveFolder()
            : settings.ReceiveFolder;
        var maxUploadBytes = NormalizeMaxUploadBytes(settings.MaxUploadBytes, warnings, out var maxUploadChanged);
        var maxConcurrentUploads = NormalizeMaxConcurrentUploads(settings.MaxConcurrentUploads, warnings, out var uploadConcurrencyChanged);
        var mqttBrokerHost = NormalizeMqttBrokerHost(settings.MqttBrokerHost, warnings, out var mqttHostChanged);
        var mqttBrokerPort = NormalizePort(settings.MqttBrokerPort, 1883, "MQTT", warnings, out var mqttPortChanged);
        var mqttUsername = string.IsNullOrWhiteSpace(settings.MqttUsername) ? null : settings.MqttUsername.Trim();
        var mqttTopicPrefix = NormalizeMqttTopicPrefix(settings.MqttTopicPrefix, warnings, out var mqttTopicChanged);
        var mqttEnabled = settings.MqttEnabled && mqttBrokerHost is not null;
        if (settings.MqttEnabled && !mqttEnabled)
        {
            warnings.Add("MQTT publishing was enabled without a broker host and is disabled for this run.");
        }

        validationChanged = validationChanged
            || httpPortChanged
            || string.IsNullOrWhiteSpace(settings.ReceiveFolder)
            || maxUploadChanged
            || uploadConcurrencyChanged
            || mqttHostChanged
            || mqttPortChanged
            || mqttTopicChanged
            || mqttEnabled != settings.MqttEnabled;

        return settings with
        {
            SettingsVersion = CurrentSettingsVersion,
            ReceiverName = receiverName,
            RtspPort = rtspPort,
            InterfaceAddress = string.IsNullOrWhiteSpace(settings.InterfaceAddress) ? null : settings.InterfaceAddress,
            ConfigDirectory = string.IsNullOrWhiteSpace(settings.ConfigDirectory)
                ? GetDefaultConfigDirectory()
                : settings.ConfigDirectory,
            RaopKeyFile = string.IsNullOrWhiteSpace(settings.RaopKeyFile) ? null : settings.RaopKeyFile,
            AirPlayPassword = null,
            ProtectedAirPlayPassword = null,
            AudioOutputDeviceId = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
                ? null
                : settings.AudioOutputDeviceId,
            AudioOutputDeviceName = settings.FollowDefaultAudioOutputDevice
                || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
                || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceName)
                ? null
                : settings.AudioOutputDeviceName.Trim(),
            FollowDefaultAudioOutputDevice = settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId),
            LocalVolumePercent = Math.Clamp(settings.LocalVolumePercent, 0, 100),
            LocalMuted = settings.LocalMuted,
            UiLanguage = NormalizeUiLanguage(settings.UiLanguage),
            UiTheme = NormalizeUiTheme(settings.UiTheme),
            LocalWebServiceEnabled = settings.LocalWebServiceEnabled,
            FileUploadEnabled = settings.FileUploadEnabled,
            ShortcutPullEnabled = settings.ShortcutPullEnabled,
            ShortcutPullKey = null,
            ProtectedShortcutPullKey = null,
            StatusPageEnabled = settings.StatusPageEnabled,
            NotificationFaultEnabled = settings.NotificationFaultEnabled,
            NotificationUnexpectedDisconnectEnabled = settings.NotificationUnexpectedDisconnectEnabled,
            NotificationSenderConnectedEnabled = settings.NotificationSenderConnectedEnabled,
            HttpPort = httpPort,
            ReceiveFolder = receiveFolder,
            MaxUploadBytes = maxUploadBytes,
            MaxConcurrentUploads = maxConcurrentUploads,
            MqttEnabled = mqttEnabled,
            MqttBrokerHost = mqttBrokerHost,
            MqttBrokerPort = mqttBrokerPort,
            MqttUsername = mqttUsername,
            MqttPassword = null,
            ProtectedMqttPassword = null,
            MqttTopicPrefix = mqttTopicPrefix,
            ValidationWarnings = warnings
        };
    }

    private static string NormalizeReceiverName(string? receiverName, List<string> warnings)
    {
        var trimmed = (receiverName ?? string.Empty).Trim();
        var builder = new StringBuilder(trimmed.Length);
        foreach (var c in trimmed)
        {
            if (!char.IsControl(c))
            {
                builder.Append(c);
            }
        }

        var normalized = builder.ToString();
        if (!string.Equals(trimmed, normalized, StringComparison.Ordinal))
        {
            warnings.Add("Receiver name contained control characters and was sanitized for this run.");
        }

        if (string.IsNullOrWhiteSpace(normalized))
        {
            warnings.Add("Receiver name was empty or invalid; using the default receiver name for this run.");
            return ReceiverDefaults.DefaultReceiverName;
        }

        var capped = CapUtf8Bytes(normalized, 63);
        if (!string.Equals(capped, normalized, StringComparison.Ordinal))
        {
            warnings.Add("Receiver name exceeded the 63-byte DNS-SD label limit and was truncated for this run.");
        }

        return capped;
    }

    private static string CapUtf8Bytes(string value, int maxBytes)
    {
        var builder = new StringBuilder(value.Length);
        var usedBytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (usedBytes + runeBytes > maxBytes)
            {
                break;
            }

            builder.Append(rune.ToString());
            usedBytes += runeBytes;
        }

        return builder.ToString();
    }

    private static int NormalizeRtspPort(int port, List<string> warnings, out bool portChanged)
    {
        return NormalizePort(port, ReceiverDefaults.DefaultRtspPort, "RTSP", warnings, out portChanged);
    }

    private static int NormalizePort(int port, int defaultPort, string label, List<string> warnings, out bool portChanged)
    {
        if (port <= 0 || port > 65535)
        {
            warnings.Add($"{label} port {port} is outside the valid 1-65535 range; using {defaultPort} for this run.");
            portChanged = true;
            return defaultPort;
        }

        if (port < 1024)
        {
            warnings.Add($"{label} port {port} is below 1024; Windows usually allows it, but other software may reserve it.");
        }

        portChanged = false;
        return port;
    }

    private static long NormalizeMaxUploadBytes(long maxUploadBytes, List<string> warnings, out bool changed)
    {
        if (maxUploadBytes <= 0)
        {
            warnings.Add("Upload size limit was invalid; using the 4 GB default for this run.");
            changed = true;
            return HttpServer.DefaultMaxUploadBytes;
        }

        if (maxUploadBytes > HttpServer.MaxUploadBytesCeiling)
        {
            warnings.Add("Upload size limit exceeded the 64 GB hard ceiling and was capped for this run.");
            changed = true;
            return HttpServer.MaxUploadBytesCeiling;
        }

        changed = false;
        return maxUploadBytes;
    }

    private static int NormalizeMaxConcurrentUploads(int maxConcurrentUploads, List<string> warnings, out bool changed)
    {
        if (maxConcurrentUploads <= 0)
        {
            warnings.Add("Upload concurrency was invalid; using the default of 3 for this run.");
            changed = true;
            return ReceiveFolderUploadHandler.DefaultMaxConcurrentUploads;
        }

        if (maxConcurrentUploads > ReceiveFolderUploadHandler.MaxConcurrentUploadsCeiling)
        {
            warnings.Add("Upload concurrency exceeded the hard ceiling of 16 and was capped for this run.");
            changed = true;
            return ReceiveFolderUploadHandler.MaxConcurrentUploadsCeiling;
        }

        changed = false;
        return maxConcurrentUploads;
    }

    private static string? NormalizeMqttBrokerHost(string? host, List<string> warnings, out bool changed)
    {
        var normalized = string.IsNullOrWhiteSpace(host) ? null : host.Trim();
        if (normalized is { Length: > 253 } || normalized?.Contains('\0') == true)
        {
            warnings.Add("MQTT broker host was invalid and was cleared for this run.");
            changed = true;
            return null;
        }

        changed = !string.Equals(host, normalized, StringComparison.Ordinal);
        return normalized;
    }

    private static string NormalizeMqttTopicPrefix(string? prefix, List<string> warnings, out bool changed)
    {
        var normalized = (prefix ?? string.Empty).Trim().Trim('/');
        if (string.IsNullOrWhiteSpace(normalized)
            || normalized.Length > 128
            || normalized.Contains('#')
            || normalized.Contains('+')
            || normalized.Contains('\0'))
        {
            warnings.Add("MQTT topic prefix was invalid; using 'winaireceiver' for this run.");
            changed = true;
            return "winaireceiver";
        }

        changed = !string.Equals(prefix, normalized, StringComparison.Ordinal);
        return normalized;
    }

    private static string NormalizeUiLanguage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "auto";
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh";
        }

        if (trimmed.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return "auto";
    }

    private static string NormalizeUiTheme(string? value)
    {
        return ModernPalette.NormalizePreference(value);
    }

    private static string? UnprotectPassword(string? plaintext, string? protectedValue)
    {
        if (!string.IsNullOrWhiteSpace(plaintext))
        {
            return plaintext;
        }

        return !string.IsNullOrWhiteSpace(protectedValue)
            && WindowsDataProtector.TryUnprotectString(protectedValue, out var unprotected)
            && !string.IsNullOrWhiteSpace(unprotected)
            ? unprotected
            : null;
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
}

internal sealed record WindowsReceiverSettingsLoadResult(WindowsReceiverSettings Settings, bool Created, bool Migrated);
