using System.Buffers.Binary;

namespace EchoPanel.Core.Adb;

/// <summary>
/// One message of the adb protocol (AOSP <c>packages/modules/adb/protocol.txt</c>): a 24-byte header of
/// six little-endian words (command, arg0, arg1, data length, data byte sum, command XOR 0xFFFFFFFF)
/// followed by the data.
/// </summary>
public readonly record struct AdbMessage(uint Command, uint Arg0, uint Arg1, byte[] Data)
{
    public const uint Cnxn = 0x4e584e43, Auth = 0x48545541, Open = 0x4e45504f, Okay = 0x59414b4f, Close = 0x45534c43, Write = 0x45545257;

    /// <summary>The most data a message may carry, whatever a device says: far above any real maxdata.</summary>
    public const int MaxPayload = 1024 * 1024;

    public byte[] ToBytes()
    {
        var bytes = new byte[24 + Data.Length];
        uint sum = 0;
        foreach (var b in Data) sum += b;
        var h = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..], Command);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], Arg0);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], Arg1);
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..], (uint)Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], sum);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], Command ^ 0xFFFFFFFF);
        Data.CopyTo(bytes, 24);
        return bytes;
    }

    /// <summary>Reads one message; <see cref="EndOfStreamException"/> when the connection closes.</summary>
    public static async Task<AdbMessage> ReadAsync(Stream stream, CancellationToken ct)
    {
        var h = new byte[24];
        await stream.ReadExactlyAsync(h, ct);
        var command = BinaryPrimitives.ReadUInt32LittleEndian(h);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(12));
        if (BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(20)) != (command ^ 0xFFFFFFFF))
            throw new InvalidDataException("Not an adb message (bad magic).");
        if (length > MaxPayload) throw new InvalidDataException($"An adb message of {length:N0} bytes is too big.");
        var data = new byte[length];
        await stream.ReadExactlyAsync(data, ct);
        return new AdbMessage(command, BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4)), BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8)), data);
    }
}
