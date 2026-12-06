using System.Buffers.Binary;

namespace UotanStudio.WindowsImage.Lzms;

internal ref struct LzmsRawBlockEncoder
{
    private readonly List<ushort> _rangeWords;
    private readonly List<ushort> _bitWords;
    private LzmsRangeEncoder _range;
    private readonly LzmsBackwardBitWriter _bits;
    private readonly LzmsAdaptiveHuffmanEncoder _literal;
    private readonly LzmsAdaptiveHuffmanEncoder _lzOffset;
    private readonly LzmsAdaptiveHuffmanEncoder _length;
    private readonly LzmsDecisionEncoder _main;
    private readonly LzmsDecisionEncoder _isDelta;
    private readonly LzmsDecisionEncoder _lzRepeat;
    private readonly LzmsDecisionEncoder[] _lzIndex;
    private readonly uint[] _lzRecentItems;
    private uint? _lzPending;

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
        _main = new LzmsDecisionEncoder(16);
        _isDelta = new LzmsDecisionEncoder(32);
        _lzRepeat = new LzmsDecisionEncoder(64);
        _lzIndex = [new LzmsDecisionEncoder(64), new LzmsDecisionEncoder(64)];
        _lzRecentItems = [1, 2, 3, 4];
        _lzPending = null;
    }

    internal void EncodeLiteral(byte value)
    {
        _main.Encode(ref _range, false);
        _literal.Encode(value, _bits);
        FinishRecent(null);
    }

    internal void EncodeLzMatch(uint offset, int length, int repeatIndex)
    {
        _main.Encode(ref _range, true);
        _isDelta.Encode(ref _range, false);
        if (repeatIndex >= 0)
        {
            _lzRepeat.Encode(ref _range, true);
            if (repeatIndex == 0)
            {
                _lzIndex[0].Encode(ref _range, false);
            }
            else
            {
                _lzIndex[0].Encode(ref _range, true);
                _lzIndex[1].Encode(ref _range, repeatIndex == 1 ? false : true);
            }
            TakeRecent(repeatIndex);
        }
        else
        {
            _lzRepeat.Encode(ref _range, false);
            EncodeValue(offset, _lzOffset, LzmsSlotTables.Offsets);
        }
        EncodeValue((uint)length, _length, LzmsSlotTables.Lengths);
        FinishRecent(offset);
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

    private void FinishRecent(uint? current)
    {
        if (_lzPending is { } value)
        {
            Array.Copy(_lzRecentItems, 0, _lzRecentItems, 1, 3);
            _lzRecentItems[0] = value;
        }
        _lzPending = current;
    }
}