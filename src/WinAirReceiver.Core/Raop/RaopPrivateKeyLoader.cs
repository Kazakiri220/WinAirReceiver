// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Raop;

public static class RaopPrivateKeyLoader
{
    public const string ExternalFileSource = "external_file";
    public const string BundledCompatibilitySource = "bundled_compat";

    public static RaopPrivateKeyLoadResult LoadConfiguredOrBundledKeyBlob(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            try
            {
                var keyBlob = LoadBase64KeyBlobFile(configuredPath);
                ValidateKeyBlob(keyBlob);
                return new RaopPrivateKeyLoadResult(
                    keyBlob,
                    ExternalFileSource,
                    BundledRaopCompatibilityKey: false);
            }
            catch (Exception ex) when (IsConfiguredKeyLoadFailure(ex))
            {
                throw new InvalidOperationException(
                    "Configured RAOP key file could not be loaded because it is "
                    + $"{DescribeConfiguredKeyFailure(ex)}. Clear the RAOP key file setting to fall back to the built-in compatibility key.",
                    ex);
            }
        }

        try
        {
            var keyBlob = LoadBase64KeyBlob(RaopCompatibilityKey.Base64);
            ValidateKeyBlob(keyBlob);
            return new RaopPrivateKeyLoadResult(
                keyBlob,
                BundledCompatibilitySource,
                BundledRaopCompatibilityKey: true);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or System.Security.Cryptography.CryptographicException)
        {
            throw new InvalidOperationException("Built-in RAOP compatibility key could not be loaded. This is a build bug.", ex);
        }
    }

    public static byte[] LoadBase64KeyBlob(string base64)
    {
        var compact = new string(base64.Where(static c => !char.IsWhiteSpace(c)).ToArray());
        return Convert.FromBase64String(compact);
    }

    public static byte[] LoadBase64KeyBlobFile(string path)
    {
        return LoadBase64KeyBlob(File.ReadAllText(path));
    }

    private static bool IsConfiguredKeyLoadFailure(Exception ex)
    {
        return ex is ArgumentException
            or FormatException
            or IOException
            or NotSupportedException
            or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException;
    }

    private static string DescribeConfiguredKeyFailure(Exception ex)
    {
        return ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => "not found",
            UnauthorizedAccessException or IOException => "unreadable",
            FormatException or System.Security.Cryptography.CryptographicException => "malformed",
            _ => "invalid"
        };
    }

    private static void ValidateKeyBlob(byte[] keyBlob)
    {
        try
        {
            using var rsa = BcryptRsaPrivateKeyBlob.ImportFullPrivateKey(keyBlob);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Security.Cryptography.CryptographicException)
        {
            throw new FormatException("RAOP key blob is malformed.", ex);
        }
    }
}

public sealed record RaopPrivateKeyLoadResult(
    byte[] KeyBlob,
    string Source,
    bool BundledRaopCompatibilityKey)
{
    public int Bytes => KeyBlob.Length;
}
