// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Raop;

public static class RaopPrivateKeyLoader
{
    public static byte[] LoadBase64KeyBlob(string base64)
    {
        var compact = new string(base64.Where(static c => !char.IsWhiteSpace(c)).ToArray());
        return Convert.FromBase64String(compact);
    }

    public static byte[] LoadBase64KeyBlobFile(string path)
    {
        return LoadBase64KeyBlob(File.ReadAllText(path));
    }
}