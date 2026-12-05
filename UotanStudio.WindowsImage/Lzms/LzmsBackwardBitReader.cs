// Ported from napbat/lzms 0.1.0 commit 639d6d7f8ac57cb4d6e6100f73e39f1a8a5ba95f.
// Licensed under MIT OR Apache-2.0; see the accompanying license files.
// This C# port adds UotanStudio bounds and API integration.
namespace UotanStudio.WindowsImage.Lzms;

internal ref struct LzmsBackwardBitReader
{
    private const int MinimumBits = 16;
    private readonly ReadOnlySpan<byte> _input;
    private int _end;
    private ulong _buffer;
    private int _valid;

    internal LzmsBackwardBitReader(ReadOnlySpan<byte> input)
    {
        _input = input;
        _end = input.Length;
        _buffer = 0;
        _valid = 0;
        Refill(2 * MinimumBits);
    }

    internal int UnreadEnd => _end;

    internal uint Peek15() => (uint)(_buffer >> (64 - 15));

    internal uint Read(int count)
    {
        if (count is < 1 or > 32) { throw new ArgumentOutOfRangeException(nameof(count)); }
        Refill(count);
        var value = (uint)(_buffer >> (64 - count));
        _buffer <<= count;
        _valid -= count;
        Refill(MinimumBits);
        return value;
    }

    internal void Consume(int count)
    {
        if (count is < 0 or > 16) { throw new ArgumentOutOfRangeException(nameof(count)); }
        _buffer <<= count;
        _valid -= count;
        Refill(MinimumBits);
    }

    private void Refill(int bits)
    {
        while (_valid < bits)
        {
            var start = checked(_end - 2);
            if ((uint)start > (uint)(_input.Length - 2)) { throw new InvalidDataException("The LZMS bit stream ended unexpectedly."); }
            var word = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(_input.Slice(start, 2));
            _end = start;
            _buffer |= (ulong)word << (48 - _valid);
            _valid += 16;
        }
    }
}
