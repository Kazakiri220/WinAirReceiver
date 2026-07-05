// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinAirReceiver.Raop;

internal sealed class BcryptRsaPkcs1Signer : IDisposable
{
    private const string BcryptRsaAlgorithm = "RSA";
    private const string BcryptRsaFullPrivateBlob = "RSAFULLPRIVATEBLOB";
    private const int BcryptPadPkcs1 = 0x00000002;

    private nint algorithmHandle;
    private nint keyHandle;

    public BcryptRsaPkcs1Signer(byte[] keyBlob)
    {
        ThrowIfFailed(BCryptOpenAlgorithmProvider(out algorithmHandle, BcryptRsaAlgorithm, null, 0));
        try
        {
            ThrowIfFailed(BCryptImportKeyPair(algorithmHandle, 0, BcryptRsaFullPrivateBlob, out keyHandle, keyBlob, keyBlob.Length, 0));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public byte[] SignRawPkcs1(byte[] data)
    {
        var paddingInfo = new BcryptPkcs1PaddingInfo { AlgorithmId = null };
        ThrowIfFailed(BCryptSignHash(keyHandle, ref paddingInfo, data, data.Length, null, 0, out var outputLength, BcryptPadPkcs1));

        var output = new byte[outputLength];
        ThrowIfFailed(BCryptSignHash(keyHandle, ref paddingInfo, data, data.Length, output, output.Length, out var written, BcryptPadPkcs1));
        if (written != output.Length)
        {
            Array.Resize(ref output, written);
        }

        return output;
    }

    public void Dispose()
    {
        if (keyHandle != 0)
        {
            _ = BCryptDestroyKey(keyHandle);
            keyHandle = 0;
        }

        if (algorithmHandle != 0)
        {
            _ = BCryptCloseAlgorithmProvider(algorithmHandle, 0);
            algorithmHandle = 0;
        }
    }

    private static void ThrowIfFailed(int status)
    {
        if (status != 0)
        {
            throw new Win32Exception(status, $"BCrypt call failed with NTSTATUS 0x{status:X8}.");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BcryptPkcs1PaddingInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? AlgorithmId;
    }

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
    private static extern int BCryptOpenAlgorithmProvider(out nint algorithm, string algorithmId, string? implementation, int flags);

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
    private static extern int BCryptImportKeyPair(nint algorithm, nint importKey, string blobType, out nint key, byte[] input, int inputLength, int flags);

    [DllImport("bcrypt.dll")]
    private static extern int BCryptSignHash(nint key, ref BcryptPkcs1PaddingInfo paddingInfo, byte[] input, int inputLength, byte[]? output, int outputLength, out int resultLength, int flags);

    [DllImport("bcrypt.dll")]
    private static extern int BCryptDestroyKey(nint key);

    [DllImport("bcrypt.dll")]
    private static extern int BCryptCloseAlgorithmProvider(nint algorithm, int flags);
}