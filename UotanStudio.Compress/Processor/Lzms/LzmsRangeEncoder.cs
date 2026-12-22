namespace UotanStudio.Compress.Processor.Lzms;

internal ref struct LzmsRangeEncoder
{
    private readonly List<ushort> _words;
    private uint _range;

    internal LzmsRangeEncoder(List<ushort> words)
    {
        _words = words;
        _range = uint.MaxValue;
        _words.Add(0);
        _words.Add(0);
    }

    internal void Encode(ref LzmsProbability probability, bool bit)
    {
        var bound = (_range >> 6) * LzmsProbabilityEncoder.Weight(probability);
        if (bit)
        {
            Add(bound);
            _range -= bound;
        }
        else
        {
            _range = bound;
        }
        probability.Update(bit ? 1u : 0u);
        while (_range <= 0xFFFF)
        {
            _words.Add(0);
            _range <<= 16;
        }
    }

    private void Add(uint bound)
    {
        var last = _words.Count - 1;
        var low = ((uint)_words[last - 1] << 16) | _words[last];
        var sum = (ulong)low + bound;
        _words[last] = (ushort)sum;
        sum >>= 16;
        _words[last - 1] = (ushort)sum;
        sum >>= 16;
        var index = last - 2;
        while (sum != 0 && index >= 0)
        {
            var value = (uint)_words[index] + (uint)sum;
            _words[index] = (ushort)value;
            sum = value >> 16;
            index--;
        }
        if (sum != 0)
        {
            throw new InvalidOperationException("The LZMS range interval overflowed its word list.");
        }
    }
}