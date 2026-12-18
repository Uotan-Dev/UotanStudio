using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Encodes the F2FS volume label from UTF-8 into the fixed 512-code-unit UTF-16 field.
/// <para>把 UTF-8 卷标编码进固定的 512 码元 UTF-16 字段。</para>
/// </summary>
internal static class F2fsPlannerLabel
{
    /// <summary>
    /// Encodes a label into the 1024-byte zero-padded volume name field.
    /// <para>把卷标编码进 1024 字节、零填充的卷名字段。</para>
    /// </summary>
    /// <param name="label">Label text whose UTF-8 form must not exceed 512 bytes and whose UTF-16 form must fit with a NUL terminator.
    /// <para>卷标文本，其 UTF-8 形式不得超过 512 字节，UTF-16 形式必须能容纳终止 NUL。</para></param>
    /// <returns>1024 bytes holding little-endian UTF-16 code units followed by zero padding.</returns>
    /// <exception cref="ArgumentException">The UTF-8 encoding exceeds 512 bytes, contains an invalid sequence, or needs more than 511 UTF-16 code units.
    /// <para>UTF-8 编码超过 512 字节、包含非法序列，或需要超过 511 个 UTF-16 码元。</para></exception>
    internal static byte[] EncodeVolumeName(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var input = Encoding.UTF8.GetBytes(label);
        if (input.Length > F2fsPlannerConstants.VolumeNameChars)
        {
            throw new ArgumentException("F2FS volume label must be at most 512 UTF-8 bytes.", nameof(label));
        }

        var output = new byte[F2fsPlannerConstants.VolumeNameChars * 2];
        var position = 0;
        var units = 0;
        while (position < input.Length && input[position] != 0)
        {
            var first = input[position];
            var remaining = input.Length - position;
            uint wc;
            int consumed;
            if ((first & 0x80) == 0 && remaining >= 1)
            {
                wc = first;
                consumed = 1;
            }
            else if ((first & 0xE0) == 0xC0 && remaining >= 2)
            {
                wc = ((uint)(first & 0x1F) << 6) | (uint)(input[position + 1] & 0x3F);
                consumed = 2;
            }
            else if ((first & 0xF0) == 0xE0 && remaining >= 3)
            {
                wc = ((uint)(first & 0x0F) << 12) | ((uint)(input[position + 1] & 0x3F) << 6) | (uint)(input[position + 2] & 0x3F);
                consumed = 3;
            }
            else if ((first & 0xF8) == 0xF0 && remaining >= 4)
            {
                wc = ((uint)(first & 0x07) << 18) | ((uint)(input[position + 1] & 0x3F) << 12) | ((uint)(input[position + 2] & 0x3F) << 6) | (uint)(input[position + 3] & 0x3F);
                consumed = 4;
            }
            else if ((first & 0xFC) == 0xF8 && remaining >= 5)
            {
                wc = ((uint)(first & 0x03) << 24) | ((uint)(input[position + 1] & 0x3F) << 18) | ((uint)(input[position + 2] & 0x3F) << 12) | ((uint)(input[position + 3] & 0x3F) << 6) | (uint)(input[position + 4] & 0x3F);
                consumed = 5;
            }
            else if ((first & 0xFE) == 0xFC && remaining >= 6)
            {
                wc = ((uint)(first & 0x01) << 30) | ((uint)(input[position + 1] & 0x3F) << 24) | ((uint)(input[position + 2] & 0x3F) << 18) | ((uint)(input[position + 3] & 0x3F) << 12) | ((uint)(input[position + 4] & 0x3F) << 6) | (uint)(input[position + 5] & 0x3F);
                consumed = 6;
            }
            else
            {
                throw new ArgumentException("F2FS volume label contains an invalid UTF-8 sequence.", nameof(label));
            }

            if (wc <= 0xFFFF)
            {
                if (units >= F2fsPlannerConstants.VolumeNameChars - 1)
                {
                    throw new ArgumentException("F2FS volume label is too long.", nameof(label));
                }

                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(units * 2, 2), (ushort)wc);
                units++;
            }
            else
            {
                if (units + 2 > F2fsPlannerConstants.VolumeNameChars - 1)
                {
                    throw new ArgumentException("F2FS volume label is too long.", nameof(label));
                }

                wc -= 0x10000;
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(units * 2, 2), (ushort)(0xD800 | ((wc >> 10) & 0x3FF)));
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan((units + 1) * 2, 2), (ushort)(0xDC00 | (wc & 0x3FF)));
                units += 2;
            }

            position += consumed;
        }

        return output;
    }
}