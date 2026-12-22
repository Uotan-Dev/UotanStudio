namespace UotanStudio.Compress.Processor.Lzms;

internal static class LzmsProbabilityEncoder
{
    internal static uint Weight(in LzmsProbability probability) => Math.Clamp(probability.Zeros, 1u, 63u);
}

internal sealed class LzmsDecisionEncoder
{
    private readonly LzmsProbability[] _probabilities;
    private readonly int _mask;
    private int _state;

    internal LzmsDecisionEncoder(int stateCount)
    {
        if (stateCount <= 0 || (stateCount & (stateCount - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(stateCount));
        }
        _probabilities = new LzmsProbability[stateCount];
        Array.Fill(_probabilities, LzmsProbability.Initial);
        _mask = stateCount - 1;
    }

    internal void Encode(ref LzmsRangeEncoder encoder, bool bit)
    {
        encoder.Encode(ref _probabilities[_state], bit);
        _state = ((_state << 1) | (bit ? 1 : 0)) & _mask;
    }
}