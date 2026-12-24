using System.Text;
using UotanStudio.Archive.Models;
using UotanStudio.Diagnostics;

namespace UotanStudio.Archive;

/// <summary>
/// Detects the archive container dialect by probing header bytes from a seekable stream.
/// <para>通过探测可寻址流的头部字节检测归档容器方言。</para>
/// </summary>
internal static class ArchiveFormatDetector
{
    /// <summary>Detects the archive format and restores the stream position before returning.
    /// <para>检测归档格式并在返回前恢复流位置。</para></summary>
    /// <param name="stream">Seekable source positioned at the archive start. <para>定位在归档起始处的可寻址源流。</para></param>
    /// <returns>The detected archive dialect. <para>检测到的归档方言。</para></returns>
    internal static ArchiveFormat Detect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
        {
            throw ErrorCodeTag.Tag(new NotSupportedException("Format detection requires a seekable stream."), FirmwareErrorCodes.ArchiveCorrupted);
        }

        var origin = stream.Position;
        try
        {
            Span<byte> probe = stackalloc byte[512];
            var read = stream.ReadAtLeast(probe, probe.Length, throwOnEndOfStream: false);
            if (read < 6)
            {
                throw new EndOfStreamException("Unexpected end of stream while detecting format.");
            }

            var cpioMagic = Encoding.ASCII.GetString(probe[..6]);
            if (cpioMagic == "070701")
            {
                return ArchiveFormat.NewAscii;
            }

            if (cpioMagic == "070702")
            {
                return ArchiveFormat.CrcAscii;
            }

            if (cpioMagic == "070707")
            {
                return ArchiveFormat.OldAscii;
            }

            if (read >= 2)
            {
                var binaryMagic = (ushort)((probe[0] << 8) | probe[1]);
                var swapped = (ushort)((probe[1] << 8) | probe[0]);
                if (binaryMagic == 0x71C7 || swapped == 0x71C7)
                {
                    return ArchiveFormat.Binary;
                }
            }

            if (read >= 265)
            {
                var marker = Encoding.ASCII.GetString(probe.Slice(257, 5));
                if (marker == "ustar")
                {
                    return ArchiveFormat.Ustar;
                }
            }

            return read >= 512 && IsLikelyTarHeader(probe[..512])
                ? ArchiveFormat.Tar
                : throw new ArchiveCorruptedException("Unknown archive format.");
        }
        finally
        {
            stream.Position = origin;
        }
    }

    private static bool IsLikelyTarHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < 512)
        {
            return false;
        }

        var expected = ParseTarOctal(header.Slice(148, 8));
        if (expected is null)
        {
            return false;
        }

        uint actual = 0;
        for (var i = 0; i < 512; i++)
        {
            actual += i is >= 148 and < 156 ? (byte)' ' : header[i];
        }

        return expected == actual;
    }

    private static uint? ParseTarOctal(ReadOnlySpan<byte> octal)
    {
        var end = octal.Length;
        while (end > 0 && (octal[end - 1] is (byte)'\0' or (byte)' '))
        {
            end--;
        }

        uint value = 0;
        for (var i = 0; i < end; i++)
        {
            var digit = octal[i] - (byte)'0';
            if (digit is < 0 or > 7 || (value > (uint.MaxValue - digit) / 8))
            {
                return null;
            }

            value = (value * 8) + (uint)digit;
        }

        return value;
    }
}