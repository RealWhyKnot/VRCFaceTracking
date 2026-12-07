using System.Buffers.Binary;
using System.Text;

namespace VRCFaceTracking.Core.Osc;

public static partial class OscCodec
{
    public static int EncodeMessage(byte[] buffer, OscMessage message) =>
        TryEncodeMessage(buffer, message, out int written) ? written : -1;

    public static int EncodeBundle(byte[] buffer, IReadOnlyList<OscMessage> messages, ref int index)
    {
        Span<byte> buf = buffer.AsSpan();
        if (buf.Length < BundleHeaderSize)
        {
            return 0;
        }

        "#bundle\0"u8.CopyTo(buf);
        BinaryPrimitives.WriteUInt64BigEndian(buf[8..], ImmediateTimeTag);

        int pos = BundleHeaderSize;
        while (index < messages.Count)
        {
            if (pos + 4 > buf.Length || !TryEncodeMessage(buf[(pos + 4)..], messages[index], out int written))
            {
                break;
            }

            BinaryPrimitives.WriteInt32BigEndian(buf[pos..], written);
            pos += 4 + written;
            index++;
        }

        return pos;
    }

    private static bool TryEncodeMessage(Span<byte> buffer, OscMessage message, out int written)
    {
        ReadOnlySpan<byte> paddedAddress = message.PaddedAddressBytes;
        OscValue[] values = message._values;
        return values.Length == 1 && values[0].Type is OscValueType.Float or OscValueType.Int or OscValueType.Bool
            ? TryEncodeSingleScalar(buffer, paddedAddress, in values[0], out written)
            : TryEncodeGeneral(buffer, paddedAddress, values, out written);
    }

    private static bool TryEncodeSingleScalar(Span<byte> buffer, ReadOnlySpan<byte> paddedAddress, in OscValue value, out int written)
    {
        written = 0;
        int pos = paddedAddress.Length;
        if (value.Type == OscValueType.Bool)
        {
            if (pos + 4 > buffer.Length)
            {
                return false;
            }

            paddedAddress.CopyTo(buffer);
            (value.BoolValue ? ",T\0\0"u8 : ",F\0\0"u8).CopyTo(buffer[pos..]);
            written = pos + 4;
            return true;
        }

        if (pos + 8 > buffer.Length)
        {
            return false;
        }

        paddedAddress.CopyTo(buffer);
        if (value.Type == OscValueType.Float)
        {
            ",f\0\0"u8.CopyTo(buffer[pos..]);
            BinaryPrimitives.WriteSingleBigEndian(buffer[(pos + 4)..], float.IsFinite(value.FloatValue) ? value.FloatValue : 0f);
        }
        else
        {
            ",i\0\0"u8.CopyTo(buffer[pos..]);
            BinaryPrimitives.WriteInt32BigEndian(buffer[(pos + 4)..], value.IntValue);
        }

        written = pos + 8;
        return true;
    }

    private static bool TryEncodeGeneral(Span<byte> buffer, ReadOnlySpan<byte> paddedAddress, OscValue[] values, out int written)
    {
        written = 0;
        int pos = paddedAddress.Length;
        int tagsPadded = Pad4(1 + values.Length);
        if (pos + tagsPadded > buffer.Length)
        {
            return false;
        }

        paddedAddress.CopyTo(buffer);
        buffer[pos] = (byte)',';
        for (int i = 0; i < values.Length; i++)
        {
            buffer[pos + 1 + i] = TypeTag(in values[i]);
        }

        buffer.Slice(pos + 1 + values.Length, tagsPadded - 1 - values.Length).Clear();
        pos += tagsPadded;

        for (int i = 0; i < values.Length; i++)
        {
            if (!TryWriteValue(buffer, ref pos, in values[i]))
            {
                return false;
            }
        }

        written = pos;
        return true;
    }

    private static byte TypeTag(in OscValue value) => value.Type switch
    {
        OscValueType.Int => (byte)'i',
        OscValueType.Float => (byte)'f',
        OscValueType.Bool => value.BoolValue ? (byte)'T' : (byte)'F',
        OscValueType.String => (byte)'s',
        OscValueType.Blob => (byte)'b',
        OscValueType.ArrayBegin => (byte)'[',
        OscValueType.ArrayEnd => (byte)']',
        OscValueType.Null => (byte)'N',
        _ => (byte)'N',
    };

    private static bool TryWriteValue(Span<byte> buffer, ref int pos, in OscValue value)
    {
        switch (value.Type)
        {
            case OscValueType.Int:
                if (pos + 4 > buffer.Length)
                {
                    return false;
                }
                BinaryPrimitives.WriteInt32BigEndian(buffer[pos..], value.IntValue);
                pos += 4;
                return true;
            case OscValueType.Float:
                if (pos + 4 > buffer.Length)
                {
                    return false;
                }
                BinaryPrimitives.WriteSingleBigEndian(buffer[pos..], float.IsFinite(value.FloatValue) ? value.FloatValue : 0f);
                pos += 4;
                return true;
            case OscValueType.String:
                return TryWriteString(buffer, ref pos, value.StringValue ?? string.Empty);
            case OscValueType.Blob:
                return TryWriteBlob(buffer, ref pos, value.BlobValue);
            case OscValueType.Null:
            case OscValueType.Bool:
            case OscValueType.ArrayBegin:
            case OscValueType.ArrayEnd:
            default:
                return true;
        }
    }

    private static bool TryWriteBlob(Span<byte> buffer, ref int pos, ReadOnlySpan<byte> value)
    {
        int padded = PadBlob(value.Length);
        if (pos + 4 + padded > buffer.Length)
        {
            return false;
        }

        BinaryPrimitives.WriteInt32BigEndian(buffer[pos..], value.Length);
        pos += 4;
        value.CopyTo(buffer[pos..]);
        buffer.Slice(pos + value.Length, padded - value.Length).Clear();
        pos += padded;
        return true;
    }

    private static bool TryWriteString(Span<byte> buffer, ref int pos, string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        int padded = Pad4(byteCount);
        if (pos + padded > buffer.Length)
        {
            return false;
        }

        Encoding.UTF8.GetBytes(value, buffer[pos..]);
        buffer.Slice(pos + byteCount, padded - byteCount).Clear();
        pos += padded;
        return true;
    }
}
