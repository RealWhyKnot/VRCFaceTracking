using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;

namespace VRCFaceTracking.Core.Sandboxing.Ipc;

public sealed class PartialPacket : IpcPacket
{
    public override PacketType GetPacketType() => PacketType.SplitPacketChunk;

    private const uint PacketPartEofBit = 0x80000000;
    private const uint PacketNonDataSizeBytes = 16;
    private const uint PacketCountInvalid = 0xFFFFFFFF;

    internal const int HeaderSize = (int)PacketNonDataSizeBytes;
    internal const int MaxPendingPackets = 64;
    internal const long MaxPendingBytes = 64L * 1024 * 1024;
    internal const uint MaxChunksPerPacket = 4096;

    private const int MaxBitsetWords = (int)MaxChunksPerPacket / 64;
    private const long MaxSparseRentedBytes = 256L * 1024;

    private static uint EncodePartialPacketCounter;
    private static readonly uint EncodePartialPacketBase =
        (uint)((Environment.ProcessId * Environment.ProcessId) + RandomNumberGenerator.GetInt32(0, 10000));
    private static readonly Dictionary<ulong, PartialPacketChunkTemporaryBuffer> PacketBuffers = [];
    private static readonly Lock BufferLock = new();
    private static long PendingBytes;

    private static readonly TimeSpan StaleBufferLifetime = TimeSpan.FromSeconds(30);

    private sealed class PartialPacketChunkTemporaryBuffer
    {
        public byte[]? RentedData;
        public int HighWaterMark;
        public int Stride;
        public byte[]? DeferredEofChunk;
        public uint EofPart;
        public int EofLength = -1;
        public ulong[] SeenBits = new ulong[4];
        public int ReceivedCount;
        public uint MaxPart;
        public Dictionary<uint, byte[]>? FallbackChunks;
        public uint PacketCount = PacketCountInvalid;
        public long LastChunkTimestamp = Stopwatch.GetTimestamp();
        public long Bytes;
        public long AccountedBytes;

        public long EffectiveBytes => Math.Max(Bytes, RentedData?.Length ?? 0);

        private bool ExceedsFastPathBudget(long requiredBytes, int incomingBytes) =>
            requiredBytes > MaxPendingBytes
            || requiredBytes > Math.Max(MaxSparseRentedBytes, (Bytes + incomingBytes) * 4);

        public bool IsSeen(uint part)
        {
            int word = (int)(part >> 6);
            return word < SeenBits.Length && (SeenBits[word] & (1UL << (int)(part & 63))) != 0;
        }

        public void MarkSeen(uint part)
        {
            int word = (int)(part >> 6);
            if (word >= SeenBits.Length)
            {
                int nextSize = Math.Min(MaxBitsetWords, Math.Max(word + 1, SeenBits.Length * 2));
                Array.Resize(ref SeenBits, nextSize);
            }

            SeenBits[word] |= 1UL << (int)(part & 63);
            ReceivedCount++;
            if (part > MaxPart)
            {
                MaxPart = part;
            }
        }

        public void ReturnRented()
        {
            if (RentedData != null)
            {
                ArrayPool<byte>.Shared.Return(RentedData);
                RentedData = null;
                HighWaterMark = 0;
            }
        }

        public void EnsureCapacity(int requiredBytes)
        {
            if (RentedData != null && RentedData.Length >= requiredBytes)
            {
                return;
            }

            int current = RentedData?.Length ?? 0;
            int minGrowth = Math.Max(Stride * 4, current * 2);
            int target = Math.Max(requiredBytes, Math.Min((int)MaxPendingBytes, minGrowth));
            byte[] next = ArrayPool<byte>.Shared.Rent(target);
            if (RentedData != null)
            {
                if (HighWaterMark > 0)
                {
                    Buffer.BlockCopy(RentedData, 0, next, 0, HighWaterMark);
                }

                ArrayPool<byte>.Shared.Return(RentedData);
            }

            RentedData = next;
        }

        public void SwitchToFallback()
        {
            if (FallbackChunks != null)
            {
                return;
            }

            FallbackChunks = new Dictionary<uint, byte[]>(ReceivedCount);
            if (DeferredEofChunk != null)
            {
                FallbackChunks[EofPart] = DeferredEofChunk;
                DeferredEofChunk = null;
            }

            if (RentedData != null && Stride > 0)
            {
                CopySeenChunksToFallback();
                ReturnRented();
            }
        }

