
// Licensed under MIT OR Apache-2.0; see the accompanying license files.

namespace UotanStudio.Compress.Processor.Lzms;

/// <summary>Decodes raw LZMS blocks. <para>解码原始 LZMS 块。</para></summary>
public sealed class LzmsDecoder
{
    /// <summary>Sets the maximum uncompressed block size. <para>设置未压缩块的最大大小。</para></summary>
    public const int MaximumBlockSize = 1 << 30;
    private readonly uint[] _lastUse = new uint[LzmsX86Filter.TargetCount];

    /// <summary>Creates a decoder with an independent x86 filter history. <para>创建具有独立 x86 过滤器历史的解码器。</para></summary>
    public LzmsDecoder()
    {
        ResetFilterState();
    }

    /// <summary>Decompresses one raw block into a caller-owned buffer. <para>将一个原始块解压到调用方缓冲区。</para></summary>
    /// <param name="input">The compressed block. <para>压缩块。</para></param>
    /// <param name="output">The destination with the exact uncompressed size. <para>大小与未压缩数据完全相同的目标缓冲区。</para></param>
    public void DecompressInto(ReadOnlySpan<byte> input, Span<byte> output)
    {
        ResetFilterState();
        DecompressIntoCore(input, output);
    }

    /// <summary>
    /// Decompresses one raw block with the x86 filter history carried across solid resources, so the first block
    /// does not reset the filter state.
    /// <para>使用跨固实资源保留的 x86 过滤器历史解压一个原始块，因此首块不会重置过滤器状态。</para>
    /// </summary>
    /// <param name="input">The compressed block. <para>压缩块。</para></param>
    /// <param name="output">The destination with the exact uncompressed size. <para>大小与未压缩数据完全相同的目标缓冲区。</para></param>
    public void DecompressSolidInto(ReadOnlySpan<byte> input, Span<byte> output) => DecompressIntoCore(input, output);

    private void DecompressIntoCore(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (output.Length > MaximumBlockSize) { throw new InvalidDataException("The LZMS output exceeds the 1 GiB block limit."); }
        if (input.IsEmpty) { throw new InvalidDataException("The LZMS block is empty."); }
        if (input.Length > output.Length) { throw new InvalidDataException("The LZMS block is larger than its output buffer."); }
        if (input.Length == output.Length) { input.CopyTo(output); return; }
        if (input.Length < 4) { throw new InvalidDataException("The LZMS block is shorter than its two bit streams."); }
        var block = new LzmsRawBlockDecoder(input, output.Length);
        block.Decode(output);
        LzmsX86Filter.Undo(output, _lastUse);
    }

    /// <summary>Decompresses one raw block to a new array. <para>将一个原始块解压到新数组。</para></summary>
    /// <param name="input">The compressed block. <para>压缩块。</para></param>
    /// <param name="outputLength">The exact uncompressed size. <para>精确的未压缩大小。</para></param>
    /// <returns>The decompressed block. <para>解压后的块。</para></returns>
    public byte[] Decompress(ReadOnlySpan<byte> input, int outputLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(outputLength);
        if (outputLength > MaximumBlockSize) { throw new InvalidDataException("The LZMS output exceeds the 1 GiB block limit."); }
        var output = GC.AllocateUninitializedArray<byte>(outputLength);
        DecompressInto(input, output);
        return output;
    }

    internal void ResetFilterState() => _lastUse.AsSpan().Fill(0xFFFF_0000);
}

internal sealed class LzmsRecentQueue<T> where T : struct
{
    private readonly T[] _items;
    private T? _pending;

    internal LzmsRecentQueue(T first, T second, T third, T fourth) => _items = [first, second, third, fourth];

    internal T Take(int index)
    {
        if ((uint)index >= 3) { throw new InvalidDataException("The LZMS repeat index is invalid."); }
        var value = _items[index];
        Array.Copy(_items, index + 1, _items, index, 3 - index);
        return value;
    }

    internal void Finish(T? current)
    {
        if (_pending is { } value)
        {
            Array.Copy(_items, 0, _items, 1, 3);
            _items[0] = value;
        }
        _pending = current;
    }
}

internal readonly record struct LzmsDeltaSource(uint Power, uint Offset);

