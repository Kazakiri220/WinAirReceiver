// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace WinAirReceiver.Sender;

public sealed record RaopTransport(int DataPort, int ControlPort, int TimingPort)
{
    public static bool TryParseServerPorts(string? transportHeader, out RaopTransport? transport, out string? error)
    {
        transport = null;
        error = null;
        if (string.IsNullOrWhiteSpace(transportHeader))
        {
            error = "RTSP SETUP response is missing Transport.";
            return false;
        }

        int? dataPort = null;
        int? controlPort = null;
        int? timingPort = null;
        foreach (var part in transportHeader.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = part[..separator].Trim();
            var value = part[(separator + 1)..].Trim();
            var isDataPort = string.Equals(name, "server_port", StringComparison.OrdinalIgnoreCase);
            var isControlPort = string.Equals(name, "control_port", StringComparison.OrdinalIgnoreCase);
            var isTimingPort = string.Equals(name, "timing_port", StringComparison.OrdinalIgnoreCase);
            if (!TryParsePort(value, out var port))
            {
                if (isDataPort || isControlPort || isTimingPort)
                {
                    error = $"RTSP SETUP response has invalid {name}.";
                    return false;
                }

                continue;
            }

            if (isDataPort)
            {
                dataPort = port;
            }
            else if (isControlPort)
            {
                controlPort = port;
            }
            else if (isTimingPort)
            {
                timingPort = port;
            }
        }

        if (!dataPort.HasValue || !controlPort.HasValue || !timingPort.HasValue)
        {
            error = "RTSP SETUP response is missing one or more RAOP UDP ports.";
            return false;
        }

        transport = new RaopTransport(dataPort.Value, controlPort.Value, timingPort.Value);
        return true;
    }

    public static int ParseAudioLatency(string? audioLatencyHeader, out bool usedFallback)
    {
        usedFallback = false;
        if (!int.TryParse(audioLatencyHeader, NumberStyles.None, CultureInfo.InvariantCulture, out var latency)
            || latency is < 1 or > 1_000_000)
        {
            usedFallback = true;
            return RaopSenderSession.FallbackAudioLatencyFrames;
        }

        return latency;
    }

    private static bool TryParsePort(string value, out int port)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port is >= 1 and <= 65_535;
    }
}
