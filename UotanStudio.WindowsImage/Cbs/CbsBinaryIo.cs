using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.WindowsImage.Cbs;

internal static class CbsBinaryIo
{
    internal const int MaximumStringBytes = 32768;
    internal const int MaximumBlobBytes = 4 * 1024 * 1024;

    internal static void WriteString(Stream stream, string? value)
    {
        if (value is null)
        {
            WriteInt32(stream, -1);
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaximumStringBytes)
        {
            throw new InvalidDataException("A CBS journal string exceeds the size limit.");
        }

        WriteInt32(stream, bytes.Length);
        stream.Write(bytes);
    }

    internal static string? ReadString(Stream stream)
    {
        var length = ReadInt32(stream);
        if (length == -1)
        {
            return null;
        }

        if (length is < 0 or > MaximumStringBytes)
        {
            throw new InvalidDataException("A CBS journal string has an invalid length.");
        }

        return Encoding.UTF8.GetString(ReadExactly(stream, length));
    }

    internal static void WriteBlob(Stream stream, byte[]? value)
    {
        if (value is null)
        {
            WriteInt32(stream, -1);
            return;
        }

        if (value.Length > MaximumBlobBytes)
        {
            throw new InvalidDataException("A CBS journal blob exceeds the size limit.");
        }

        WriteInt32(stream, value.Length);
        stream.Write(value);
    }

    internal static byte[]? ReadBlob(Stream stream)
    {
        var length = ReadInt32(stream);
        if (length == -1)
        {
            return null;
        }

        if (length is < 0 or > MaximumBlobBytes)
        {
            throw new InvalidDataException("A CBS journal blob has an invalid length.");
        }

        return ReadExactly(stream, length);
    }

    internal static void WriteInt32(Stream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    internal static int ReadInt32(Stream stream)
    {
        var bytes = ReadExactly(stream, 4);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    internal static byte ReadByte(Stream stream)
    {
        var value = stream.ReadByte();
        if (value < 0)
        {
            throw new EndOfStreamException("The CBS journal ended unexpectedly.");
        }

        return (byte)value;
    }

    internal static byte[] ReadExactly(Stream stream, int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = stream.Read(buffer, offset, count - offset);
            if (read == 0)
            {
                throw new EndOfStreamException("The CBS journal ended unexpectedly.");
            }

            offset += read;
        }

        return buffer;
    }
}