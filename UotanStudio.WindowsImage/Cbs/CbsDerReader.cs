using System.Globalization;

namespace UotanStudio.WindowsImage.Cbs;

internal readonly record struct CbsDerValue(byte Tag, ReadOnlyMemory<byte> Content);

internal sealed class CbsDerReader(ReadOnlyMemory<byte> data)
{
    private const int MaximumNodes = 100000;
    private const int MaximumOidComponents = 32;
    private const int MaximumIntegerBytes = 4;

    private readonly ReadOnlyMemory<byte> _data = data;
    private int _offset;

    internal bool HasData => _offset < _data.Length;

    internal byte? PeekTag() => _offset < _data.Length ? _data.Span[_offset] : null;

    internal CbsDerValue ReadAny(string description)
    {
        if (!HasData)
        {
            throw new InvalidDataException("The CBS catalogue ended while reading " + description + ".");
        }

        var span = _data.Span;
        var tag = span[_offset++];
        if ((tag & 0x1F) == 0x1F)
        {
            throw new NotSupportedException("High-tag-number DER identifiers are not supported in CBS catalogues: " + description + ".");
        }

        var length = ReadLength(description);
        if (length > span.Length - _offset)
        {
            throw new InvalidDataException("A CBS catalogue DER value exceeds its container while reading " + description + ".");
        }

        var content = _data.Slice(_offset, length);
        _offset += length;
        return new CbsDerValue(tag, content);
    }

    internal CbsDerValue Read(byte expectedTag, string description)
    {
        var value = ReadAny(description);
        if (value.Tag != expectedTag)
        {
            throw new InvalidDataException(
                "A CBS catalogue DER tag 0x" + value.Tag.ToString("X2", CultureInfo.InvariantCulture) +
                " was found where 0x" + expectedTag.ToString("X2", CultureInfo.InvariantCulture) +
                " was expected while reading " + description + ".");
        }

        return value;
    }

    internal bool TryRead(byte expectedTag, out CbsDerValue value)
    {
        if (PeekTag() != expectedTag)
        {
            value = default;
            return false;
        }

        value = Read(expectedTag, "an optional DER value");
        return true;
    }

    internal CbsDerReader Open(CbsDerValue value) => new(value.Content);

    internal IReadOnlyList<CbsDerValue> ReadAll(string description)
    {
        var result = new List<CbsDerValue>();
        while (HasData)
        {
            if (result.Count >= MaximumNodes)
            {
                throw new InvalidDataException("A CBS catalogue contains too many DER values in " + description + ".");
            }

            result.Add(ReadAny(description));
        }

        return result;
    }

    internal int ReadInteger(string description)
    {
        var value = Read(0x02, description);
        var span = value.Content.Span;
        if (span.Length is < 1 or > MaximumIntegerBytes || span[0] >= 0x80 || (span.Length > 1 && span[0] == 0))
        {
            throw new InvalidDataException("A CBS catalogue integer is invalid while reading " + description + ".");
        }

        var result = 0;
        foreach (var current in span)
        {
            result = (result << 8) | current;
        }

        return result;
    }

    internal string ReadObjectIdentifier(string description)
    {
        var value = Read(0x06, description);
        var span = value.Content.Span;
        if (span.Length is < 1 or > 512)
        {
            throw new InvalidDataException("A CBS catalogue object identifier has an invalid length.");
        }

        var components = new List<int>(MaximumOidComponents);
        var first = span[0];
        var firstArc = first / 40;
        var secondArc = first % 40;
        if (firstArc > 2)
        {
            firstArc = 2;
            secondArc = first - 80;
        }

        components.Add(firstArc);
        components.Add(secondArc);
        var index = 1;
        while (index < span.Length)
        {
            if (components.Count >= MaximumOidComponents)
            {
                throw new InvalidDataException("A CBS catalogue object identifier has too many components.");
            }

            var current = 0;
            byte next;
            do
            {
                next = span[index++];
                var payload = next & 0x7F;
                if (current > (int.MaxValue - payload) / 128)
                {
                    throw new InvalidDataException("A CBS catalogue object identifier component overflows.");
                }

                current = (current * 128) + payload;
                if (index >= span.Length && (next & 0x80) != 0)
                {
                    throw new InvalidDataException("A CBS catalogue object identifier is truncated.");
                }
            }
            while ((next & 0x80) != 0);
            components.Add(current);
        }

        return string.Join('.', components.Select(component => component.ToString(CultureInfo.InvariantCulture)));
    }

    private int ReadLength(string description)
    {
        if (!HasData)
        {
            throw new InvalidDataException("The CBS catalogue ended while reading the length of " + description + ".");
        }

        var first = _data.Span[_offset++];
        if ((first & 0x80) == 0)
        {
            return first;
        }

        var count = first & 0x7F;
        if (count is 0 or > 4 || count > _data.Length - _offset)
        {
            throw new InvalidDataException("A CBS catalogue DER length is invalid while reading " + description + ".");
        }

        var span = _data.Span.Slice(_offset, count);
        if (span[0] == 0)
        {
            throw new InvalidDataException("A CBS catalogue DER length is not minimally encoded.");
        }

        var length = 0;
        foreach (var current in span)
        {
            if (length > (int.MaxValue - current) / 256)
            {
                throw new InvalidDataException("A CBS catalogue DER length overflows.");
            }

            length = (length * 256) + current;
        }

        _offset += count;
        if (length < 128)
        {
            throw new InvalidDataException("A CBS catalogue DER length is not minimally encoded.");
        }

        return length;
    }
}