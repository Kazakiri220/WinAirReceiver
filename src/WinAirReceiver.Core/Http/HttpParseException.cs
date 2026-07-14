// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

public sealed class HttpParseException(string message) : FormatException(message);
