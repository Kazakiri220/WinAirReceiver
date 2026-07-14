// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Network;
using WinAirReceiver.Sender;

namespace WinAirReceiver.Windows;

internal static class SenderDiscoverySmokeCommand
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Contains("--sender-discovery-smoke", StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            exitCode = DiscoverAsync(args).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is SocketException
            or InvalidOperationException
            or ArgumentException
            or ObjectDisposedException)
        {
            Console.Error.WriteLine($"RAOP target discovery smoke failed ({ex.GetType().Name}).");
            exitCode = 2;
        }

        return true;
    }

    private static async Task<int> DiscoverAsync(string[] args)
    {
        var localAddresses = GetLocalAddresses(args);
        if (localAddresses.Count == 0)
        {
            Console.Error.WriteLine("No eligible IPv4 interface is available for RAOP target discovery.");
            return 2;
        }

        var browser = new RaopSenderTargetBrowser();
        var targets = new Dictionary<string, RaopDiscoveredTarget>(StringComparer.OrdinalIgnoreCase);
        foreach (var localAddress in localAddresses)
        {
            Console.WriteLine($"Searching from {localAddress}...");
            try
            {
                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var discovered = await browser.DiscoverAsync(localAddress, cancellation.Token).ConfigureAwait(false);
                foreach (var target in discovered)
                {
                    targets.TryAdd(CreateTargetKey(target), target);
                }
            }
            catch (Exception ex) when (ex is SocketException
                or InvalidOperationException
                or ArgumentException
                or ObjectDisposedException)
            {
                Console.Error.WriteLine($"Discovery failed on {localAddress} ({ex.GetType().Name}); continuing.");
            }
        }

        if (targets.Count == 0)
        {
            Console.WriteLine("No RAOP targets were discovered.");
            return 3;
        }

        foreach (var target in targets.Values
                     .OrderBy(static target => target.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(static target => target.Address.ToString(), StringComparer.Ordinal))
        {
            var supportsEncryption = target.Txt.TryGetValue("et", out var encryptionTypes)
                && encryptionTypes.Split(',', StringSplitOptions.TrimEntries).Contains("1", StringComparer.Ordinal);
            Console.WriteLine($"TARGET name={Sanitize(target.DisplayName)} address={target.Address} port={target.RtspPort} rsaEncryption={supportsEncryption}");
        }

        return 0;
    }

    private static IReadOnlyList<IPAddress> GetLocalAddresses(string[] args)
    {
        var configured = ReadOption(args, "--local-address");
        if (configured is not null)
        {
            return IPAddress.TryParse(configured, out var address)
                && address.AddressFamily == AddressFamily.InterNetwork
                ? [address]
                : throw new ArgumentException("--local-address must be an IPv4 address.");
        }

        return NetworkInterfaceSelector.GetSelection(requestedAddress: null)
            .AdvertisedCandidates
            .Select(static candidate => candidate.Address)
            .Where(static address => address.AddressFamily == AddressFamily.InterNetwork)
            .Distinct()
            .ToArray();
    }

    private static string CreateTargetKey(RaopDiscoveredTarget target)
    {
        return $"{target.InstanceName}|{target.Address}|{target.RtspPort}";
    }

    private static string Sanitize(string value)
    {
        return new string(value
            .Take(200)
            .Select(static character => char.IsControl(character) ? '?' : character)
            .ToArray());
    }

    private static string? ReadOption(string[] args, string optionName)
    {
        for (var index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], optionName, StringComparison.OrdinalIgnoreCase))
            {
                return index + 1 < args.Length ? args[index + 1] : null;
            }
        }

        return null;
    }
}
