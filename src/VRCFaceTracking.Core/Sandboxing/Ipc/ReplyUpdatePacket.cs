using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Sandboxing.Ipc;

public sealed class ReplyUpdatePacket : IpcPacket
{
    private const int ExpressionCount = (int)UnifiedExpressions.Max + 1;
    private const float InvalidFloat = 0xFFFFFFFF;

    private const int MaxDilation = 0;
    private const int MinDilation = 1;
    private const int LeftGazeX = 2;
    private const int LeftGazeY = 3;
    private const int LeftPupilDiameter = 4;
    private const int LeftOpenness = 5;
    private const int RightGazeX = 6;
    private const int RightGazeY = 7;
    private const int RightPupilDiameter = 8;
    private const int RightOpenness = 9;
    private const int HeadYaw = 10;
    private const int HeadPitch = 11;
    private const int HeadRoll = 12;
    private const int HeadPosX = 13;
    private const int HeadPosY = 14;
    private const int HeadPosZ = 15;

    private const int ScalarCount = 16;
    public const int PayloadSize = (ScalarCount + ExpressionCount) * sizeof(float);

    private const int WirePayloadOffset = 12;
    private const int StampCount = 2;
    public const int WireSize = WirePayloadOffset + PayloadSize + (StampCount * sizeof(long));

    private const byte StateEmpty = 0;
    private const byte StateCaptured = 1;
    private const byte StateDecodedExternal = 2;
    private const byte StateDecodedOwned = 3;
    private const byte StateDecodedOwnedEmpty = 4;

    private byte[]? _buffer;
    private byte _state;

    public long SampleTicks { get; set; }
    public long ReplySentTicks { get; set; }

    internal static long NonFiniteRejected;

    public ReplyUpdatePacket()
    {
    }

    private ReplyUpdatePacket(byte[] wire, long sampleTicks)
    {
        _buffer = wire;
        _state = StateCaptured;
        SampleTicks = sampleTicks;
    }

    public override PacketType GetPacketType() => PacketType.ReplyUpdate;

    public static ReplyUpdatePacket Capture(UnifiedTrackingData source, long sampleTicks)
    {
        byte[] wire = AllocateWireHeader(sampleTicks);
        WritePayload(source, wire.AsSpan(WirePayloadOffset, PayloadSize));
        return new ReplyUpdatePacket(wire, sampleTicks);
    }

    public static void CopyToScratch(UnifiedTrackingData source, byte[] scratch) =>
        WritePayload(source, scratch.AsSpan(0, PayloadSize));

    public static ReplyUpdatePacket? CreateIfChanged(byte[] scratch, long sampleTicks, ReplyUpdatePacket? previous)
    {
        ReadOnlySpan<byte> payload = scratch.AsSpan(0, PayloadSize);
        if (previous is { _state: StateCaptured, _buffer: { } prevWire }
            && payload.SequenceEqual(prevWire.AsSpan(WirePayloadOffset, PayloadSize)))
        {
            return null;
        }

        byte[] wire = AllocateWireHeader(sampleTicks);
        payload.CopyTo(wire.AsSpan(WirePayloadOffset, PayloadSize));
        return new ReplyUpdatePacket(wire, sampleTicks);
    }

    public static ReplyUpdatePacket? CaptureIfChanged(UnifiedTrackingData source, long sampleTicks, byte[] scratch, ReplyUpdatePacket? previous)
    {
        CopyToScratch(source, scratch);
        return CreateIfChanged(scratch, sampleTicks, previous);
    }

