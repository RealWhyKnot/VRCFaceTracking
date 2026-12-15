using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace VRCFaceTracking.Core.Osc;

public static partial class OscCodec
{
    public const int BundleHeaderSize = 16;

    private const ulong ImmediateTimeTag = 1;

    public static bool AddressMatches(ReadOnlySpan<byte> datagram, ReadOnlySpan<byte> address) =>
        datagram.Length > address.Length
        && datagram[address.Length] == 0
        && datagram[..address.Length].SequenceEqual(address);

    public static bool IsBundle(ReadOnlySpan<byte> datagram) =>
        datagram.Length >= BundleHeaderSize && datagram.StartsWith("#bundle\0"u8);

    public static bool TryReadBundleElement(ReadOnlySpan<byte> buffer, ref int pos, out int start, out int end)
    {
        start = 0;
        end = 0;
        if (pos < 0 || pos > buffer.Length - 4)
        {
            return false;
        }

        int size = BinaryPrimitives.ReadInt32BigEndian(buffer[pos..]);
        if (size <= 0 || size > buffer.Length - pos - 4)
        {
            return false;
        }

        start = pos + 4;
        end = start + size;
        pos = end;
        return true;
    }

    internal static bool TryReadFirstValue(ReadOnlySpan<byte> datagram, Span<char> addressBuffer, out int addressLength, out OscValue firstValue)
    {
        addressLength = 0;
        return TryReadPayload(datagram, out ReadOnlySpan<byte> address, out firstValue)
            && Encoding.UTF8.TryGetChars(address, addressBuffer, out addressLength);
    }

    internal static bool IsMessage(ReadOnlySpan<byte> datagram) => TryReadPayload(datagram, out _, out _);

