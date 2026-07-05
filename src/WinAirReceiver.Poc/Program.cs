// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Audio;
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

    var candidates = NetworkInterfaceSelector.GetCandidates(options.InterfaceAddress);
    foreach (var candidate in candidates)
    {
        logger.Log("information", LogStages.Environment, "network_interface", new Dictionary<string, object?>
        {
            ["name"] = candidate.InterfaceName,
            ["description"] = candidate.InterfaceDescription,
            ["id"] = candidate.InterfaceId,
            ["address"] = candidate.Address.ToString(),
            ["selected"] = candidate.IsSelected,
            ["reason"] = candidate.Reason
        });
    }

    var localAddress = candidates.First(static c => c.IsSelected).Address;
    var deviceId = NetworkInterfaceSelector.GetStableDeviceId(localAddress);
    var mdnsProfile = MdnsServiceProfile.Create(deviceId, options.ReceiverName, localAddress, options.RtspPort);

    if (!string.IsNullOrWhiteSpace(options.RaopKeyFile))
    {
        var keyPath = Path.GetFullPath(options.RaopKeyFile);
        var keyBlob = RaopPrivateKeyLoader.LoadBase64KeyBlobFile(keyPath);
        appleChallengeResponder = new BcryptAppleChallengeResponder(localAddress, deviceId, keyBlob);
        aesKeyDecryptor = new BcryptRaopAesKeyDecryptor(keyBlob);
        logger.Log("information", LogStages.Startup, "raop_key_loaded", new Dictionary<string, object?>
        {
            ["keyFile"] = keyPath,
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
        ["configDirectory"] = options.ConfigDirectory,
        ["logPath"] = logger.LogPath,
        ["instanceName"] = mdnsProfile.InstanceName,
        ["hostName"] = mdnsProfile.HostFullName,
        ["appleChallengeResponder"] = appleChallengeResponder is not null,
        ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
        ["pcmAudioSink"] = audioSink?.Name
    });

    await using var mdnsPublisher = new MdnsPublisher(mdnsProfile, logger);
    var rtspServer = new RtspServer(localAddress, options.RtspPort, logger, appleChallengeResponder, aesKeyDecryptor, audioSink);

    logger.Log("information", LogStages.Startup, "poc_running", new Dictionary<string, object?>
    {
        ["stop"] = pocOptions.RunSeconds is null ? "press Ctrl+C" : $"auto after {pocOptions.RunSeconds}s"
    });

    await Task.WhenAll(
        mdnsPublisher.RunAsync(cancellation.Token),
        rtspServer.RunAsync(cancellation.Token)).ConfigureAwait(false);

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
    audioSink?.Dispose();
    appleChallengeResponder?.Dispose();
    aesKeyDecryptor?.Dispose();
}
