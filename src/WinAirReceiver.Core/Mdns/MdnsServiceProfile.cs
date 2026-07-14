// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;

namespace WinAirReceiver.Mdns;

public sealed record MdnsServiceProfile(
    string DeviceId,
    string ReceiverName,
    string HostName,
    IPAddress Address,
    int RtspPort,
    bool RequiresPassword = false,
    long? InterfaceIndex = null)
{
    public string ServiceTypeOverride { get; init; } = ReceiverDefaults.RaopServiceType;

    public string? InstanceLabelOverride { get; init; }

    public IReadOnlyList<string>? TxtRecordsOverride { get; init; }

    public string ServiceType => ServiceTypeOverride;

    public string InstanceName => $"{InstanceLabelOverride ?? BuildRaopInstanceLabel(DeviceId, ReceiverName)}.{ServiceType}";

    public string HostFullName => $"{HostName}.local";

    public IReadOnlyList<string> TxtRecords => TxtRecordsOverride ??
    [
        "txtvers=1",
        "tp=UDP",
        "sm=false",
        "sv=false",
        "ek=1",
        "et=0,1",
        "md=0,1,2",
        "cn=0,1",
        "ch=2",
        "ss=16",
        "sr=44100",
        RequiresPassword ? "pw=true" : "pw=false",
        "vn=3"
    ];

    public static MdnsServiceProfile Create(
        string deviceId,
        string receiverName,
        IPAddress address,
        int rtspPort,
        bool requiresPassword = false,
        long? interfaceIndex = null)
    {
        var hostName = $"winaireceiver-{deviceId.ToLowerInvariant()}";
        var resolvedInterfaceIndex = interfaceIndex ?? GetAddressScopeId(address);
        return new MdnsServiceProfile(deviceId, receiverName, hostName, address, rtspPort, requiresPassword, resolvedInterfaceIndex);
    }

    public static MdnsServiceProfile CreateHttp(
        string deviceId,
        string receiverName,
        IPAddress address,
        int httpPort,
        long? interfaceIndex = null)
    {
        var hostName = $"winaireceiver-{deviceId.ToLowerInvariant()}";
        var resolvedInterfaceIndex = interfaceIndex ?? GetAddressScopeId(address);
        return new MdnsServiceProfile(deviceId, receiverName, hostName, address, httpPort, RequiresPassword: false, resolvedInterfaceIndex)
        {
            ServiceTypeOverride = ReceiverDefaults.HttpServiceType,
            InstanceLabelOverride = $"{BuildHttpInstanceLabel(receiverName)} Files",
            TxtRecordsOverride = ["path=/"]
        };
    }

    private static string BuildRaopInstanceLabel(string deviceId, string receiverName)
    {
        var sanitizedName = string.Join(' ', receiverName.Split(['.', '\\', '/'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (string.IsNullOrWhiteSpace(sanitizedName))
        {
            sanitizedName = ReceiverDefaults.DefaultReceiverName;
        }

        var prefix = deviceId + "@";
        var maxNameLength = Math.Max(1, 63 - prefix.Length);
        if (sanitizedName.Length > maxNameLength)
        {
            sanitizedName = sanitizedName[..maxNameLength];
        }

        return prefix + sanitizedName;
    }

    private static string BuildHttpInstanceLabel(string receiverName)
    {
        var sanitizedName = string.Join(' ', receiverName.Split(['.', '\\', '/'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return string.IsNullOrWhiteSpace(sanitizedName) ? ReceiverDefaults.DefaultReceiverName : sanitizedName;
    }

    private static long? GetAddressScopeId(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId > 0
            ? address.ScopeId
            : null;
    }
}
