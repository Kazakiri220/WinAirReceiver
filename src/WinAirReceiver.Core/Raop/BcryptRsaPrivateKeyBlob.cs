// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WinAirReceiver.Raop;

internal static class BcryptRsaPrivateKeyBlob
{
    private const uint BcryptRsaFullPrivateMagic = 0x33415352; // "RSA3"
    private const int HeaderSize = 24;

    public static RSA ImportFullPrivateKey(ReadOnlySpan<byte> blob)
    {
        var parameters = ParseFullPrivateKey(blob);
        var rsa = RSA.Create();
        try
        {
            rsa.ImportParameters(parameters);
            return rsa;
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    private static RSAParameters ParseFullPrivateKey(ReadOnlySpan<byte> blob)
    {
        if (blob.Length < HeaderSize)
        {
            throw new ArgumentException("RSA private key blob is too short.", nameof(blob));
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(blob[0..4]);
        if (magic != BcryptRsaFullPrivateMagic)
        {
            throw new ArgumentException("RSA private key blob is not a BCrypt RSA full private blob.", nameof(blob));
        }

        var bitLength = BinaryPrimitives.ReadUInt32LittleEndian(blob[4..8]);
        var publicExponentBytes = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(blob[8..12]));
        var modulusBytes = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(blob[12..16]));
        var prime1Bytes = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(blob[16..20]));
        var prime2Bytes = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(blob[20..24]));

        if (bitLength == 0 || modulusBytes == 0 || prime1Bytes == 0 || prime2Bytes == 0)
        {
            throw new ArgumentException("RSA private key blob has invalid component lengths.", nameof(blob));
        }

        var expectedBytes = checked(HeaderSize
            + publicExponentBytes
            + modulusBytes
            + prime1Bytes
            + prime2Bytes
            + prime1Bytes
            + prime2Bytes
            + prime1Bytes
            + modulusBytes);

        if (blob.Length < expectedBytes)
        {
            throw new ArgumentException("RSA private key blob is truncated.", nameof(blob));
        }

        var offset = HeaderSize;
        var exponent = ReadComponent(blob, ref offset, publicExponentBytes);
        var modulus = ReadComponent(blob, ref offset, modulusBytes);
        var p = ReadComponent(blob, ref offset, prime1Bytes);
        var q = ReadComponent(blob, ref offset, prime2Bytes);
        var dp = ReadComponent(blob, ref offset, prime1Bytes);
        var dq = ReadComponent(blob, ref offset, prime2Bytes);
        var inverseQ = ReadComponent(blob, ref offset, prime1Bytes);
        var d = ReadComponent(blob, ref offset, modulusBytes);

        return new RSAParameters
        {
            Exponent = exponent,
            Modulus = modulus,
            P = p,
            Q = q,
            DP = dp,
            DQ = dq,
            InverseQ = inverseQ,
            D = d
        };
    }

    private static byte[] ReadComponent(ReadOnlySpan<byte> blob, ref int offset, int length)
    {
        var component = blob.Slice(offset, length).ToArray();
        offset = checked(offset + length);
        return component;
    }
}
