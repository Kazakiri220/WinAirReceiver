// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Sdp;

public sealed record RaopFmtp(IReadOnlyList<int> Values)
{
    public int? SamplesPerFrame => GetValue(1);

    public int? SampleSize => GetValue(3);

    public int? SampleRate => GetValue(11);

    public int? GetValue(int index)
    {
        return index >= 0 && index < Values.Count ? Values[index] : null;
    }

    public static RaopFmtp Parse(string value)
    {
        var values = value
            .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static part => int.Parse(part, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();

        return new RaopFmtp(values);
    }
}