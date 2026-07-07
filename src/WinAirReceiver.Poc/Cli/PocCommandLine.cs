// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Configuration;

namespace WinAirReceiver.Poc.Cli;

internal static class PocCommandLine
{
    public static PocOptions Parse(string[] args)
    {
        var receiver = new ReceiverOptions();
        int? runSeconds = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--name":
                    receiver = receiver with { ReceiverName = ReadValue(args, ref i, arg) };
                    break;
                case "--rtsp-port":
                    receiver = receiver with { RtspPort = int.Parse(ReadValue(args, ref i, arg), System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--interface":
                    receiver = receiver with { InterfaceAddress = ReadValue(args, ref i, arg) };
                    break;
                case "--config-dir":
                    receiver = receiver with { ConfigDirectory = ReadValue(args, ref i, arg) };
                    break;
                case "--raop-key-file":
                    receiver = receiver with { RaopKeyFile = ReadValue(args, ref i, arg) };
                    break;
                case "--airplay-password":
                    receiver = receiver with { AirPlayPassword = ReadValue(args, ref i, arg) };
                    break;
                case "--run-seconds":
                    runSeconds = int.Parse(ReadValue(args, ref i, arg), System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--help":
                case "-h":
                    throw new PocHelpRequestedException();
                default:
                    throw new ArgumentException($"Unknown argument: {arg}");
            }
        }

        return new PocOptions(receiver, runSeconds);
    }

    public static string HelpText => """
        WinAirReceiver.Poc

        Options:
          --name <value>           Receiver name advertised to iOS. Default: Windows AirPlay
          --rtsp-port <port>       RTSP listen port. Default: 5000
          --interface <ip>         Optional local IPv4 or IPv6 address to bind/publish.
          --config-dir <path>      Optional local config/log directory for PoC runs.
          --raop-key-file <path>   Optional local RAOP private key blob file for Apple-Challenge.
          --airplay-password <v>   Optional AirPlay password advertised to clients.
          --run-seconds <seconds>  Optional test duration before automatic shutdown.
          -h, --help               Show help.
        """;

    private static string ReadValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || args[index + 1].StartsWith("-", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Missing value for {option}.");
        }

        index++;
        return args[index];
    }
}