internal ref struct LzmsRawBlockDecoder
{
    private LzmsRangeDecoder _range;
    private LzmsBackwardBitReader _bits;
    private readonly LzmsAdaptiveHuffman _literal;
    private readonly LzmsAdaptiveHuffman _lzOffset;
    private readonly LzmsAdaptiveHuffman _length;
    private readonly LzmsAdaptiveHuffman _deltaOffset;
    private readonly LzmsAdaptiveHuffman _deltaPower;
    private readonly LzmsDecision _main;
    private readonly LzmsDecision _isDelta;
    private readonly LzmsDecision _lzRepeat;
    private readonly LzmsDecision[] _lzIndex;
    private readonly LzmsDecision _deltaRepeat;
    private readonly LzmsDecision[] _deltaIndex;
    private readonly LzmsRecentQueue<uint> _lzRecent;
    private readonly LzmsRecentQueue<LzmsDeltaSource> _deltaRecent;

    internal LzmsRawBlockDecoder(ReadOnlySpan<byte> input, int outputLength)
    {
        _range = new LzmsRangeDecoder(input);
        _bits = new LzmsBackwardBitReader(input);
        var slots = LzmsSlotTables.CountOffsetSlots(outputLength);
        _literal = new LzmsAdaptiveHuffman(256, 1024);
        _lzOffset = new LzmsAdaptiveHuffman(slots, 1024);
        _length = new LzmsAdaptiveHuffman(LzmsSlotTables.LengthSlotCount, 512);
        _deltaOffset = new LzmsAdaptiveHuffman(slots, 1024);
        _deltaPower = new LzmsAdaptiveHuffman(LzmsSlotTables.DeltaPowerCount, 512);
        _main = new LzmsDecision(16);
        _isDelta = new LzmsDecision(32);
        _lzRepeat = new LzmsDecision(64);
        _lzIndex = [new LzmsDecision(64), new LzmsDecision(64)];
        _deltaRepeat = new LzmsDecision(64);
        _deltaIndex = [new LzmsDecision(64), new LzmsDecision(64)];
        _lzRecent = new LzmsRecentQueue<uint>(1, 2, 3, 4);
        _deltaRecent = new LzmsRecentQueue<LzmsDeltaSource>(new(0, 1), new(0, 2), new(0, 3), new(0, 4));
    }

    internal void Decode(Span<byte> output)
    {
        var position = 0;
        while (position < output.Length)
        {
            if (!_main.Decode(ref _range))
            {
                var literal = _literal.Decode(ref _bits);
                if ((uint)literal > byte.MaxValue) { throw new InvalidDataException("The LZMS literal is out of range."); }
                output[position++] = (byte)literal;
                _lzRecent.Finish(null);
                _deltaRecent.Finish(null);
            }
            else if (!_isDelta.Decode(ref _range))
            {
                position = DecodeLzMatch(output, position);
            }
            else
            {
                position = DecodeDeltaMatch(output, position);
            }
        }
        if (_range.Consumed >= _bits.UnreadEnd + 2) { throw new InvalidDataException("The LZMS range and backward bit streams overlap."); }
    }

    private int DecodeLzMatch(Span<byte> output, int position)
    {
        var offset = _lzRepeat.Decode(ref _range)
            ? _lzRecent.Take(RepeatIndex(ref _range, _lzIndex))
            : ReadValue(_lzOffset, ref _bits, LzmsSlotTables.Offsets);
        var length = ReadLength(position, output.Length);
        var distance = checked((int)offset);
        if (distance > position) { throw new InvalidDataException("The LZMS match starts before its block."); }
        var source = position - distance;
        if (distance >= length)
        {
            output.Slice(source, length).CopyTo(output[position..]);
        }
        else
        {
            for (var i = 0; i < length; i++) { output[position + i] = output[source + i]; }
        }
        _lzRecent.Finish(offset);
        _deltaRecent.Finish(null);
        return checked(position + length);
    }

    private int DecodeDeltaMatch(Span<byte> output, int position)
    {
        var source = _deltaRepeat.Decode(ref _range)
            ? _deltaRecent.Take(RepeatIndex(ref _range, _deltaIndex))
            : new LzmsDeltaSource((uint)_deltaPower.Decode(ref _bits), ReadValue(_deltaOffset, ref _bits, LzmsSlotTables.Offsets));
        if (source.Power >= 32) { throw new InvalidDataException("The LZMS delta power is invalid."); }
        var span = checked((int)(1u << (int)source.Power));
        var distance = checked((int)(source.Offset << (int)source.Power));
        var length = ReadLength(position, output.Length);
        if ((long)distance + span > position) { throw new InvalidDataException("The LZMS delta match starts before its block."); }
        for (var at = position; at < position + length; at++)
        {
            var prior = output[at - span];
            var change = unchecked((byte)(output[at - distance] - output[at - distance - span]));
            output[at] = unchecked((byte)(prior + change));
        }
        _lzRecent.Finish(null);
        _deltaRecent.Finish(source);
        return checked(position + length);
    }

    private int ReadLength(int position, int outputLength)
    {
        var value = ReadValue(_length, ref _bits, LzmsSlotTables.Lengths);
        var length = checked((int)value);
        if (length > outputLength - position) { throw new InvalidDataException("The LZMS match extends past the output block."); }
        return length;
    }

    private static uint ReadValue(LzmsAdaptiveHuffman code, ref LzmsBackwardBitReader bits, LzmsSlotTable table)
    {
        var slot = code.Decode(ref bits);
        if ((uint)slot >= (uint)table.Bases.Length) { throw new InvalidDataException("The LZMS slot index is invalid."); }
        var extra = table.ExtraBits[slot];
        return extra == 0 ? table.Bases[slot] : checked(table.Bases[slot] + bits.Read(extra));
    }

    private static int RepeatIndex(ref LzmsRangeDecoder range, LzmsDecision[] decisions)
    {
        if (!decisions[0].Decode(ref range)) { return 0; }
        return decisions[1].Decode(ref range) ? 2 : 1;
    }
}