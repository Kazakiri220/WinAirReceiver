// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;

namespace WinAirReceiver.Integration;

public static class MqttPacketEncoder
{
    public const int MaximumRemainingLength = 268_435_455;

    public static byte[] CreateConnect(
        string clientId,
        ushort keepAliveSeconds,
        string? username = null,
        string? password = null)
    {
        ValidateUtf8Field(clientId, nameof(clientId), allowEmpty: false);
        if (password is not null && username is null)
        {
            throw new ArgumentException("MQTT password requires a username.", nameof(password));
        }

        if (username is not null)
        {
            ValidateUtf8Field(username, nameof(username), allowEmpty: true);
        }

        if (password is not null)
        {
            ValidateUtf8Field(password, nameof(password), allowEmpty: true);
        }

        using var body = new MemoryStream();
        WriteUtf8(body, "MQTT");
        body.WriteByte(4); // MQTT 3.1.1
        var flags = 0x02; // clean session
        if (username is not null)
        {
            flags |= 0x80;
        }

        if (password is not null)
        {
            flags |= 0x40;
        }

        body.WriteByte((byte)flags);
        WriteUInt16(body, keepAliveSeconds);
        WriteUtf8(body, clientId);
        if (username is not null)
        {
            WriteUtf8(body, username);
        }

        if (password is not null)
        {
            WriteUtf8(body, password);
        }

        return CreatePacket(0x10, body.ToArray());
    }

    public static byte[] CreatePublish(string topic, ReadOnlySpan<byte> payload)
    {
        ValidateUtf8Field(topic, nameof(topic), allowEmpty: false);
        using var body = new MemoryStream();
        WriteUtf8(body, topic);
        body.Write(payload);
        return CreatePacket(0x30, body.ToArray());
    }

    public static byte[] CreatePingRequest() => [0xc0, 0x00];

    public static byte[] CreateDisconnect() => [0xe0, 0x00];

    public static byte[] EncodeRemainingLength(int value)
    {
        if (value is < 0 or > MaximumRemainingLength)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Span<byte> bytes = stackalloc byte[4];
        var count = 0;
        do
        {
            var encoded = value % 128;
            value /= 128;
            if (value > 0)
            {
                encoded |= 0x80;
            }

            bytes[count++] = checked((byte)encoded);
        }
        while (value > 0);

        return bytes[..count].ToArray();
    }

    private static byte[] CreatePacket(byte fixedHeader, byte[] body)
    {
        var remainingLength = EncodeRemainingLength(body.Length);
        var packet = new byte[checked(1 + remainingLength.Length + body.Length)];
        packet[0] = fixedHeader;
        remainingLength.CopyTo(packet, 1);
        body.CopyTo(packet, 1 + remainingLength.Length);
        return packet;
    }

    private static void ValidateUtf8Field(string value, string parameterName, bool allowEmpty)
    {
        if (value is null || (!allowEmpty && value.Length == 0) || value.Contains('\0'))
        {
            throw new ArgumentException("MQTT UTF-8 field is invalid.", parameterName);
        }

        if (Encoding.UTF8.GetByteCount(value) > ushort.MaxValue)
        {
            throw new ArgumentException("MQTT UTF-8 field exceeds 65535 bytes.", parameterName);
        }
    }

    private static void WriteUtf8(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUInt16(stream, checked((ushort)bytes.Length));
        stream.Write(bytes);
    }

    private static void WriteUInt16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
