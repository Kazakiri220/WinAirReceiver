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
        var parts = value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var values = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            // TryParse keeps out-of-range values on the handled FormatException path
            // instead of letting int.Parse throw an uncaught OverflowException.
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out values[i]))
            {
                throw new FormatException("fmtp contains a value that is not a valid 32-bit integer.");
            }
        }

        return new RaopFmtp(values);
    }
}