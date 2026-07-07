// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Raop;

public sealed class BcryptAppleChallengeResponder : IAppleChallengeResponder, IDisposable
{
    private readonly IPAddress fallbackLocalAddress;
    private readonly string deviceId;
    private readonly BcryptRsaPkcs1Signer signer;

    public BcryptAppleChallengeResponder(IPAddress localAddress, string deviceId, byte[] privateKeyBlob)
    {
        fallbackLocalAddress = localAddress;
        this.deviceId = deviceId;
        signer = new BcryptRsaPkcs1Signer(privateKeyBlob);
    }

    public string? CreateResponse(string challengeBase64)
    {
        return CreateResponse(challengeBase64, fallbackLocalAddress);
    }

    public string? CreateResponse(string challengeBase64, IPAddress localAddress)
    {
        var challengeData = AppleChallengeData.Build(challengeBase64, localAddress, deviceId);
        var signature = signer.SignRawPkcs1(challengeData);
        return Convert.ToBase64String(signature).TrimEnd('=');
    }

    public void Dispose()
    {
        signer.Dispose();
    }
}
