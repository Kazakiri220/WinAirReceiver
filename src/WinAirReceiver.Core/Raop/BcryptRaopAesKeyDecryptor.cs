// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Raop;

public sealed class BcryptRaopAesKeyDecryptor : IRaopAesKeyDecryptor, IDisposable
{
    private readonly System.Security.Cryptography.RSA rsa;

    public BcryptRaopAesKeyDecryptor(byte[] privateKeyBlob)
    {
        rsa = BcryptRsaPrivateKeyBlob.ImportFullPrivateKey(privateKeyBlob);
    }

    public byte[] DecryptAesKey(ReadOnlySpan<byte> encryptedAesKey)
    {
        if (encryptedAesKey.IsEmpty)
        {
            throw new ArgumentException("Encrypted RSA input cannot be empty.", nameof(encryptedAesKey));
        }

        return rsa.Decrypt(encryptedAesKey.ToArray(), System.Security.Cryptography.RSAEncryptionPadding.OaepSHA1);
    }

    public void Dispose()
    {
        rsa.Dispose();
    }
}
