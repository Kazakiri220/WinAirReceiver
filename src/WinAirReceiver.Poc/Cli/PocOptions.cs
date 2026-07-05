// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Configuration;

namespace WinAirReceiver.Poc.Cli;

internal sealed record PocOptions(ReceiverOptions Receiver, int? RunSeconds);