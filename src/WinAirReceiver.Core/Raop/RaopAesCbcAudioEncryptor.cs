// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;

namespace WinAirReceiver.Raop;

public sealed class RaopAesCbcAudioEncryptor
{
    private readonly byte[] key;
    private readonly byte[] iv;

    public RaopAesCbcAudioEncryptor(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv)
    {
        if (key.Length != RaopAesCbcAudioDecryptor.BlockSizeBytes)
        {
            throw new ArgumentException("RAOP AES key must be 16 bytes.", nameof(key));
        }

        if (iv.Length != RaopAesCbcAudioDecryptor.BlockSizeBytes)
        {
            throw new ArgumentException("RAOP AES IV must be 16 bytes.", nameof(iv));
        }

        this.key = key.ToArray();
        this.iv = iv.ToArray();
    }

    public byte[] Encrypt(ReadOnlySpan<byte> payload)
    {
        var encryptedBlockBytes = payload.Length - (payload.Length % RaopAesCbcAudioDecryptor.BlockSizeBytes);
        var encrypted = payload.ToArray();
        if (encryptedBlockBytes == 0)
        {
            return encrypted;
        }

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        using var transform = aes.CreateEncryptor(key, iv);
        var blockInput = payload[..encryptedBlockBytes].ToArray();
        var blockOutput = transform.TransformFinalBlock(blockInput, 0, blockInput.Length);
        blockOutput.CopyTo(encrypted, 0);
        return encrypted;
    }
}
