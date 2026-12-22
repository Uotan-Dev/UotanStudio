namespace UotanStudio.Compress.Processor.Lzms;

internal sealed class LzmsBackwardBitWriter
{
    private readonly List<ushort> _words;
    private uint _accumulator;
    private int _used;

    internal LzmsBackwardBitWriter(List<ushort> words)
    {
        _words = words;
    }

    internal void Write(uint value, int count)
    {
        if (count is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        for (var bit = count - 1; bit >= 0; bit--)
        {
            _accumulator |= ((value >> bit) & 1u) << (15 - _used);
            _used++;
            if (_used == 16)
            {
                _words.Add((ushort)_accumulator);
                _accumulator = 0;
                _used = 0;
            }
        }
    }

    internal void Finish()
    {
        if (_used != 0)
        {
            _words.Add((ushort)_accumulator);
            _accumulator = 0;
            _used = 0;
        }
        _words.Add(0);
        _words.Add(0);
    }
}