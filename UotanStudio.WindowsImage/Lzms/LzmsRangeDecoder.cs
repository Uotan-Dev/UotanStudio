// Ported from napbat/lzms 0.1.0 commit 639d6d7f8ac57cb4d6e6100f73e39f1a8a5ba95f.
// Licensed under MIT OR Apache-2.0; see the accompanying license files.
// This C# port adds UotanStudio bounds and API integration.
namespace UotanStudio.WindowsImage.Lzms;

internal struct LzmsProbability
{
    internal static readonly LzmsProbability Initial = new() { Zeros = 48, Recent = 0x5555_5555 };
    internal uint Zeros;
    internal ulong Recent;

    internal void Update(uint bit)
    {
        var oldest = Recent >> 63;
        if (bit == 0)
        {
            if (oldest == 1) { Zeros++; }
            Recent <<= 1;
        }
        else
        {
            if (oldest == 0) { Zeros--; }
            Recent = (Recent << 1) | 1;
        }
    }
}

internal ref struct LzmsRangeDecoder
{
    private readonly ReadOnlySpan<byte> _input;
    private int _next;
    private uint _range;
    private uint _code;

    internal LzmsRangeDecoder(ReadOnlySpan<byte> input)
    {
        if (input.Length < 4) { throw new InvalidDataException("The LZMS range stream is too short."); }
        _input = input;
        _next = 4;
        _range = uint.MaxValue;
        _code = ((uint)WordAt(input, 0) << 16) | WordAt(input, 2);
    }

    internal int Consumed => _next;

    internal bool Decode(ref LzmsProbability probability)
    {
        if (_range <= 0xFFFF)
        {
            if (_next > _input.Length - 2) { throw new InvalidDataException("The LZMS range stream ended unexpectedly."); }
            var word = WordAt(_input, _next);
            _next += 2;
            _range <<= 16;
            _code = (_code << 16) | word;
        }

        var weight = Math.Clamp(probability.Zeros, 1u, 63u);
        var bound = (_range >> 6) * weight;
        var bit = _code < bound ? 0u : 1u;
        if (bit == 0)
        {
            _range = bound;
        }
        else
        {
            _range -= bound;
            _code -= bound;
        }
        probability.Update(bit);
        return bit != 0;
    }

    private static uint WordAt(ReadOnlySpan<byte> input, int offset) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(offset, 2));
}

internal sealed class LzmsDecision
{
    private readonly LzmsProbability[] _probabilities;
    private readonly int _mask;
    private int _state;

    internal LzmsDecision(int stateCount)
    {
        if (stateCount <= 0 || (stateCount & (stateCount - 1)) != 0) { throw new ArgumentOutOfRangeException(nameof(stateCount)); }
        _probabilities = new LzmsProbability[stateCount];
        Array.Fill(_probabilities, LzmsProbability.Initial);
        _mask = stateCount - 1;
    }

    internal bool Decode(ref LzmsRangeDecoder decoder)
    {
        var bit = decoder.Decode(ref _probabilities[_state]);
        _state = ((_state << 1) | (bit ? 1 : 0)) & _mask;
        return bit;
    }
}
