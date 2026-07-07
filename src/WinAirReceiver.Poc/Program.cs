// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Mdns;
using WinAirReceiver.Network;
using WinAirReceiver.Poc.Cli;
using WinAirReceiver.Poc.Diagnostics;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;

BcryptAppleChallengeResponder? appleChallengeResponder = null;
BcryptRaopAesKeyDecryptor? aesKeyDecryptor = null;
IPcmAudioSink? audioSink = null;
DacpRemoteControlService? dacpRemoteControl = null;
MdnsPublisher[]? mdnsPublishers = null;

try
{
    var pocOptions = PocCommandLine.Parse(args);
    var options = pocOptions.Receiver;

    using var logger = new PocStructuredLogger(options.ConfigDirectory);
    using var cancellation = new CancellationTokenSource();

    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };

    if (pocOptions.RunSeconds is { } runSeconds)
    {
        cancellation.CancelAfter(TimeSpan.FromSeconds(runSeconds));
    }

    var networkSelection = NetworkInterfaceSelector.GetSelection(options.InterfaceAddress);
    foreach (var candidate in networkSelection.Candidates)
    {
        logger.Log("information", LogStages.Environment, "network_interface", new Dictionary<string, object?>
        {
            ["name"] = candidate.InterfaceName,
            ["description"] = candidate.InterfaceDescription,
            ["id"] = candidate.InterfaceId,
            ["address"] = candidate.Address.ToString(),
            ["addressFamily"] = candidate.AddressFamily.ToString(),
            ["interfaceIndex"] = candidate.InterfaceIndex,
            ["selected"] = candidate.IsSelected,
            ["reason"] = candidate.Reason
        });
    }

    var selectedCandidate = networkSelection.PrimaryCandidate;
    var localAddress = selectedCandidate.Address;
    var deviceId = NetworkInterfaceSelector.GetStableDeviceId(localAddress);
    var airPlayPasswordConfigured = !string.IsNullOrWhiteSpace(options.AirPlayPassword);
    var mdnsProfiles = networkSelection.AdvertisedCandidates
        .Select(candidate => MdnsServiceProfile.Create(
            deviceId,
            options.ReceiverName,
            candidate.Address,
            options.RtspPort,
            requiresPassword: airPlayPasswordConfigured,
            interfaceIndex: candidate.InterfaceIndex))
        .ToArray();

    logger.Log("information", LogStages.Startup, "network_selection", new Dictionary<string, object?>
    {
        ["automatic"] = networkSelection.IsAutomatic,
        ["multiInterface"] = networkSelection.IsMultiInterface,
        ["primaryAddress"] = localAddress.ToString(),
        ["primaryAddressFamily"] = localAddress.AddressFamily.ToString(),
        ["primaryInterfaceIndex"] = selectedCandidate.InterfaceIndex,
        ["rtspListenAddress"] = networkSelection.RtspListenAddress.ToString(),
        ["rtspListenAddressFamily"] = networkSelection.RtspListenAddress.AddressFamily.ToString(),
        ["advertisedAddressCount"] = mdnsProfiles.Length,
        ["advertisedAddresses"] = mdnsProfiles.Select(static profile => profile.Address.ToString()).ToArray(),
        ["advertisedAddressFamilies"] = mdnsProfiles.Select(static profile => profile.Address.AddressFamily.ToString()).ToArray()
    });

    if (!string.IsNullOrWhiteSpace(options.RaopKeyFile))
    {
        var keyPath = Path.GetFullPath(options.RaopKeyFile);
        var keyBlob = RaopPrivateKeyLoader.LoadBase64KeyBlobFile(keyPath);
        appleChallengeResponder = new BcryptAppleChallengeResponder(localAddress, deviceId, keyBlob);
        aesKeyDecryptor = new BcryptRaopAesKeyDecryptor(keyBlob);
        logger.Log("information", LogStages.Startup, "raop_key_loaded", new Dictionary<string, object?>
        {
            ["keyFileConfigured"] = true,
            ["bytes"] = keyBlob.Length
        });
    }
    else
    {
        logger.Log("warning", LogStages.Startup, "raop_key_not_configured", new Dictionary<string, object?>
        {
            ["impact"] = "Apple-Challenge requests cannot receive Apple-Response; iPhone may report unable to connect."
        });
    }

    if (OperatingSystem.IsWindows())
    {
        audioSink = new WasapiSharedAudioSink(logger);
        logger.Log("information", LogStages.Startup, "audio_playback_sink_configured", new Dictionary<string, object?>
        {
            ["sink"] = audioSink.Name,
            ["mode"] = "wasapi_shared_default_render"
        });
    }
    else
    {
        logger.Log("warning", LogStages.Startup, "audio_playback_sink_unavailable", new Dictionary<string, object?>
        {
            ["reason"] = "wasapi_requires_windows"
        });
    }

    logger.Log("information", LogStages.Startup, "poc_startup", new Dictionary<string, object?>
    {
        ["receiverName"] = options.ReceiverName,
        ["deviceId"] = deviceId,
        ["rtspPort"] = options.RtspPort,
        ["interfaceAddress"] = localAddress.ToString(),
        ["interfaceAddressFamily"] = localAddress.AddressFamily.ToString(),
        ["interfaceIndex"] = selectedCandidate.InterfaceIndex,
        ["rtspListenAddress"] = networkSelection.RtspListenAddress.ToString(),
        ["rtspListenAddressFamily"] = networkSelection.RtspListenAddress.AddressFamily.ToString(),
        ["multiInterface"] = networkSelection.IsMultiInterface,
        ["advertisedAddressCount"] = mdnsProfiles.Length,
        ["configDirectory"] = options.ConfigDirectory,
        ["logPath"] = logger.LogPath,
        ["instanceName"] = mdnsProfiles[0].InstanceName,
        ["hostName"] = mdnsProfiles[0].HostFullName,
        ["appleChallengeResponder"] = appleChallengeResponder is not null,
        ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
        ["airPlayPasswordConfigured"] = airPlayPasswordConfigured,
        ["pcmAudioSink"] = audioSink?.Name,
        ["dacpRemoteControl"] = true
    });

    mdnsPublishers = mdnsProfiles.Select(profile => new MdnsPublisher(profile, logger)).ToArray();
    dacpRemoteControl = new DacpRemoteControlService(localAddress, logger);
    var requestAuthenticator = airPlayPasswordConfigured
        ? new RtspDigestAuthenticator(options.AirPlayPassword!, options.ReceiverName)
        : null;
    var rtspServer = new RtspServer(
        networkSelection.RtspListenAddress,
        options.RtspPort,
        logger,
        appleChallengeResponder,
        aesKeyDecryptor,
        audioSink,
        dacpRemoteControlSink: dacpRemoteControl,
        requestAuthenticator: requestAuthenticator);

    logger.Log("information", LogStages.Startup, "poc_running", new Dictionary<string, object?>
    {
        ["stop"] = pocOptions.RunSeconds is null ? "press Ctrl+C" : $"auto after {pocOptions.RunSeconds}s"
    });

    await Task.WhenAll(
        mdnsPublishers
            .Select(publisher => publisher.RunAsync(cancellation.Token))
            .Append(rtspServer.RunAsync(cancellation.Token))).ConfigureAwait(false);

    logger.Log("information", LogStages.Startup, "poc_stopped");
}
catch (PocHelpRequestedException)
{
    Console.WriteLine(PocCommandLine.HelpText);
}
catch (OperationCanceledException)
{
    // Normal shutdown.
}
catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or FileNotFoundException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(PocCommandLine.HelpText);
    Environment.ExitCode = 2;
}
finally
{
    if (mdnsPublishers is not null)
    {
        foreach (var publisher in mdnsPublishers)
        {
            await publisher.DisposeAsync().ConfigureAwait(false);
        }
    }

    audioSink?.Dispose();
    dacpRemoteControl?.Dispose();
    appleChallengeResponder?.Dispose();
    aesKeyDecryptor?.Dispose();
}
