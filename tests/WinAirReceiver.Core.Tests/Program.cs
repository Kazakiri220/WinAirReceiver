// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Core.Tests;

var tests = new (string Name, Func<Task<bool>> Run)[]
{
    ("architecture defaults", () => Task.FromResult(ArchitectureSmokeTests.DefaultsAreDefined())),
    ("RTSP parser", () => Task.FromResult(ParserSmokeTests.ParsesRtspRequest())),
    ("RTSP binary body parser", () => Task.FromResult(ParserSmokeTests.PreservesRtspRequestBodyBytes())),
    ("SDP parser", () => Task.FromResult(ParserSmokeTests.ParsesSdpAttributes())),
    ("RTP header parser", () => Task.FromResult(ParserSmokeTests.ParsesRtpHeader())),
    ("RTP payload range parser", () => Task.FromResult(ParserSmokeTests.ExtractsRtpPayloadRange())),
    ("DMAP metadata parser", () => Task.FromResult(ParserSmokeTests.ParsesDmapTaggedMetadata())),
    ("DMAP malformed metadata parser", () => Task.FromResult(ParserSmokeTests.RejectsMalformedDmapTaggedMetadata())),
    ("RAOP AES packet decryptor", () => Task.FromResult(ParserSmokeTests.DecryptsRaopAesBlocksAndPreservesTrailingBytes())),
    ("RAOP AES session key decryptor", () => Task.FromResult(ParserSmokeTests.DecryptsRaopAesSessionKeyFromBcryptPrivateBlob())),
    ("ALAC frame metadata parser", () => Task.FromResult(ParserSmokeTests.ParsesAlacFrameHeaderMetadata())),
    ("ALAC uncompressed PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesUncompressedAlacFrameToPcm())),
    ("ALAC uncompressed mono PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesUncompressedMonoAlacFrameToPcm())),
    ("ALAC compressed zero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacZeroFrameToPcm())),
    ("ALAC compressed mono zero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedMonoAlacZeroFrameToPcm())),
    ("ALAC compressed nonzero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacNonZeroResidualsToPcm())),
    ("ALAC compressed k2 extra bits decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacK2ExtraBitsWithoutBitDrift())),
    ("ALAC compressed stereo decorrelation decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacStereoDecorrelatedFrameToPcm())),
    ("mDNS response packet", () => Task.FromResult(MdnsSmokeTests.ResponseContainsRaopRecords())),
    ("RTSP integration", RtspIntegrationSmokeTests.HandlesOptionsSetupAndTeardownAsync),
    ("RTSP Apple-Challenge response", RtspIntegrationSmokeTests.HandlesAppleChallengeResponseAsync),
    ("RTSP ANNOUNCE audio configuration", RtspIntegrationSmokeTests.ConfiguresRaopAudioStreamFromAnnounceAsync),
    ("RTP UDP reception", RtspIntegrationSmokeTests.ReceivesRtpUdpPacketsAfterSetupAsync),
    ("RTP PCM diagnostics", RtspIntegrationSmokeTests.LogsPcmDiagnosticsFromRtpDataAsync),
    ("RTP PCM audio sink", RtspIntegrationSmokeTests.WritesDecodedPcmToAudioSinkAndKeepsDiagnosticsAsync),
    ("RTSP playback lifecycle resets", RtspIntegrationSmokeTests.ResetsAudioSinkAcrossRtspLifecycleAsync),
    ("RTSP active session replacement reset", RtspIntegrationSmokeTests.ResetsAudioSinkWhenActiveSessionIsReplacedAsync),
    ("RTSP ignores non-playback probe sessions", RtspIntegrationSmokeTests.DoesNotReplaceActiveSessionForOptionsOnlyConnectionsAsync),
    ("RTSP retained playback volume", RtspIntegrationSmokeTests.ReappliesRetainedPlaybackVolumeAcrossReconnectAsync),
    ("RTSP now playing SET_PARAMETER", RtspIntegrationSmokeTests.HandlesNowPlayingSetParametersAsync),
    ("RTSP unsupported now playing metadata", RtspIntegrationSmokeTests.LogsUnsupportedNowPlayingMetadataAsync)
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        if (await test.Run().ConfigureAwait(false))
        {
            Console.WriteLine($"PASS {test.Name}");
        }
        else
        {
            failed++;
            Console.Error.WriteLine($"FAIL {test.Name}");
        }
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {test.Name}: {ex.GetType().Name}: {ex.Message}");
    }
}

if (failed > 0)
{
    Environment.ExitCode = 1;
}
