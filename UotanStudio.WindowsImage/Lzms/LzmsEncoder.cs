using System.Buffers.Binary;

namespace UotanStudio.WindowsImage.Lzms;

/// <summary>Compresses raw blocks into the Microsoft LZMS entropy bitstream. <para>将原始块压缩为 Microsoft LZMS 熵位流。</para></summary>
/// <remarks>This independent managed encoder emits literals, LZ matches and delta matches. Blocks whose entropy output is not smaller than the input are returned as stored bytes. Its output is decoded by <see cref="LzmsDecoder"/>. <para>本独立托管编码器发出字面量、LZ 匹配和 delta 匹配；熵输出不小于输入的块以 stored 字节返回；其输出由 <see cref="LzmsDecoder"/> 解码。</para></remarks>
public sealed class LzmsEncoder
{
    private const int MinimumMatchLength = 3;
    private const int MaximumMatchLength = 255;
    private const int HashSize = 1 << 16;
    private const int DeltaHashSize = 1 << 16;
    private const int DeltaCandidates = 8;

    /// <summary>Gets the number of delta matches emitted by the most recent <see cref="Compress"/> call. <para>获取最近一次 <see cref="Compress"/> 调用发出的 delta 匹配数量。</para></summary>
    internal int DeltaMatchCount { get; private set; }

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

        DeltaMatchCount = 0;
        var filtered = input.ToArray();
        LzmsX86FilterEncoder.Apply(filtered);
        var block = new LzmsRawBlockEncoder(filtered.Length);
        var last = new uint[HashSize];
        var deltaLast = new int[LzmsSlotTables.DeltaPowerCount * DeltaHashSize * DeltaCandidates];
        var position = 0;
        while (position < filtered.Length)
        {
            var lzLength = 0;
            var lzOffset = 0u;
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
                        lzLength = length;
                        lzOffset = (uint)(position - prior);
                    }
                }
            }

            var deltaLength = 0;
            var deltaPower = 0u;
            var deltaRawOffset = 0u;
            if (TryFindDeltaMatch(filtered, position, deltaLast, out var foundPower, out var foundOffset, out var foundLength))
            {
                deltaLength = foundLength;
                deltaPower = foundPower;
                deltaRawOffset = foundOffset;
            }

            if (deltaLength >= MinimumMatchLength && deltaLength > lzLength)
            {
                var repeat = block.FindDeltaRepeatIndex(deltaPower, deltaRawOffset);
                block.EncodeDeltaMatch(deltaPower, deltaRawOffset, deltaLength, repeat);
                DeltaMatchCount++;
                position = Advance(filtered, position, deltaLength, last, deltaLast);
            }
            else if (lzLength >= MinimumMatchLength)
            {
                var repeat = block.FindRepeatIndex(lzOffset);
                block.EncodeLzMatch(lzOffset, lzLength, repeat);
                position = Advance(filtered, position, lzLength, last, deltaLast);
            }
            else
            {
                block.EncodeLiteral(filtered[position]);
                InsertDeltaCandidates(filtered, position, deltaLast);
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

    private static int Advance(
        ReadOnlySpan<byte> filtered,
        int position,
        int length,
        uint[] last,
        int[] deltaLast)
    {
        for (var at = position; at < position + length; at++)
        {
            InsertDeltaCandidates(filtered, at, deltaLast);
            if (at + MinimumMatchLength <= filtered.Length)
            {
                last[Hash(filtered, at)] = (uint)(at + 1);
            }
        }
        return checked(position + length);
    }

    private static void InsertDeltaCandidates(ReadOnlySpan<byte> data, int position, int[] deltaLast)
    {
        if (position > data.Length - 3)
        {
            return;
        }
        for (var power = 0; power < LzmsSlotTables.DeltaPowerCount; power++)
        {
            var span = 1 << power;
            if (position < span)
            {
                continue;
            }
            var key = DeltaKey(data, position, span);
            var slot = ((power * DeltaHashSize) + key) * DeltaCandidates;
            deltaLast[slot + (position % DeltaCandidates)] = position + 1;
        }
    }

    private static bool TryFindDeltaMatch(
        ReadOnlySpan<byte> data,
        int position,
        int[] deltaLast,
        out uint power,
        out uint rawOffset,
        out int length)
    {
        power = 0;
        rawOffset = 0;
        length = 0;
        if (position > data.Length - MinimumMatchLength)
        {
            return false;
        }
        for (var candidatePower = 0; candidatePower < LzmsSlotTables.DeltaPowerCount; candidatePower++)
        {
            var span = 1 << candidatePower;
            if (position < 2 * span)
            {
                continue;
            }
            var key = DeltaKey(data, position, span);
            var slot = ((candidatePower * DeltaHashSize) + key) * DeltaCandidates;
            for (var candidate = 0; candidate < DeltaCandidates; candidate++)
            {
                var stored = deltaLast[slot + candidate];
                if (stored == 0)
                {
                    continue;
                }
                var source = stored - 1;
                if (source < span)
                {
                    continue;
                }
                var distance = position - source;
                if ((distance & (span - 1)) != 0)
                {
                    continue;
                }
                var candidateOffset = (uint)(distance / span);
                var maximum = Math.Min(Math.Min(MaximumMatchLength, data.Length - position), distance - 1);
                if (maximum < MinimumMatchLength || maximum <= length)
                {
                    continue;
                }
                var matched = 0;
                while (matched < maximum)
                {
                    var expected = data[position + matched - span] + data[source + matched] - data[source + matched - span];
                    if ((byte)expected != data[position + matched])
                    {
                        break;
                    }
                    matched++;
                }
                if (matched >= MinimumMatchLength && matched > length)
                {
                    power = (uint)candidatePower;
                    rawOffset = candidateOffset;
                    length = matched;
                }
            }
        }
        return length > 0;
    }

    private static int DeltaKey(ReadOnlySpan<byte> data, int position, int span)
    {
        var first = data[position] - data[position - span];
        var second = data[position + 1] - data[position - span + 1];
        var third = data[position + 2] - data[position - span + 2];
        return unchecked((first * 251) + (second * 31) + third) & (DeltaHashSize - 1);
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