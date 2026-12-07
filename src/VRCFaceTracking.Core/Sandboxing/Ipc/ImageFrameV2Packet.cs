using System.Buffers.Binary;
using System.Text;
using VRCFaceTracking.Core.Types;

namespace VRCFaceTracking.Core.Sandboxing.Ipc;

public sealed class ImageFrameV2Packet : IpcPacket
{
    public const int HeaderSize = 28;
    public const int MaxDimension = 2048;
    public const int MaxFrameBytes = 4 * 1024 * 1024;

    private byte[] _data = [];

    public ImageFrameV2Packet()
    {
    }

    public ImageFrameV2Packet(string streamId, string label, CameraStreamRole role, CameraPixelFormat format, int width, int height, CameraControlCapabilities capabilities, byte[] data)
    {
        StreamId = streamId;
        Label = label;
        Role = role;
        Format = format;
        Width = width;
        Height = height;
        Capabilities = capabilities;
        _data = data;
    }

    public string StreamId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public CameraStreamRole Role { get; set; }
    public CameraPixelFormat Format { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public CameraControlCapabilities Capabilities { get; set; }

    public byte[] GetData() => _data;

    public static bool IsValidFrame(CameraPixelFormat format, int width, int height, int length)
    {
        bool inBounds = width >= 1 && width <= MaxDimension && height >= 1 && height <= MaxDimension && length >= 1 && length <= MaxFrameBytes;
        return inBounds && format switch
        {
            CameraPixelFormat.Rgba8888 or CameraPixelFormat.Bgra8888 => length == width * height * 4,
            CameraPixelFormat.Gray8 => length == width * height,
            CameraPixelFormat.Jpeg => true,
            _ => false,
        };
    }

    public override PacketType GetPacketType() => PacketType.DebugStreamFrameV2;

    public override byte[] GetBytes() =>
        Encode(StreamId, Label, Role, Format, Width, Height, Capabilities, _data);

    public static byte[] Encode(string streamId, string label, CameraStreamRole role, CameraPixelFormat format, int width, int height, CameraControlCapabilities capabilities, ReadOnlySpan<byte> data)
    {
        byte[] id = IpcText.Encode(streamId);
        byte[] labelBytes = IpcText.Encode(label);
        byte[] packet = new byte[HeaderSize + id.Length + labelBytes.Length + data.Length];
        HandshakeMagic.CopyTo(packet.AsSpan());
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)PacketType.DebugStreamFrameV2);
        packet[8] = (byte)role;
        packet[9] = (byte)format;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(10), width);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(14), height);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(18), (int)capabilities);
        packet[22] = (byte)id.Length;
        packet[23] = (byte)labelBytes.Length;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(24), data.Length);
        id.CopyTo(packet.AsSpan(HeaderSize));
        labelBytes.CopyTo(packet.AsSpan(HeaderSize + id.Length));
        data.CopyTo(packet.AsSpan(HeaderSize + id.Length + labelBytes.Length));
        return packet;
    }

    public override void Decode(in byte[] data) => Decode(data.AsSpan());

    internal void Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new InvalidDataException("Image frame packet is truncated");
        }

        var role = (CameraStreamRole)data[8];
        var format = (CameraPixelFormat)data[9];
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[10..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(data[14..]);
        var capabilities = (CameraControlCapabilities)BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
        int idLength = data[22];
        int labelLength = data[23];
        int length = BinaryPrimitives.ReadInt32LittleEndian(data[24..]);
        if (!Enum.IsDefined(role) || !Enum.IsDefined(format) ||
            idLength < 1 || idLength > IpcText.MaxBytes || labelLength > IpcText.MaxBytes ||
            !IsValidFrame(format, width, height, length) ||
            data.Length < HeaderSize + idLength + labelLength + length)
        {
            throw new InvalidDataException("Image frame packet is malformed");
        }

        StreamId = Encoding.UTF8.GetString(data.Slice(HeaderSize, idLength));
        Label = Encoding.UTF8.GetString(data.Slice(HeaderSize + idLength, labelLength));
        Role = role;
        Format = format;
        Width = width;
        Height = height;
        Capabilities = capabilities;
        _data = data.Slice(HeaderSize + idLength + labelLength, length).ToArray();
    }
}
