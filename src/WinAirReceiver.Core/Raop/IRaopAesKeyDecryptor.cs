// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Raop;

public interface IRaopAesKeyDecryptor
{
    byte[] DecryptAesKey(ReadOnlySpan<byte> encryptedAesKey);
}