        private void CopySeenChunksToFallback()
        {
            byte[] data = RentedData!;
            Dictionary<uint, byte[]> chunks = FallbackChunks!;
            for (int w = 0; w < SeenBits.Length; w++)
            {
                ulong bits = SeenBits[w];
                while (bits != 0)
                {
                    int bit = BitOperations.TrailingZeroCount(bits);
                    bits &= bits - 1;
                    uint part = (uint)((w << 6) + bit);
                    int length = EofLength >= 0 && part == EofPart ? EofLength : Stride;
                    chunks[part] = data.AsSpan((int)(part * Stride), length).ToArray();
                }
            }
        }

        public bool TryAddFastChunk(uint part, bool isEof, ReadOnlySpan<byte> payload)
        {
            if (Stride == 0)
            {
                return TryAddFirstChunk(part, isEof, payload);
            }

            if ((!isEof && payload.Length != Stride) || (isEof && (payload.Length > Stride || EofLength >= 0)))
            {
                return false;
            }

            long end = (part * Stride) + payload.Length;
            if (ExceedsFastPathBudget(end, payload.Length))
            {
                return false;
            }

            EnsureCapacity((int)end);
            payload.CopyTo(RentedData.AsSpan((int)(part * Stride)));
            if (end > HighWaterMark)
            {
                HighWaterMark = (int)end;
            }

            if (isEof)
            {
                EofPart = part;
                EofLength = payload.Length;
            }

            return true;
        }

        private bool TryAddFirstChunk(uint part, bool isEof, ReadOnlySpan<byte> payload)
        {
            if (isEof)
            {
                if (DeferredEofChunk != null)
                {
                    return false;
                }

                DeferredEofChunk = payload.ToArray();
                EofPart = part;
                EofLength = payload.Length;
                return true;
            }

            if (payload.Length == 0)
            {
                return false;
            }

            int stride = payload.Length;
            long end = (part * stride) + payload.Length;
            long deferredEnd = DeferredEofChunk != null ? (EofPart * stride) + DeferredEofChunk.Length : 0;
            long requiredLong = Math.Max(end, deferredEnd);
            if (ExceedsFastPathBudget(requiredLong, payload.Length) || (DeferredEofChunk != null && DeferredEofChunk.Length > stride))
            {
                return false;
            }

            Stride = stride;
            int required = (int)requiredLong;
            EnsureCapacity(required);
            byte[]? deferred = DeferredEofChunk;
            if (deferred is not null)
            {
                DeferredEofChunk = null;
                deferred.AsSpan().CopyTo(RentedData.AsSpan((int)(EofPart * stride)));
            }

            payload.CopyTo(RentedData.AsSpan((int)(part * stride)));
            HighWaterMark = required;
            return true;
        }
    }

    internal static int PendingPacketCount
    {
        get
        {
            lock (BufferLock)
            {
                return PacketBuffers.Count;
            }
        }
    }

    internal static long PendingByteCount
    {
        get
        {
            lock (BufferLock)
            {
                return PendingBytes;
            }
        }
    }

    public override byte[] GetBytes() => [];
    public override void Decode(in byte[] data)
    {
    }

