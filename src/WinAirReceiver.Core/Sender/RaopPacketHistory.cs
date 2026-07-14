// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Sender;

public sealed class RaopPacketHistory
{
    private readonly object gate = new();
    private readonly RaopAudioPacket?[] packets;
    private int nextIndex;

    public RaopPacketHistory(int capacity = 512)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "RAOP packet history capacity must be positive.");
        }

        packets = new RaopAudioPacket[capacity];
    }

    public int Capacity => packets.Length;

    public void Add(RaopAudioPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        lock (gate)
        {
            packets[nextIndex] = packet;
            nextIndex = (nextIndex + 1) % packets.Length;
        }
    }

    public bool TryGet(ushort sequenceNumber, out RaopAudioPacket? packet)
    {
        lock (gate)
        {
            for (var index = 0; index < packets.Length; index++)
            {
                if (packets[index]?.SequenceNumber == sequenceNumber)
                {
                    packet = packets[index];
                    return true;
                }
            }
        }

        packet = null;
        return false;
    }
}
