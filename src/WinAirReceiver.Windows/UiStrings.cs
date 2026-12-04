// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace WinAirReceiver.Windows;

internal static class UiStrings
{
    public const string Auto = "auto";
    public const string Chinese = "zh";
    public const string English = "en";

    private static bool isChinese = DetectSystemChinese();

    public static event EventHandler? LanguageChanged;

    public static string CurrentPreference { get; private set; } = Auto;

    public static bool IsChinese => isChinese;

    public static void ApplyPreference(string? preference)
    {
        var normalized = preference?.Trim().ToLowerInvariant() switch
        {
            Chinese => Chinese,
            English => English,
            _ => Auto
        };

        var targetIsChinese = normalized switch
        {
            Chinese => true,
            English => false,
            _ => DetectSystemChinese()
        };

        var changed = !string.Equals(CurrentPreference, normalized, StringComparison.Ordinal)
            || isChinese != targetIsChinese;
        CurrentPreference = normalized;
        isChinese = targetIsChinese;
        if (changed)
        {
            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public static string T(string zh, string en) => isChinese ? zh : en;

    private static bool DetectSystemChinese()
    {
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);
    }
}
