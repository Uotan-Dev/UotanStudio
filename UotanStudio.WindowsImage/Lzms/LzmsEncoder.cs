using System.Buffers.Binary;

namespace UotanStudio.WindowsImage.Lzms;

/// <summary>Compresses raw blocks into the Microsoft LZMS entropy bitstream. <para>将原始块压缩为 Microsoft LZMS 熵位流。</para></summary>
/// <remarks>This independent managed encoder emits literals and LZ matches only; delta matches are intentionally not produced. Blocks whose entropy output is not smaller than the input are returned as stored bytes. Its output is decoded by <see cref="LzmsDecoder"/>. <para>本独立托管编码器只发出字面量和 LZ 匹配，刻意不产生 delta 匹配；熵输出不小于输入的块以 stored 字节返回；其输出由 <see cref="LzmsDecoder"/> 解码。</para></remarks>
public sealed class LzmsEncoder
{
    private const int MinimumMatchLength = 3;
    private const int MaximumMatchLength = 255;
    private const int HashSize = 1 << 16;

    /// <summary>Compresses one raw block into a bitstream accepted by <see cref="LzmsDecoder"/>. <para>将一个原始块压缩为 <see cref="LzmsDecoder"/> 可接受的位流。</para></summary>
    /// <param name="input">The uncompressed block bytes. <para>未压缩的块字节。</para></param>
    /// <returns>The entropy-coded block bytes. <para>熵编码后的块字节。</para></returns>
    /// <exception cref="ArgumentException">The input is empty. <para>输入为空。</para></exception>
    /// <exception cref="InvalidDataException">The input exceeds the 1 GiB block limit. <para>输入超过 1 GiB 块上限。</para></exception>
    public byte[] Compress(ReadOnlySpan<byte> input)
    {
        if (input.IsEmpty)
        {
            throw new ArgumentException("The LZMS input must not be empty.", nameof(input));
        }
        if (input.Length > LzmsDecoder.MaximumBlockSize)
        {
            throw new InvalidDataException("The LZMS input exceeds the 1 GiB block limit.");
        }

        var filtered = input.ToArray();
        LzmsX86FilterEncoder.Apply(filtered);
        var block = new LzmsRawBlockEncoder(filtered.Length);
        var last = new uint[HashSize];
        var position = 0;
        while (position < filtered.Length)
        {
            var matchLength = 0;
            var matchOffset = 0u;
            var remaining = filtered.Length - position;
            if (remaining >= MinimumMatchLength)
            {
                var hash = Hash(filtered, position);
                var prior = (int)last[hash] - 1;
                if (prior >= 0 && prior < position)
                {
                    var limit = Math.Min(remaining, MaximumMatchLength);
                    var length = 0;
                    while (length < limit && filtered[prior + length] == filtered[position + length])
                    {
                        length++;
                    }
                    if (length >= MinimumMatchLength)
                    {
                        matchLength = length;
                        matchOffset = (uint)(position - prior);
                    }
                }
            }

            if (matchLength >= MinimumMatchLength)
            {
                var repeat = block.FindRepeatIndex(matchOffset);
                block.EncodeLzMatch(matchOffset, matchLength, repeat);
                for (var at = position; at < position + matchLength; at++)
                {
                    if (at + MinimumMatchLength <= filtered.Length)
                    {
                        last[Hash(filtered, at)] = (uint)(at + 1);
                    }
                }
                position += matchLength;
            }
            else
            {
                block.EncodeLiteral(filtered[position]);
                if (position + MinimumMatchLength <= filtered.Length)
                {
                    last[Hash(filtered, position)] = (uint)(position + 1);
                }
                position++;
            }
        }
        var compressed = block.Finish();
        return compressed.Length >= input.Length ? input.ToArray() : compressed;
    }

    private static int Hash(ReadOnlySpan<byte> data, int position) =>
        ((data[position] << 16) | (data[position + 1] << 8) | data[position + 2]) & (HashSize - 1);
}

internal static class LzmsX86FilterEncoder
{
    internal static void Apply(Span<byte> data)
    {
        if (data.Length <= 17)
        {
            return;
        }
        var lastUse = new uint[LzmsX86Filter.TargetCount];
        lastUse.AsSpan().Fill(0xFFFF_0000);
        var lastX86 = unchecked(0u - 1024u);
        var end = data.Length - 16;
        var i = 1;
        while (i < end)
        {
            var (prefix, window) = (data[i], data[i + 1], data[i + 2]) switch
            {
                (0x48, 0x8B, 0x05 or 0x0D) or (0xF0, 0x83, 0x05) => (3, 1024),
                (0x48 or 0x4C, 0x8D, var modrm) when (modrm & 7) == 5 => (3, 1024),
                (0xE8, _, _) => (1, 512),
                (0xFF, 0x15, _) => (2, 1024),
                (0xE9, _, _) => (-1, 0),
                _ => (0, 0),
            };
            if (prefix < 0)
            {
                i += 5;
                continue;
            }
            if (prefix == 0)
            {
                i++;
                continue;
            }

            var position = checked((uint)i);
            var field = i + prefix;
            var original = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(field, 4));
            if (unchecked(position - lastX86) < (uint)window)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(field, 4), unchecked(original + position));
            }
            var targetLow = unchecked((ushort)((ushort)original + (ushort)position));
            var next = checked((uint)(i + prefix + 3));
            ref var slot = ref lastUse[targetLow];
            if (unchecked(next - slot) < 1u << 16)
            {
                lastX86 = next;
            }
            slot = next;
            i = checked((int)next + 1);
        }
    }
}