    private static bool TryReadPayload(ReadOnlySpan<byte> datagram, out ReadOnlySpan<byte> addressBytes, out OscValue firstValue)
    {
        firstValue = default;
        int pos = 0;
        if (!TryReadNullTerminatedSpan(datagram, ref pos, out addressBytes)
            || addressBytes.IsEmpty
            || addressBytes[0] != (byte)'/'
            || !TryReadNullTerminatedSpan(datagram, ref pos, out ReadOnlySpan<byte> tagBytes)
            || tagBytes.IsEmpty
            || tagBytes[0] != (byte)',')
        {
            return false;
        }

        if (tagBytes.Length == 2 && tagBytes[1] == (byte)'f')
        {
            if (pos + 4 > datagram.Length)
            {
                return false;
            }

            firstValue = new OscValue
            {
                Type = OscValueType.Float,
                FloatValue = BinaryPrimitives.ReadSingleBigEndian(datagram[pos..]),
            };
            return true;
        }

        if (tagBytes.Length > 1)
        {
            if (!TryReadSpanValue(datagram, ref pos, tagBytes[1], out firstValue))
            {
                return false;
            }

            for (int i = 2; i < tagBytes.Length; i++)
            {
                if (!TryReadSpanValue(datagram, ref pos, tagBytes[i], out _))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool TryReadNullTerminatedSpan(ReadOnlySpan<byte> datagram, scoped ref int pos, out ReadOnlySpan<byte> value)
    {
        value = default;
        if (pos >= datagram.Length)
        {
            return false;
        }

        int relNul = datagram[pos..].IndexOf((byte)0);
        if (relNul < 0)
        {
            return false;
        }

        int padded = Pad4(relNul);
        if (pos + padded > datagram.Length)
        {
            return false;
        }

        value = datagram.Slice(pos, relNul);
        pos += padded;
        return true;
    }

    private static bool TryReadSpanValue(ReadOnlySpan<byte> datagram, ref int pos, byte tag, out OscValue value)
    {
        value = default;
        switch (tag)
        {
            case (byte)'i':
                if (pos + 4 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = BinaryPrimitives.ReadInt32BigEndian(datagram[pos..]);
                pos += 4;
                return true;
            case (byte)'f':
                if (pos + 4 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Float;
                value.FloatValue = BinaryPrimitives.ReadSingleBigEndian(datagram[pos..]);
                pos += 4;
                return true;
            case (byte)'T':
            case (byte)'F':
                value.Type = OscValueType.Bool;
                value.BoolValue = tag == (byte)'T';
                return true;
            case (byte)'s':
            case (byte)'S':
                if (!TryReadNullTerminatedSpan(datagram, ref pos, out _))
                {
                    return false;
                }
                value.Type = OscValueType.String;
                return true;
            case (byte)'b':
                if (!TrySkipBlob(datagram, ref pos))
                {
                    return false;
                }
                value.Type = OscValueType.Blob;
                return true;
            case (byte)'[':
                value.Type = OscValueType.ArrayBegin;
                return true;
            case (byte)']':
                value.Type = OscValueType.ArrayEnd;
                return true;
            default:
                return TryReadExtendedSpanValue(datagram, ref pos, tag, out value);
        }
    }

    private static bool TryReadExtendedSpanValue(ReadOnlySpan<byte> datagram, ref int pos, byte tag, out OscValue value)
    {
        value = default;
        switch (tag)
        {
            case (byte)'h':
                if (pos + 8 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = (int)Math.Clamp(BinaryPrimitives.ReadInt64BigEndian(datagram[pos..]), int.MinValue, int.MaxValue);
                pos += 8;
                return true;
            case (byte)'d':
                if (pos + 8 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Float;
                value.FloatValue = (float)BinaryPrimitives.ReadDoubleBigEndian(datagram[pos..]);
                pos += 8;
                return true;
            case (byte)'c':
            case (byte)'r':
            case (byte)'m':
                if (pos + 4 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = BinaryPrimitives.ReadInt32BigEndian(datagram[pos..]);
                pos += 4;
                return true;
            case (byte)'t':
                if (pos + 8 > datagram.Length)
                {
                    return false;
                }
                value.Type = OscValueType.Null;
                pos += 8;
                return true;
            case (byte)'N':
            case (byte)'I':
                value.Type = OscValueType.Null;
                return true;
            default:
                return false;
        }
    }

    private static bool TrySkipBlob(ReadOnlySpan<byte> datagram, ref int pos)
    {
        if (pos + 4 > datagram.Length)
        {
            return false;
        }

        int size = BinaryPrimitives.ReadInt32BigEndian(datagram[pos..]);
        if (size < 0 || size > datagram.Length - pos - 4 || pos + 4 + PadBlob(size) > datagram.Length)
        {
            return false;
        }

        pos += 4 + PadBlob(size);
        return true;
    }

    public static bool TryParse(byte[] buffer, int length, ref int index, [NotNullWhen(true)] out OscMessage? message)
    {
        message = null;
        length = Math.Min(length, buffer.Length);
        int pos = index;
        if (pos < 0
            || !TryReadString(buffer, length, ref pos, out string? address)
            || !address.StartsWith('/')
            || !TryReadString(buffer, length, ref pos, out string? tags)
            || tags.Length == 0
            || tags[0] != ',')
        {
            return false;
        }

        var values = new OscValue[tags.Length - 1];
        for (int i = 1; i < tags.Length; i++)
        {
            if (!TryReadValue(buffer, length, ref pos, tags[i], out values[i - 1]))
            {
                return false;
            }
        }

        index = pos;
        message = new OscMessage(address, values);
        return true;
    }

    private static bool TryReadValue(byte[] buffer, int length, ref int pos, char tag, out OscValue value)
    {
        value = default;
        switch (tag)
        {
            case 'i':
                if (pos + 4 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(pos));
                pos += 4;
                return true;
            case 'f':
                if (pos + 4 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Float;
                value.FloatValue = BinaryPrimitives.ReadSingleBigEndian(buffer.AsSpan(pos));
                pos += 4;
                return true;
            case 'T':
            case 'F':
                value.Type = OscValueType.Bool;
                value.BoolValue = tag == 'T';
                return true;
            case 's':
            case 'S':
                if (!TryReadString(buffer, length, ref pos, out string? str))
                {
                    return false;
                }
                value.Type = OscValueType.String;
                value.StringValue = str;
                return true;
            case 'b':
                if (!TryReadBlob(buffer, length, ref pos, out byte[]? blob))
                {
                    return false;
                }
                value.Type = OscValueType.Blob;
                value.BlobValue = blob;
                return true;
            case '[':
                value.Type = OscValueType.ArrayBegin;
                return true;
            case ']':
                value.Type = OscValueType.ArrayEnd;
                return true;
            default:
                return TryReadExtendedValue(buffer, length, ref pos, tag, out value);
        }
    }

    private static bool TryReadExtendedValue(byte[] buffer, int length, ref int pos, char tag, out OscValue value)
    {
        value = default;
        switch (tag)
        {
            case 'h':
                if (pos + 8 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = (int)Math.Clamp(BinaryPrimitives.ReadInt64BigEndian(buffer.AsSpan(pos)), int.MinValue, int.MaxValue);
                pos += 8;
                return true;
            case 'd':
                if (pos + 8 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Float;
                value.FloatValue = (float)BinaryPrimitives.ReadDoubleBigEndian(buffer.AsSpan(pos));
                pos += 8;
                return true;
            case 'c':
            case 'r':
            case 'm':
                if (pos + 4 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Int;
                value.IntValue = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(pos));
                pos += 4;
                return true;
            case 't':
                if (pos + 8 > length)
                {
                    return false;
                }
                value.Type = OscValueType.Null;
                pos += 8;
                return true;
            case 'N':
            case 'I':
                value.Type = OscValueType.Null;
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadBlob(byte[] buffer, int length, ref int pos, [NotNullWhen(true)] out byte[]? value)
    {
        value = null;
        if (pos + 4 > length)
        {
            return false;
        }

        int size = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(pos));
        if (size < 0 || size > length - pos - 4 || pos + 4 + PadBlob(size) > length)
        {
            return false;
        }

        value = buffer.AsSpan(pos + 4, size).ToArray();
        pos += 4 + PadBlob(size);
        return true;
    }

    private static bool TryReadString(byte[] buffer, int length, ref int pos, [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (pos >= length)
        {
            return false;
        }

        int nul = Array.IndexOf(buffer, (byte)0, pos, length - pos);
        if (nul < 0)
        {
            return false;
        }

        int padded = Pad4(nul - pos);
        if (pos + padded > length)
        {
            return false;
        }

        value = Encoding.UTF8.GetString(buffer, pos, nul - pos);
        pos += padded;
        return true;
    }

    private static int Pad4(int length) => (length + 4) & ~3;

    private static int PadBlob(int length) => (length + 3) & ~3;
}
