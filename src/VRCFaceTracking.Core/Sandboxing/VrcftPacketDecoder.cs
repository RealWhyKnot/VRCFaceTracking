using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using VRCFaceTracking.Core.Sandboxing.Ipc;

namespace VRCFaceTracking.Core.Sandboxing;

public sealed class VrcftPacketDecoder
{
    public static bool TryReadPacketType(ReadOnlySpan<byte> data, out IpcPacket.PacketType packetType)
    {
        packetType = IpcPacket.PacketType.Unknown;
        if (data.Length < IpcPacket.PacketMagicSize + IpcPacket.PacketTypeSize || !data.StartsWith(IpcPacket.HandshakeMagic))
        {
            return false;
        }

        var candidate = (IpcPacket.PacketType)BinaryPrimitives.ReadUInt32LittleEndian(data[IpcPacket.PacketMagicSize..]);
        if (!IsKnownPacketType(candidate))
        {
            return false;
        }

        packetType = candidate;
        return true;
    }

    public static bool TryDecodePacket(in byte[] data, [NotNullWhen(true)] out IpcPacket? packet)
    {
        packet = null;
        if (data == null || !TryReadPacketType(data.AsSpan(), out IpcPacket.PacketType type))
        {
            return false;
        }

        IpcPacket? candidate = CreatePacket(type);
        if (candidate == null)
        {
            return false;
        }

        try
        {
            candidate.Decode(data);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            return false;
        }

        packet = candidate;
        return true;
    }

    public static bool TryDecodeSpan(ReadOnlySpan<byte> data, [NotNullWhen(true)] out IpcPacket? packet)
    {
        packet = null;
        if (!TryReadPacketType(data, out IpcPacket.PacketType type))
        {
            return false;
        }

        try
        {
            packet = DecodeKnownSpan(type, data);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            return false;
        }

        return packet != null;
    }

    private static IpcPacket? DecodeKnownSpan(IpcPacket.PacketType type, ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case IpcPacket.PacketType.ReplyUpdate:
                var replyUpdate = new ReplyUpdatePacket();
                return replyUpdate.TryDecode(data) ? replyUpdate : null;
            case IpcPacket.PacketType.DebugStreamFrameV2:
                var frameV2 = new ImageFrameV2Packet();
                frameV2.Decode(data);
                return frameV2;
            case IpcPacket.PacketType.DebugStreamFrame:
                var frameLegacy = new ImageFrameUpdatePacket();
                frameLegacy.Decode(data);
                return frameLegacy;
            case IpcPacket.PacketType.EventUpdate:
                return new EventUpdatePacket
                {
                    SentTicks = data.Length >= 16 ? BinaryPrimitives.ReadInt64LittleEndian(data[8..]) : 0,
                };
            case IpcPacket.PacketType.SplitPacketChunk:
                return new PartialPacket();
            case IpcPacket.PacketType.Handshake:
            case IpcPacket.PacketType.EventGetSupported:
            case IpcPacket.PacketType.EventInit:
            case IpcPacket.PacketType.EventTeardown:
            case IpcPacket.PacketType.EventUpdateStatus:
            case IpcPacket.PacketType.EventLog:
            case IpcPacket.PacketType.EventSetVerbose:
            case IpcPacket.PacketType.EventSetImageStream:
            case IpcPacket.PacketType.EventCameraControl:
            case IpcPacket.PacketType.ReplyGetSupported:
            case IpcPacket.PacketType.ReplyInit:
            case IpcPacket.PacketType.ReplyTeardown:
                IpcPacket? candidate = CreatePacket(type);
                if (candidate == null)
                {
                    return null;
                }

                byte[] copy = data.ToArray();
                candidate.Decode(in copy);
                return candidate;
            case IpcPacket.PacketType.Unknown:
            default:
                return null;
        }
    }

    private static bool IsKnownPacketType(IpcPacket.PacketType type) => type switch
    {
        IpcPacket.PacketType.Handshake
            or IpcPacket.PacketType.SplitPacketChunk
            or IpcPacket.PacketType.EventGetSupported
            or IpcPacket.PacketType.EventInit
            or IpcPacket.PacketType.EventTeardown
            or IpcPacket.PacketType.EventUpdate
            or IpcPacket.PacketType.EventUpdateStatus
            or IpcPacket.PacketType.EventLog
            or IpcPacket.PacketType.EventSetVerbose
            or IpcPacket.PacketType.EventSetImageStream
            or IpcPacket.PacketType.EventCameraControl
            or IpcPacket.PacketType.ReplyGetSupported
            or IpcPacket.PacketType.ReplyInit
            or IpcPacket.PacketType.ReplyUpdate
            or IpcPacket.PacketType.ReplyTeardown
            or IpcPacket.PacketType.DebugStreamFrame
            or IpcPacket.PacketType.DebugStreamFrameV2 => true,
        IpcPacket.PacketType.Unknown => false,
        _ => false,
    };

    private static IpcPacket? CreatePacket(IpcPacket.PacketType type) => type switch
    {
        IpcPacket.PacketType.Handshake => new HandshakePacket(),
        IpcPacket.PacketType.SplitPacketChunk => new PartialPacket(),
        IpcPacket.PacketType.EventGetSupported => new EventInitGetSupported(),
        IpcPacket.PacketType.EventInit => new EventInitPacket(),
        IpcPacket.PacketType.EventTeardown => new EventTeardownPacket(),
        IpcPacket.PacketType.EventUpdate => new EventUpdatePacket(),
        IpcPacket.PacketType.EventUpdateStatus => new EventStatusUpdatePacket(),
        IpcPacket.PacketType.EventLog => new EventLogPacket(),
        IpcPacket.PacketType.EventSetVerbose => new EventSetVerbosePacket(),
        IpcPacket.PacketType.EventSetImageStream => new EventSetImageStreamPacket(),
        IpcPacket.PacketType.EventCameraControl => new CameraControlPacket(),
        IpcPacket.PacketType.ReplyGetSupported => new ReplySupportedPacket(),
        IpcPacket.PacketType.ReplyInit => new ReplyInitPacket(),
        IpcPacket.PacketType.ReplyUpdate => new ReplyUpdatePacket(),
        IpcPacket.PacketType.ReplyTeardown => new ReplyTeardownPacket(),
        IpcPacket.PacketType.DebugStreamFrame => new ImageFrameUpdatePacket(),
        IpcPacket.PacketType.DebugStreamFrameV2 => new ImageFrameV2Packet(),
        IpcPacket.PacketType.Unknown => null,
        _ => null,
    };
}
