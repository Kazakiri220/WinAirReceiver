// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Core.Tests;

var tests = new (string Name, Func<Task<bool>> Run)[]
{
    ("architecture defaults", () => Task.FromResult(ArchitectureSmokeTests.DefaultsAreDefined())),
    ("architecture focused mDNS implementation", () => Task.FromResult(ArchitectureSmokeTests.UsesFocusedMdnsImplementationWithoutExternalDependency())),
    ("RTSP parser", () => Task.FromResult(ParserSmokeTests.ParsesRtspRequest())),
    ("RTSP binary body parser", () => Task.FromResult(ParserSmokeTests.PreservesRtspRequestBodyBytes())),
    ("RTSP oversized content-length rejected", ParserSmokeTests.RejectsOversizedRtspContentLengthAsync),
    ("RTSP stalled request read timeout", ParserSmokeTests.TimesOutWhenRtspRequestStallsMidMessageAsync),
    ("RTSP digest qop auth", () => Task.FromResult(ParserSmokeTests.AuthenticatesDigestQopAuth())),
    ("RTSP digest AirPlay fallbacks", () => Task.FromResult(ParserSmokeTests.AuthenticatesDigestWithAirPlayCompatibleFallbacks())),
    ("RTSP digest receiver-name realm", () => Task.FromResult(ParserSmokeTests.AuthenticatesDigestWithReceiverNameRealm())),
    ("RTSP digest uppercase intermediate hashes", () => Task.FromResult(ParserSmokeTests.AuthenticatesDigestWithUppercaseIntermediateHashes())),
    ("RTSP digest wrong password rejected", () => Task.FromResult(ParserSmokeTests.RejectsDigestWithWrongPassword())),
    ("RTSP digest tampered response rejected", () => Task.FromResult(ParserSmokeTests.RejectsDigestWithTamperedResponse())),
    ("RTSP digest unknown nonce rejected", () => Task.FromResult(ParserSmokeTests.RejectsDigestWithUnknownNonce())),
    ("JSONL sensitive log redaction", () => Task.FromResult(ParserSmokeTests.FormatsStructuredLogsWithSensitiveRedaction())),
    ("JSONL existing line redaction", () => Task.FromResult(ParserSmokeTests.RedactsSensitiveValuesFromExistingJsonLogLine())),
    ("JSONL default retention", () => Task.FromResult(DiagnosticsSmokeTests.DeletesStructuredLogsOlderThanDefaultRetention())),
    ("SDP parser", () => Task.FromResult(ParserSmokeTests.ParsesSdpAttributes())),
    ("fmtp excessive samples-per-frame rejected", () => Task.FromResult(ParserSmokeTests.RejectsFmtpWithExcessiveSamplesPerFrame())),
    ("fmtp zero sample rate rejected", () => Task.FromResult(ParserSmokeTests.RejectsFmtpWithZeroSampleRate())),
    ("fmtp unsupported sample size and channels rejected", () => Task.FromResult(ParserSmokeTests.RejectsFmtpWithUnsupportedSampleSizeAndChannels())),
    ("fmtp overflow value rejected as format error", () => Task.FromResult(ParserSmokeTests.RejectsFmtpValueOverflowAsFormatException())),
    ("RTP header parser", () => Task.FromResult(ParserSmokeTests.ParsesRtpHeader())),
    ("RTP payload range parser", () => Task.FromResult(ParserSmokeTests.ExtractsRtpPayloadRange())),
    ("DMAP metadata parser", () => Task.FromResult(ParserSmokeTests.ParsesDmapTaggedMetadata())),
    ("DMAP malformed metadata parser", () => Task.FromResult(ParserSmokeTests.RejectsMalformedDmapTaggedMetadata())),
    ("network automatic multi-interface selection", () => Task.FromResult(NetworkSmokeTests.AutomaticSelectionAdvertisesAllEligibleIpv4Interfaces())),
    ("network explicit single-interface selection", () => Task.FromResult(NetworkSmokeTests.ExplicitSelectionAdvertisesOnlyRequestedInterface())),
    ("network explicit IPv6 selection", () => Task.FromResult(NetworkSmokeTests.ExplicitIpv6LoopbackCanBeSelected())),
    ("DACP remote control commands", ControlSmokeTests.SendsDacpRemoteControlCommandsAsync),
    ("DACP session local address", ControlSmokeTests.UsesSessionLocalAddressForDacpEndpointResolutionAsync),
    ("RAOP AES packet decryptor", () => Task.FromResult(ParserSmokeTests.DecryptsRaopAesBlocksAndPreservesTrailingBytes())),
    ("RAOP AES session key decryptor", () => Task.FromResult(ParserSmokeTests.DecryptsRaopAesSessionKeyFromBcryptPrivateBlob())),
    ("ALAC frame metadata parser", () => Task.FromResult(ParserSmokeTests.ParsesAlacFrameHeaderMetadata())),
    ("ALAC partial frame sample count cap", () => Task.FromResult(ParserSmokeTests.RejectsAlacPartialFrameSampleCountAboveSamplesPerFrame())),
    ("ALAC uncompressed PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesUncompressedAlacFrameToPcm())),
    ("ALAC uncompressed mono PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesUncompressedMonoAlacFrameToPcm())),
    ("ALAC compressed zero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacZeroFrameToPcm())),
    ("ALAC compressed mono zero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedMonoAlacZeroFrameToPcm())),
    ("ALAC compressed nonzero PCM decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacNonZeroResidualsToPcm())),
    ("ALAC compressed k2 extra bits decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacK2ExtraBitsWithoutBitDrift())),
    ("ALAC compressed stereo decorrelation decoder", () => Task.FromResult(ParserSmokeTests.DecodesCompressedAlacStereoDecorrelatedFrameToPcm())),
    ("mDNS response packet", () => Task.FromResult(MdnsSmokeTests.ResponseContainsRaopRecords())),
    ("mDNS IPv6 AAAA response packet", () => Task.FromResult(MdnsSmokeTests.ResponseContainsIpv6AaaaRecord())),
    ("mDNS AAAA query matching", () => Task.FromResult(MdnsSmokeTests.RespondsToAaaaQueries())),
    ("mDNS IPv6 interface scope", () => Task.FromResult(MdnsSmokeTests.Ipv6ServiceProfilePreservesInterfaceIndex())),
    ("mDNS IPv6 multicast endpoint", () => Task.FromResult(MdnsSmokeTests.Ipv6MulticastEndpointUsesInterfaceScope())),
    ("mDNS password TXT", () => Task.FromResult(MdnsSmokeTests.ResponseAdvertisesPasswordRequirement())),
    ("mDNS compressed resource records", () => Task.FromResult(MdnsSmokeTests.ReaderParsesCompressedResourceRecords())),
    ("mDNS invalid compression pointer", () => Task.FromResult(MdnsSmokeTests.ReaderRejectsInvalidCompressionPointer())),
    ("RTSP integration", RtspIntegrationSmokeTests.HandlesOptionsSetupAndTeardownAsync),
    ("RTSP Apple-Challenge response", RtspIntegrationSmokeTests.HandlesAppleChallengeResponseAsync),
    ("RTSP Apple-Challenge wildcard local address", RtspIntegrationSmokeTests.UsesAcceptedLocalAddressForAppleChallengeWhenListeningOnAnyAsync),
    ("RTSP AirPlay password challenge", RtspIntegrationSmokeTests.ChallengesUnauthorizedRequestsWhenAirPlayPasswordIsEnabledAsync),
    ("RTSP AirPlay password digest", RtspIntegrationSmokeTests.AuthenticatesDigestAndAllowsSessionAsync),
    ("RTSP AirPlay wrong password rejected", RtspIntegrationSmokeTests.RejectsWrongPasswordAndKeepsChallengingAsync),
    ("RTSP ANNOUNCE audio configuration", RtspIntegrationSmokeTests.ConfiguresRaopAudioStreamFromAnnounceAsync),
    ("RTP UDP reception", RtspIntegrationSmokeTests.ReceivesRtpUdpPacketsAfterSetupAsync),
    ("RTSP IPv6 loopback RTP UDP reception", RtspIntegrationSmokeTests.HandlesIpv6LoopbackSetupAndRtpUdpAsync),
    ("RTP PCM diagnostics", RtspIntegrationSmokeTests.LogsPcmDiagnosticsFromRtpDataAsync),
    ("RTP PCM audio sink", RtspIntegrationSmokeTests.WritesDecodedPcmToAudioSinkAndKeepsDiagnosticsAsync),
    ("RTSP playback lifecycle resets", RtspIntegrationSmokeTests.ResetsAudioSinkAcrossRtspLifecycleAsync),
    ("RTSP active session replacement reset", RtspIntegrationSmokeTests.ResetsAudioSinkWhenActiveSessionIsReplacedAsync),
    ("RTSP ignores non-playback probe sessions", RtspIntegrationSmokeTests.DoesNotReplaceActiveSessionForOptionsOnlyConnectionsAsync),
    ("RTSP DACP remote control session", RtspIntegrationSmokeTests.PublishesDacpRemoteControlSessionAfterSetupAsync),
    ("RTSP DACP ignores probe sessions", RtspIntegrationSmokeTests.DoesNotReplaceDacpRemoteControlForOptionsOnlyConnectionsAsync),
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
