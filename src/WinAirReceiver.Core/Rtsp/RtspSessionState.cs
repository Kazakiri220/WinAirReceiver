// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtp;

namespace WinAirReceiver.Rtsp;

internal sealed class RtspSessionState : IDisposable
{
    private UdpPortLease? dataPort;
    private UdpPortLease? controlPort;
    private UdpPortLease? timingPort;
    private RtpUdpSession? rtpSession;
    private readonly IPcmAudioSink? audioSink;
    private readonly IPipelineMetricsSink? pipelineMetricsSink;

    public RtspSessionState(
        IPAddress localAddress,
        IPcmAudioSink? audioSink = null,
        IPipelineMetricsSink? pipelineMetricsSink = null)
    {
        LocalAddress = localAddress;
        this.audioSink = audioSink;
        this.pipelineMetricsSink = pipelineMetricsSink;
        SessionId = Guid.NewGuid().ToString("N")[..16];
    }

    public string SessionId { get; }

    public IPAddress LocalAddress { get; }

    public int? DataPort => dataPort?.Port;

    public int? ControlPort => controlPort?.Port;

    public int? TimingPort => timingPort?.Port;

    public RaopAudioStreamContext? AudioStream { get; private set; }

    public DacpRemoteControlSession? DacpRemoteControl { get; private set; }

    public bool IsAuthenticated { get; private set; }

    public void MarkAuthenticated()
    {
        IsAuthenticated = true;
    }

    public void ConfigureAudioStream(RaopAudioStreamContext? audioStream)
    {
        AudioStream = audioStream;
    }

    public bool ConfigureDacpRemoteControl(DacpRemoteControlSession? remoteControl)
    {
        var changed = remoteControl is not null
            && (DacpRemoteControl is null || !DacpRemoteControl.SameControlIdentity(remoteControl));
        DacpRemoteControl = remoteControl;
        return changed;
    }

    public void AllocatePorts()
    {
        DisposePorts();
        dataPort = new UdpPortLease(LocalAddress);
        controlPort = new UdpPortLease(LocalAddress);
        timingPort = new UdpPortLease(LocalAddress);
    }

    public void StartRtpReceivers(
        IStructuredLogger logger,
        string? remoteIp,
        Action<RtspRuntimeActivity>? runtimeActivitySink = null)
    {
        if (dataPort is null || controlPort is null || timingPort is null)
        {
            throw new InvalidOperationException("SETUP ports must be allocated before RTP receivers are started.");
        }

        rtpSession?.Dispose();
        rtpSession = new RtpUdpSession(
            dataPort.Client,
            controlPort.Client,
            timingPort.Client,
            logger,
            SessionId,
            remoteIp,
            AudioStream,
            audioSink,
            runtimeActivitySink,
            pipelineMetricsSink);
    }

    public void Dispose()
    {
        DisposePorts();
    }

    private void DisposePorts()
    {
        rtpSession?.Dispose();
        rtpSession = null;
        dataPort?.Dispose();
        controlPort?.Dispose();
        timingPort?.Dispose();
        dataPort = null;
        controlPort = null;
        timingPort = null;
    }
}
