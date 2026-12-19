using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Firmware.Formats.Aab;

internal ref struct AabProtoWire
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    internal AabProtoWire(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    internal int Remaining => _data.Length - _position;

    internal bool TryReadTag(out int fieldNumber, out int wireType)
    {
        fieldNumber = 0;
        wireType = 0;
        if (_position >= _data.Length)
        {
            return false;
        }

        var tag = ReadVarint();
        wireType = (int)(tag & 7);
        var number = tag >> 3;
        if (number == 0 || number > int.MaxValue)
        {
            throw new InvalidDataException("Protobuf field number is invalid.");
        }

        fieldNumber = (int)number;
        return true;
    }

    internal ulong ReadVarint()
    {
        ulong result = 0;
        var shift = 0;
        while (shift < 64)
        {
            if (_position >= _data.Length)
            {
                throw new InvalidDataException("Protobuf varint is truncated.");
            }

            var current = _data[_position++];
            result |= (ulong)(current & 0x7f) << shift;
            if ((current & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
        }

        throw new InvalidDataException("Protobuf varint is too long.");
    }

    internal uint ReadUInt32()
    {
        var value = ReadVarint();
        if (value > uint.MaxValue)
        {
            throw new InvalidDataException("Protobuf uint32 is out of range.");
        }

        return (uint)value;
    }

    internal int ReadInt32()
    {
        return unchecked((int)(uint)ReadVarint());
    }

    internal int ReadLength()
    {
        var length = ReadVarint();
        if (length > int.MaxValue)
        {
            throw new InvalidDataException("Protobuf length exceeds the supported range.");
        }

        var value = (int)length;
        if (value > Remaining)
        {
            throw new InvalidDataException("Protobuf field exceeds its message bounds.");
        }

        return value;
    }

    internal ReadOnlySpan<byte> ReadBytes()
    {
        var length = ReadLength();
        var span = _data.Slice(_position, length);
        _position += length;
        return span;
    }

    internal string ReadString(int maximumBytes = 4 * 1024 * 1024)
    {
        var bytes = ReadBytes();
        if (bytes.Length > maximumBytes)
        {
            throw new InvalidDataException("Protobuf string exceeds the configured bound.");
        }

        return Encoding.UTF8.GetString(bytes);
    }

    internal uint ReadFixed32()
    {
        if (Remaining < 4)
        {
            throw new InvalidDataException("Protobuf fixed32 is truncated.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return value;
    }

    internal void SkipField(int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint();
                break;
            case 1:
                Advance(8);
                break;
            case 2:
                Advance(ReadLength());
                break;
            case 5:
                Advance(4);
                break;
            default:
                throw new InvalidDataException($"Unsupported protobuf wire type {wireType}.");
        }
    }

    private void Advance(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new InvalidDataException("Protobuf field exceeds its message bounds.");
        }

        _position += count;
    }
}

internal readonly record struct AabPrimitiveValue(byte Type, uint Data);

internal static class AabProtoPrimitive
{
    internal const byte NullType = 0x00;
    internal const byte FloatType = 0x04;
    internal const byte DimensionType = 0x05;
    internal const byte FractionType = 0x06;
    internal const byte IntDecType = 0x10;
    internal const byte IntHexType = 0x11;
    internal const byte IntBooleanType = 0x12;
    internal const byte ColorArgb8Type = 0x1c;
    internal const byte ColorRgb8Type = 0x1d;
    internal const byte ColorArgb4Type = 0x1e;
    internal const byte ColorRgb4Type = 0x1f;

    internal static AabPrimitiveValue Parse(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var reader = new AabProtoWire(data);
        var result = new AabPrimitiveValue(NullType, 0);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1:
                    reader.SkipField(wire);
                    result = new AabPrimitiveValue(NullType, 0);
                    break;
                case 2:
                    reader.SkipField(wire);
                    result = new AabPrimitiveValue(NullType, 1);
                    break;
                case 3 when wire == 5:
                    result = new AabPrimitiveValue(FloatType, reader.ReadFixed32());
                    break;
                case 4:
                case 13:
                    result = ReadComplex(ref reader, wire, DimensionType);
                    break;
                case 5:
                case 14:
                    result = ReadComplex(ref reader, wire, FractionType);
                    break;
                case 6 when wire == 0:
                    result = new AabPrimitiveValue(IntDecType, unchecked((uint)reader.ReadInt32()));
                    break;
                case 7 when wire == 0:
                    result = new AabPrimitiveValue(IntHexType, reader.ReadUInt32());
                    break;
                case 8 when wire == 0:
                    result = new AabPrimitiveValue(IntBooleanType, reader.ReadVarint() != 0 ? uint.MaxValue : 0u);
                    break;
                case 9 when wire == 0:
                    result = new AabPrimitiveValue(ColorArgb8Type, reader.ReadUInt32());
                    break;
                case 10 when wire == 0:
                    result = new AabPrimitiveValue(ColorRgb8Type, reader.ReadUInt32());
                    break;
                case 11 when wire == 0:
                    result = new AabPrimitiveValue(ColorArgb4Type, reader.ReadUInt32());
                    break;
                case 12 when wire == 0:
                    result = new AabPrimitiveValue(ColorRgb4Type, reader.ReadUInt32());
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return result;
    }

    private static AabPrimitiveValue ReadComplex(ref AabProtoWire reader, int wire, byte type)
    {
        if (wire == 0)
        {
            return new AabPrimitiveValue(type, reader.ReadUInt32());
        }

        if (wire == 5)
        {
            return new AabPrimitiveValue(type, reader.ReadFixed32());
        }

        reader.SkipField(wire);
        return new AabPrimitiveValue(type, 0);
    }
}