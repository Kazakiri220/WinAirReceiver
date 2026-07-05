// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;

namespace WinAirReceiver.Raop;

public sealed class RaopAesCbcAudioDecryptor
{
    public const int BlockSizeBytes = 16;

    private readonly byte[] key;
    private readonly byte[] iv;

    public RaopAesCbcAudioDecryptor(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv)
    {
        if (key.Length != BlockSizeBytes)
        {
            throw new ArgumentException("RAOP AES key must be 16 bytes.", nameof(key));
        }

        if (iv.Length != BlockSizeBytes)
        {
            throw new ArgumentException("RAOP AES IV must be 16 bytes.", nameof(iv));
        }

        this.key = key.ToArray();
        this.iv = iv.ToArray();
    }

    public RaopDecryptedAudioPayload Decrypt(ReadOnlySpan<byte> payload)
    {
        var encryptedBlockBytes = payload.Length - (payload.Length % BlockSizeBytes);
        var trailingPlainBytes = payload.Length - encryptedBlockBytes;
        var decrypted = payload.ToArray();

        if (encryptedBlockBytes > 0)
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None;

            using var transform = aes.CreateDecryptor(key, iv);
            var blockInput = payload[..encryptedBlockBytes].ToArray();
            var blockOutput = transform.TransformFinalBlock(blockInput, 0, blockInput.Length);
            blockOutput.CopyTo(decrypted, 0);
        }

        return new RaopDecryptedAudioPayload(decrypted, encryptedBlockBytes, trailingPlainBytes);
    }
}

public sealed record RaopDecryptedAudioPayload(byte[] Frame, int EncryptedBlockBytes, int TrailingPlainBytes);
