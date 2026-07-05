// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace WinAirReceiver.Diagnostics;

public static class JsonLineLogFormatter
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Format(StructuredLogEvent logEvent)
    {
        return JsonSerializer.Serialize(logEvent, Options);
    }
}