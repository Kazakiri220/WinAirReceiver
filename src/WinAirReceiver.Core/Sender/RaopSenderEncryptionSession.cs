// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Sender;

public sealed class RaopSenderEncryptionSession
{
    private readonly byte[] aesIv;
    private readonly byte[] encryptedAesKey;
    private readonly RaopAesCbcAudioEncryptor encryptor;

    private RaopSenderEncryptionSession(byte[] aesKey, byte[] aesIv, byte[] encryptedAesKey)
    {
        this.aesIv = aesIv;
        this.encryptedAesKey = encryptedAesKey;
        encryptor = new RaopAesCbcAudioEncryptor(aesKey, aesIv);
        CryptographicOperations.ZeroMemory(aesKey);
    }

    public string AesIvBase64 => Convert.ToBase64String(aesIv);

    public string EncryptedAesKeyBase64 => Convert.ToBase64String(encryptedAesKey);

    public byte[] EncryptAudioPayload(ReadOnlySpan<byte> payload) => encryptor.Encrypt(payload);

    public static RaopSenderEncryptionSession CreateBundledCompatibilitySession()
    {
        var keyBlob = Convert.FromBase64String(RaopCompatibilityKey.Base64);
        using var privateKey = BcryptRsaPrivateKeyBlob.ImportFullPrivateKey(keyBlob);
        using var publicKey = RSA.Create();
        publicKey.ImportParameters(privateKey.ExportParameters(includePrivateParameters: false));

        var aesKey = RandomNumberGenerator.GetBytes(RaopAesCbcAudioDecryptor.BlockSizeBytes);
        var aesIv = RandomNumberGenerator.GetBytes(RaopAesCbcAudioDecryptor.BlockSizeBytes);
        try
        {
            var encryptedAesKey = publicKey.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA1);
            return new RaopSenderEncryptionSession(aesKey, aesIv, encryptedAesKey);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(aesKey);
            throw;
        }
    }
}
