using System.Buffers.Binary;

namespace UotanStudio.Compress.Processor.Lzms;

internal ref struct LzmsRawBlockEncoder
{
    private readonly List<ushort> _rangeWords;
    private readonly List<ushort> _bitWords;
    private LzmsRangeEncoder _range;
    private readonly LzmsBackwardBitWriter _bits;
    private readonly LzmsAdaptiveHuffmanEncoder _literal;
    private readonly LzmsAdaptiveHuffmanEncoder _lzOffset;
    private readonly LzmsAdaptiveHuffmanEncoder _length;
    private readonly LzmsAdaptiveHuffmanEncoder _deltaOffset;
    private readonly LzmsAdaptiveHuffmanEncoder _deltaPower;
    private readonly LzmsDecisionEncoder _main;
    private readonly LzmsDecisionEncoder _isDelta;
    private readonly LzmsDecisionEncoder _lzRepeat;
    private readonly LzmsDecisionEncoder[] _lzIndex;
    private readonly LzmsDecisionEncoder _deltaRepeat;
    private readonly LzmsDecisionEncoder[] _deltaIndex;
    private readonly uint[] _lzRecentItems;
    private readonly LzmsDeltaSource[] _deltaRecentItems;
    private uint? _lzPending;
    private LzmsDeltaSource? _deltaPending;

    internal LzmsRawBlockEncoder(int outputLength)
    {
        _rangeWords = [];
        _bitWords = [];
        _range = new LzmsRangeEncoder(_rangeWords);
        _bits = new LzmsBackwardBitWriter(_bitWords);
        var slots = LzmsSlotTables.CountOffsetSlots(outputLength);
        _literal = new LzmsAdaptiveHuffmanEncoder(256, 1024);
        _lzOffset = new LzmsAdaptiveHuffmanEncoder(slots, 1024);
        _length = new LzmsAdaptiveHuffmanEncoder(LzmsSlotTables.LengthSlotCount, 512);
        _deltaOffset = new LzmsAdaptiveHuffmanEncoder(slots, 1024);
        _deltaPower = new LzmsAdaptiveHuffmanEncoder(LzmsSlotTables.DeltaPowerCount, 512);
        _main = new LzmsDecisionEncoder(16);
        _isDelta = new LzmsDecisionEncoder(32);
        _lzRepeat = new LzmsDecisionEncoder(64);
        _lzIndex = [new LzmsDecisionEncoder(64), new LzmsDecisionEncoder(64)];
        _deltaRepeat = new LzmsDecisionEncoder(64);
        _deltaIndex = [new LzmsDecisionEncoder(64), new LzmsDecisionEncoder(64)];
        _lzRecentItems = [1, 2, 3, 4];
        _deltaRecentItems = [new(0, 1), new(0, 2), new(0, 3), new(0, 4)];
        _lzPending = null;
        _deltaPending = null;
    }

    internal void EncodeLiteral(byte value)
    {
        _main.Encode(ref _range, false);
        _literal.Encode(value, _bits);
        FinishRecent(null, null);
    }

    internal void EncodeLzMatch(uint offset, int length, int repeatIndex)
    {
        if (offset == 0 || length <= 0) { throw new ArgumentOutOfRangeException(nameof(offset)); }
        _main.Encode(ref _range, true);
        _isDelta.Encode(ref _range, false);
        if (repeatIndex >= 0)
        {
            _lzRepeat.Encode(ref _range, true);
            EncodeRepeatIndex(_lzIndex, repeatIndex);
            TakeRecent(repeatIndex);
        }
        else
        {
            _lzRepeat.Encode(ref _range, false);
            EncodeValue(offset, _lzOffset, LzmsSlotTables.Offsets);
        }
        EncodeValue((uint)length, _length, LzmsSlotTables.Lengths);
        FinishRecent(offset, null);
    }

    internal void EncodeDeltaMatch(uint power, uint rawOffset, int length, int repeatIndex)
    {
        if (power >= LzmsSlotTables.DeltaPowerCount || rawOffset == 0 || length <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(power));
        }
        _main.Encode(ref _range, true);
        _isDelta.Encode(ref _range, true);
        if (repeatIndex >= 0)
        {
            _deltaRepeat.Encode(ref _range, true);
            EncodeRepeatIndex(_deltaIndex, repeatIndex);
            TakeDeltaRecent(repeatIndex);
        }
        else
        {
            _deltaRepeat.Encode(ref _range, false);
            _deltaPower.Encode((int)power, _bits);
            EncodeValue(rawOffset, _deltaOffset, LzmsSlotTables.Offsets);
        }
        EncodeValue((uint)length, _length, LzmsSlotTables.Lengths);
        FinishRecent(null, new LzmsDeltaSource(power, rawOffset));
    }

    internal int FindRepeatIndex(uint offset)
    {
        for (var index = 0; index < 3; index++)
        {
            if (_lzRecentItems[index] == offset)
            {
                return index;
            }
        }
        return -1;
    }

    internal int FindDeltaRepeatIndex(uint power, uint rawOffset)
    {
        for (var index = 0; index < 3; index++)
        {
            if (_deltaRecentItems[index] == new LzmsDeltaSource(power, rawOffset))
            {
                return index;
            }
        }
        return -1;
    }

    internal byte[] Finish()
    {
        _bits.Finish();
        var totalWords = _rangeWords.Count + 1 + _bitWords.Count;
        var output = new byte[totalWords * 2];
        for (var index = 0; index < _rangeWords.Count; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(index * 2), _rangeWords[index]);
        }
        for (var index = 0; index < _bitWords.Count; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan((totalWords - 1 - index) * 2), _bitWords[index]);
        }
        return output;
    }

    private void EncodeRepeatIndex(LzmsDecisionEncoder[] decisions, int index)
    {
        if ((uint)index >= 3) { throw new ArgumentOutOfRangeException(nameof(index)); }
        if (index == 0)
        {
            decisions[0].Encode(ref _range, false);
        }
        else
        {
            decisions[0].Encode(ref _range, true);
            decisions[1].Encode(ref _range, index == 1 ? false : true);
        }
    }

    private void EncodeValue(uint value, LzmsAdaptiveHuffmanEncoder huffman, LzmsSlotTable table)
    {
        var slot = LzmsSlotTables.FindSlot(table, value);
        huffman.Encode(slot, _bits);
        var extra = table.ExtraBits[slot];
        if (extra != 0)
        {
            _bits.Write(value - table.Bases[slot], extra);
        }
    }

    private uint TakeRecent(int index)
    {
        var value = _lzRecentItems[index];
        Array.Copy(_lzRecentItems, index + 1, _lzRecentItems, index, 3 - index);
        return value;
    }

    private LzmsDeltaSource TakeDeltaRecent(int index)
    {
        var value = _deltaRecentItems[index];
        Array.Copy(_deltaRecentItems, index + 1, _deltaRecentItems, index, 3 - index);
        return value;
    }

    private void FinishRecent(uint? lzOffset, LzmsDeltaSource? deltaSource)
    {
        if (_lzPending is { } value)
        {
            Array.Copy(_lzRecentItems, 0, _lzRecentItems, 1, 3);
            _lzRecentItems[0] = value;
        }
        if (_deltaPending is { } pending)
        {
            Array.Copy(_deltaRecentItems, 0, _deltaRecentItems, 1, 3);
            _deltaRecentItems[0] = pending;
        }
        _lzPending = lzOffset;
        _deltaPending = deltaSource;
    }
}