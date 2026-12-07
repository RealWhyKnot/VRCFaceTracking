using System.Buffers.Binary;

namespace VRCFaceTracking.Core.Sandboxing.Ipc;

public sealed class ImageFrameUpdatePacket : IpcPacket
{
    public const byte EyeKind = 0;
    public const byte LipKind = 1;
    public const int HeaderSize = 21;
    public const int MaxDimension = 1024;
    public const int MaxFrameBytes = MaxDimension * MaxDimension * 4;

    private byte[] _data = [];

    public ImageFrameUpdatePacket()
    {
    }

    public ImageFrameUpdatePacket(byte kind, int width, int height, byte[] data)
    {
        Kind = kind;
        Width = width;
        Height = height;
        _data = data;
    }

    public byte Kind { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public byte[] GetData() => _data;

    public override PacketType GetPacketType() => PacketType.DebugStreamFrame;

    public override byte[] GetBytes() => Encode(Kind, Width, Height, _data);

    public static byte[] Encode(byte kind, int width, int height, ReadOnlySpan<byte> data)
    {
        byte[] packet = new byte[HeaderSize + data.Length];
        HandshakeMagic.CopyTo(packet.AsSpan());
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)PacketType.DebugStreamFrame);
        packet[8] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(9), width);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(13), height);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(17), data.Length);
        data.CopyTo(packet.AsSpan(HeaderSize));
        return packet;
    }

    public override void Decode(in byte[] data) => Decode(data.AsSpan());

    internal void Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new InvalidDataException("Image frame packet is truncated");
        }

        Kind = data[8];
        Width = BinaryPrimitives.ReadInt32LittleEndian(data[9..]);
        Height = BinaryPrimitives.ReadInt32LittleEndian(data[13..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(data[17..]);
        if (Kind > LipKind ||
            Width < 1 || Width > MaxDimension ||
            Height < 1 || Height > MaxDimension ||
            length != Width * Height * 4 ||
            data.Length < HeaderSize + length)
        {
            throw new InvalidDataException("Image frame packet is malformed");
        }

        _data = data.Slice(HeaderSize, length).ToArray();
    }
}
