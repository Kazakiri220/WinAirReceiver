// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Alac;

namespace WinAirReceiver.Raop;

public sealed class RaopAudioStreamContext
{
    private readonly RaopAesCbcAudioDecryptor? decryptor;

    public RaopAudioStreamContext(RaopAudioFormat format, byte[]? aesKey, byte[]? aesIv, bool encryptionEnabled = true)
    {
        Format = format;
        EncryptionEnabled = encryptionEnabled;
        AesKeyBytes = aesKey?.Length;
        AesIvBytes = aesIv?.Length;

        if (!EncryptionEnabled)
        {
            return;
        }

        if (aesKey is null || aesIv is null)
        {
            DecryptUnavailableReason = "missing_session_key_or_iv";
            return;
        }

        if (aesKey.Length != RaopAesCbcAudioDecryptor.BlockSizeBytes || aesIv.Length != RaopAesCbcAudioDecryptor.BlockSizeBytes)
        {
            DecryptUnavailableReason = "invalid_session_key_or_iv_length";
            return;
        }

        decryptor = new RaopAesCbcAudioDecryptor(aesKey, aesIv);
    }

    public RaopAudioFormat Format { get; }

    public int? AesKeyBytes { get; }

    public int? AesIvBytes { get; }

    public bool EncryptionEnabled { get; }

    public bool CanDecrypt => !EncryptionEnabled || decryptor is not null;

    public string? DecryptUnavailableReason { get; }

    public RaopAudioPacketDiagnostics DecodePayload(ReadOnlySpan<byte> payload)
    {
        if (EncryptionEnabled && decryptor is null)
        {
            throw new InvalidOperationException("RAOP audio stream does not have a usable AES key and IV.");
        }

        var decrypted = EncryptionEnabled
            ? decryptor!.Decrypt(payload)
            : new RaopDecryptedAudioPayload(payload.ToArray(), 0, payload.Length);
        _ = AlacFrameHeaderParser.TryParse(decrypted.Frame, Format, out var metadata, out var error);
        AlacDecodeResult? pcm = null;
        string? pcmError = null;
        if (metadata is not null)
        {
            _ = AlacFrameDecoder.TryDecode(decrypted.Frame, Format, out pcm, out pcmError);
        }

        return new RaopAudioPacketDiagnostics(
            payload.Length,
            decrypted.EncryptedBlockBytes,
            decrypted.TrailingPlainBytes,
            decrypted.Frame.Length,
            metadata,
            error,
            pcm,
            pcmError);
    }
}

public sealed record RaopAudioPacketDiagnostics(
    int PayloadBytes,
    int EncryptedBlockBytes,
    int TrailingPlainBytes,
    int DecryptedFrameBytes,
    AlacFrameMetadata? AlacMetadata,
    string? AlacError,
    AlacDecodeResult? Pcm,
    string? PcmError);