    public static void DecodePacket(byte[] data, out byte[] packetData, int senderKey = 0)
    {
        DecodePacketToRented(data.AsSpan(), out byte[]? rented, out int length, senderKey);
        if (rented == null)
        {
            packetData = [];
            return;
        }

        try
        {
            packetData = rented.AsSpan(0, length).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    internal static void DecodePacketToRented(ReadOnlySpan<byte> data, out byte[]? rentedBuffer, out int length, int senderKey = 0)
    {
        rentedBuffer = null;
        length = 0;

        if (data.Length < HeaderSize)
        {
            return;
        }

        ulong packetId = ((ulong)(uint)senderKey << 32) | BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
        uint packetPart = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        uint part = packetPart & ~PacketPartEofBit;
        if (part >= MaxChunksPerPacket)
        {
            return;
        }

        bool isEof = (packetPart & PacketPartEofBit) == PacketPartEofBit;
        ReadOnlySpan<byte> payload = data[HeaderSize..];

        lock (BufferLock)
        {
            DecodeChunkLocked(packetId, part, isEof, payload, out rentedBuffer, out length);
        }
    }

    private static void DecodeChunkLocked(ulong packetId, uint part, bool isEof, ReadOnlySpan<byte> payload, out byte[]? rentedBuffer, out int length)
    {
        rentedBuffer = null;
        length = 0;
        PruneStaleBuffers();

        if (!PacketBuffers.TryGetValue(packetId, out PartialPacketChunkTemporaryBuffer? buffer))
        {
            if (part == 0 && isEof)
            {
                CompleteSingleChunk(payload, out rentedBuffer, out length);
                return;
            }

            buffer = new PartialPacketChunkTemporaryBuffer();
            PacketBuffers.Add(packetId, buffer);
        }

        if (buffer.IsSeen(part))
        {
            return;
        }

        if (buffer.Bytes + payload.Length > MaxPendingBytes)
        {
            RemoveBuffer(packetId, buffer, releaseRented: true);
            return;
        }

        AddChunkToBuffer(buffer, part, isEof, payload);
        EvictOverflow();
        if (!PacketBuffers.ContainsKey(packetId) || buffer.PacketCount != (uint)buffer.ReceivedCount)
        {
            return;
        }

        RemoveBuffer(packetId, buffer, releaseRented: false);
        CompleteBuffer(buffer, out rentedBuffer, out length);
    }

    private static void CompleteSingleChunk(ReadOnlySpan<byte> payload, out byte[]? rentedBuffer, out int length)
    {
        if (payload.IsEmpty || IsSplitChunk(payload))
        {
            rentedBuffer = null;
            length = 0;
            return;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(payload.Length);
        payload.CopyTo(rented);
        rentedBuffer = rented;
        length = payload.Length;
    }

    private static void AddChunkToBuffer(PartialPacketChunkTemporaryBuffer buffer, uint part, bool isEof, ReadOnlySpan<byte> payload)
    {
        if (buffer.FallbackChunks != null || !buffer.TryAddFastChunk(part, isEof, payload))
        {
            buffer.SwitchToFallback();
            buffer.FallbackChunks!.Add(part, payload.ToArray());
        }

        buffer.MarkSeen(part);
        buffer.Bytes += payload.Length;
        SyncAccountedBytes(buffer);
        buffer.LastChunkTimestamp = Stopwatch.GetTimestamp();
        if (isEof)
        {
            buffer.PacketCount = part + 1;
        }
    }

    private static void SyncAccountedBytes(PartialPacketChunkTemporaryBuffer buffer)
    {
        long next = buffer.EffectiveBytes;
        PendingBytes += next - buffer.AccountedBytes;
        buffer.AccountedBytes = next;
    }

    private static void CompleteBuffer(PartialPacketChunkTemporaryBuffer buffer, out byte[]? rentedBuffer, out int length)
    {
        rentedBuffer = null;
        length = 0;

        if (buffer.PacketCount == 0 || buffer.MaxPart != buffer.PacketCount - 1)
        {
            buffer.ReturnRented();
            return;
        }

        if (buffer.FallbackChunks == null && buffer.RentedData != null)
        {
            int total = (int)buffer.Bytes;
            if (total == 0 || IsSplitChunk(buffer.RentedData.AsSpan(0, total)))
            {
                buffer.ReturnRented();
                return;
            }

            rentedBuffer = buffer.RentedData;
            buffer.RentedData = null;
            length = total;
            return;
        }

        buffer.ReturnRented();
        if (TryCombineFallback(buffer, out byte[]? combined, out int combinedLength))
        {
            if (combinedLength == 0 || IsSplitChunk(combined.AsSpan(0, combinedLength)))
            {
                ArrayPool<byte>.Shared.Return(combined);
                return;
            }

            rentedBuffer = combined;
            length = combinedLength;
        }
    }

    private static bool TryCombineFallback(PartialPacketChunkTemporaryBuffer buffer, [NotNullWhen(true)] out byte[]? rented, out int length)
    {
        rented = null;
        length = 0;
        Dictionary<uint, byte[]>? chunks = buffer.FallbackChunks;
        if (chunks == null)
        {
            return false;
        }

        byte[][] ordered = new byte[buffer.PacketCount][];
        for (uint i = 0; i < buffer.PacketCount; i++)
        {
            if (!chunks.TryGetValue(i, out byte[]? chunk))
            {
                return false;
            }

            ordered[i] = chunk;
        }

        int total = (int)buffer.Bytes;
        byte[] combined = ArrayPool<byte>.Shared.Rent(total);
        int copyOffset = 0;
        foreach (byte[] chunk in ordered)
        {
            Buffer.BlockCopy(chunk, 0, combined, copyOffset, chunk.Length);
            copyOffset += chunk.Length;
        }

        rented = combined;
        length = total;
        return true;
    }

    private static void PruneStaleBuffers()
    {
        List<KeyValuePair<ulong, PartialPacketChunkTemporaryBuffer>>? stale = null;
        foreach (KeyValuePair<ulong, PartialPacketChunkTemporaryBuffer> pair in PacketBuffers)
        {
            if (Stopwatch.GetElapsedTime(pair.Value.LastChunkTimestamp) > StaleBufferLifetime)
            {
                (stale ??= []).Add(pair);
            }
        }

        if (stale != null)
        {
            foreach (KeyValuePair<ulong, PartialPacketChunkTemporaryBuffer> pair in stale)
            {
                RemoveBuffer(pair.Key, pair.Value, releaseRented: true);
            }
        }
    }

    private static void EvictOverflow()
    {
        while (PacketBuffers.Count > MaxPendingPackets || PendingBytes > MaxPendingBytes)
        {
            ulong oldestKey = 0;
            PartialPacketChunkTemporaryBuffer? oldestBuffer = null;
            long oldestTimestamp = long.MaxValue;
            foreach (KeyValuePair<ulong, PartialPacketChunkTemporaryBuffer> pair in PacketBuffers)
            {
                if (pair.Value.LastChunkTimestamp < oldestTimestamp)
                {
                    oldestTimestamp = pair.Value.LastChunkTimestamp;
                    oldestKey = pair.Key;
                    oldestBuffer = pair.Value;
                }
            }

            if (oldestBuffer == null)
            {
                break;
            }

            RemoveBuffer(oldestKey, oldestBuffer, releaseRented: true);
        }
    }

    private static void RemoveBuffer(ulong packetId, PartialPacketChunkTemporaryBuffer buffer, bool releaseRented)
    {
        if (PacketBuffers.Remove(packetId))
        {
            PendingBytes -= buffer.AccountedBytes;
            buffer.AccountedBytes = 0;
        }

        if (releaseRented)
        {
            buffer.ReturnRented();
        }
    }

    private static bool IsSplitChunk(ReadOnlySpan<byte> packet) =>
        packet.Length >= PacketMagicSize + PacketTypeSize
        && BinaryPrimitives.ReadUInt32LittleEndian(packet[PacketMagicSize..]) == (uint)PacketType.SplitPacketChunk;

    internal static int EffectiveMtu(int mtu) => mtu > 128 ? mtu - 128 : mtu;

    internal static int EffectiveChunkPayloadSize(int mtu) => EffectiveMtu(mtu) - HeaderSize;

    internal static int ChunkCount(int payloadLength, int maxPayloadSize) =>
        payloadLength <= 0 ? 0 : (payloadLength + maxPayloadSize - 1) / maxPayloadSize;

    internal static uint NextPacketId() =>
        EncodePartialPacketBase ^ Interlocked.Increment(ref EncodePartialPacketCounter);

    internal static int WriteChunk(ReadOnlySpan<byte> packetData, int offset, uint packetId, uint chunkIndex, bool isLast, int maxPayloadSize, Span<byte> destination)
    {
        int payloadLength = Math.Min(packetData.Length - offset, maxPayloadSize);
        HandshakeMagic.CopyTo(destination);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], (uint)PacketType.SplitPacketChunk);
        uint packetPart = isLast ? chunkIndex | PacketPartEofBit : chunkIndex;
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], packetPart);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[12..], packetId);
        packetData.Slice(offset, payloadLength).CopyTo(destination[HeaderSize..]);
        return HeaderSize + payloadLength;
    }

    public static byte[][] SplitPacketIntoChunks(byte[] packetData, int mtu)
    {
        int maxPayload = EffectiveChunkPayloadSize(mtu);
        int count = ChunkCount(packetData.Length, maxPayload);
        if (count == 0)
        {
            return [];
        }

        uint packetId = NextPacketId();
        byte[][] chunks = new byte[count][];
        int offset = 0;
        for (uint i = 0; i < (uint)count; i++)
        {
            int payloadLength = Math.Min(packetData.Length - offset, maxPayload);
            byte[] chunk = new byte[HeaderSize + payloadLength];
            WriteChunk(packetData, offset, packetId, i, isLast: i == (uint)(count - 1), maxPayload, chunk);
            offset += payloadLength;
            chunks[i] = chunk;
        }

        return chunks;
    }
}