    private static byte[] AllocateWireHeader(long sampleTicks)
    {
        byte[] wire = new byte[WireSize];
        HandshakeMagic.CopyTo(wire.AsSpan());
        BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(4), (uint)PacketType.ReplyUpdate);
        BinaryPrimitives.WriteInt32LittleEndian(wire.AsSpan(8), PayloadSize);
        BinaryPrimitives.WriteInt64LittleEndian(wire.AsSpan(WirePayloadOffset + PayloadSize), sampleTicks);
        return wire;
    }

    private static void WritePayload(UnifiedTrackingData source, Span<byte> destination)
    {
        Span<float> values = MemoryMarshal.Cast<byte, float>(destination);
        values[MaxDilation] = source.Eye._maxDilation;
        values[MinDilation] = source.Eye._minDilation;
        values[LeftGazeX] = source.Eye.Left.Gaze.x;
        values[LeftGazeY] = source.Eye.Left.Gaze.y;
        values[LeftPupilDiameter] = source.Eye.Left.PupilDiameter_MM;
        values[LeftOpenness] = source.Eye.Left.Openness;
        values[RightGazeX] = source.Eye.Right.Gaze.x;
        values[RightGazeY] = source.Eye.Right.Gaze.y;
        values[RightPupilDiameter] = source.Eye.Right.PupilDiameter_MM;
        values[RightOpenness] = source.Eye.Right.Openness;
        values[HeadYaw] = source.Head.HeadYaw;
        values[HeadPitch] = source.Head.HeadPitch;
        values[HeadRoll] = source.Head.HeadRoll;
        values[HeadPosX] = source.Head.HeadPosX;
        values[HeadPosY] = source.Head.HeadPosY;
        values[HeadPosZ] = source.Head.HeadPosZ;
        for (int i = 0; i < ExpressionCount; i++)
        {
            values[ScalarCount + i] = source.Shapes[i].Weight;
        }
    }

    public override byte[] GetBytes()
    {
        if (_state != StateCaptured || _buffer == null)
        {
            throw new InvalidOperationException("No tracking data was captured into this packet");
        }

        byte[] copy = new byte[WireSize];
        _ = WriteBytes(copy);
        return copy;
    }

    public int WriteBytes(Span<byte> destination)
    {
        if (_state != StateCaptured || _buffer == null)
        {
            throw new InvalidOperationException("No tracking data was captured into this packet");
        }

        if (destination.Length < WireSize)
        {
            throw new ArgumentException($"Destination must be at least {WireSize} bytes.", nameof(destination));
        }

        _buffer.AsSpan(0, WirePayloadOffset + PayloadSize).CopyTo(destination);
        WriteStamps(destination);
        return WireSize;
    }

    private void WriteStamps(Span<byte> wire)
    {
        Span<byte> stamps = wire.Slice(WirePayloadOffset + PayloadSize, StampCount * sizeof(long));
        BinaryPrimitives.WriteInt64LittleEndian(stamps, SampleTicks);
        BinaryPrimitives.WriteInt64LittleEndian(stamps[8..], Stopwatch.GetTimestamp());
    }

    public override void Decode(in byte[] data)
    {
        SampleTicks = 0;
        ReplySentTicks = 0;
        _buffer = null;
        _state = StateEmpty;
        if (data.Length < WirePayloadOffset)
        {
            return;
        }

        int structSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        if (structSize != PayloadSize || data.Length < WirePayloadOffset + structSize)
        {
            return;
        }

        _buffer = data;
        _state = StateDecodedExternal;
        ReadStamps(data, WirePayloadOffset + structSize);
    }

    public void Decode(ReadOnlySpan<byte> data) => _ = TryDecode(data);

    internal bool TryDecode(ReadOnlySpan<byte> data)
    {
        SampleTicks = 0;
        ReplySentTicks = 0;
        bool hasOwned = _state is StateDecodedOwned or StateDecodedOwnedEmpty && _buffer != null;
        _state = hasOwned ? StateDecodedOwnedEmpty : StateEmpty;
        if (!hasOwned)
        {
            _buffer = null;
        }

        if (data.Length < WirePayloadOffset)
        {
            return false;
        }

        int structSize = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        if (structSize != PayloadSize || data.Length < WirePayloadOffset + structSize)
        {
            return false;
        }

        byte[] destination = hasOwned ? _buffer! : (_buffer = new byte[WirePayloadOffset + PayloadSize]);
        data.Slice(WirePayloadOffset, PayloadSize).CopyTo(destination.AsSpan(WirePayloadOffset));
        _state = StateDecodedOwned;
        ReadStamps(data, WirePayloadOffset + structSize);
        return true;
    }

    private void ReadStamps(ReadOnlySpan<byte> data, int stampsOffset)
    {
        if (data.Length >= stampsOffset + (StampCount * sizeof(long)))
        {
            SampleTicks = BinaryPrimitives.ReadInt64LittleEndian(data[stampsOffset..]);
            ReplySentTicks = BinaryPrimitives.ReadInt64LittleEndian(data[(stampsOffset + 8)..]);
        }
        else
        {
            SampleTicks = ReplySentTicks = 0;
        }
    }

    private ReadOnlySpan<float> Values =>
        _state is StateCaptured or StateDecodedExternal or StateDecodedOwned && _buffer != null
            ? MemoryMarshal.Cast<byte, float>(_buffer.AsSpan(WirePayloadOffset, PayloadSize))
            : ReadOnlySpan<float>.Empty;

    internal static bool IsValid(float value)
    {
        if (value == InvalidFloat)
        {
            return false;
        }
        if (float.IsFinite(value))
        {
            return true;
        }
        Interlocked.Increment(ref NonFiniteRejected);
        return false;
    }

    public void UpdateGlobalState(TrackingCapability allowed)
    {
        ReadOnlySpan<float> values = Values;
        if (values.IsEmpty)
        {
            return;
        }

        if (allowed.Allows(TrackingCapability.Eyes))
        {
            UpdateEyeState(values);
        }
        if (allowed.Allows(TrackingCapability.Head))
        {
            UpdateHeadState(values);
        }

        ReadOnlySpan<float> shapes = values[ScalarCount..];
        foreach ((TrackingCapability capability, int start, int endInclusive) in TrackingCapabilities.ShapeRanges)
        {
            if (!allowed.Allows(capability))
            {
                continue;
            }
            for (int i = start; i <= endInclusive; i++)
            {
                if (IsValid(shapes[i]))
                {
                    UnifiedTracking.Data.Shapes[i].Weight = shapes[i];
                }
            }
        }

        UnifiedTracking.MarkDataUpdated(SampleTicks);
    }

    private static void UpdateEyeState(ReadOnlySpan<float> values)
    {
        if (IsValid(values[MaxDilation]) &&
            IsValid(values[MinDilation]) &&
            values[MaxDilation] < values[MinDilation])
        {
            return;
        }

        UnifiedEyeData eye = UnifiedTracking.Data.Eye;
        if (IsValid(values[LeftGazeX]))
        {
            eye.Left.Gaze.x = values[LeftGazeX];
        }

        if (IsValid(values[LeftGazeY]))
        {
            eye.Left.Gaze.y = values[LeftGazeY];
        }

        if (IsValid(values[LeftPupilDiameter]))
        {
            eye.Left.PupilDiameter_MM = values[LeftPupilDiameter];
        }

        if (IsValid(values[LeftOpenness]))
        {
            eye.Left.Openness = values[LeftOpenness];
        }

        if (IsValid(values[RightGazeX]))
        {
            eye.Right.Gaze.x = values[RightGazeX];
        }

        if (IsValid(values[RightGazeY]))
        {
            eye.Right.Gaze.y = values[RightGazeY];
        }

        if (IsValid(values[RightPupilDiameter]))
        {
            eye.Right.PupilDiameter_MM = values[RightPupilDiameter];
        }

        if (IsValid(values[RightOpenness]))
        {
            eye.Right.Openness = values[RightOpenness];
        }

        if (IsValid(values[MaxDilation]))
        {
            eye._maxDilation = values[MaxDilation];
        }

        if (IsValid(values[MinDilation]))
        {
            eye._minDilation = values[MinDilation];
        }
    }

    private static void UpdateHeadState(ReadOnlySpan<float> values)
    {
        ref UnifiedHeadData head = ref UnifiedTracking.Data.Head;
        if (IsValid(values[HeadYaw]))
        {
            head.HeadYaw = values[HeadYaw];
        }

        if (IsValid(values[HeadPitch]))
        {
            head.HeadPitch = values[HeadPitch];
        }

        if (IsValid(values[HeadRoll]))
        {
            head.HeadRoll = values[HeadRoll];
        }

        if (IsValid(values[HeadPosX]))
        {
            head.HeadPosX = values[HeadPosX];
        }

        if (IsValid(values[HeadPosY]))
        {
            head.HeadPosY = values[HeadPosY];
        }

        if (IsValid(values[HeadPosZ]))
        {
            head.HeadPosZ = values[HeadPosZ];
        }
    }
}
