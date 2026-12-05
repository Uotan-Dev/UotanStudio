// Ported from napbat/lzms 0.1.0 commit 639d6d7f8ac57cb4d6e6100f73e39f1a8a5ba95f.
// Licensed under MIT OR Apache-2.0; see the accompanying license files.
// This C# port adds UotanStudio bounds and API integration.
namespace UotanStudio.WindowsImage.Lzms;

internal sealed class LzmsAdaptiveHuffman
{
    private const int MaximumCodeLength = 15;
    private const int LookupBits = 10;
    private readonly int _period;
    private readonly uint[] _counts;
    private readonly byte[] _lengths;
    private readonly ushort[] _lookup;
    private readonly int[] _sorted;
    private readonly uint[] _perLength = new uint[MaximumCodeLength + 1];
    private int _decoded;

    internal LzmsAdaptiveHuffman(int symbolCount, int rebuildPeriod)
    {
        if (symbolCount < 2) { throw new ArgumentOutOfRangeException(nameof(symbolCount)); }
        if (rebuildPeriod <= 0) { throw new ArgumentOutOfRangeException(nameof(rebuildPeriod)); }
        _period = rebuildPeriod;
        _counts = new uint[symbolCount];
        Array.Fill(_counts, 1u);
        _lengths = new byte[symbolCount];
        _lookup = new ushort[1 << LookupBits];
        _sorted = new int[symbolCount];
        Rebuild();
    }

    internal int Decode(ref LzmsBackwardBitReader bits)
    {
        var window = bits.Peek15();
        var entry = _lookup[window >> (MaximumCodeLength - LookupBits)];
        var length = entry & 0xF;
        int symbol;
        if (length == 0)
        {
            (symbol, length) = DecodeLong(window);
        }
        else
        {
            symbol = entry >> 4;
        }

        bits.Consume(length);
        _counts[symbol] = checked(_counts[symbol] + 1);
        _decoded++;
        if (_decoded == _period)
        {
            Rebuild();
            for (var i = 0; i < _counts.Length; i++) { _counts[i] = (_counts[i] >> 1) + 1; }
            _decoded = 0;
        }
        return symbol;
    }

    private (int Symbol, int Length) DecodeLong(uint window)
    {
        uint first = 0;
        uint index = 0;
        for (var length = 1; length <= MaximumCodeLength; length++)
        {
            var code = window >> (MaximumCodeLength - length);
            var count = _perLength[length];
            if (code >= first && code - first < count)
            {
                var sortedIndex = checked((int)(index + code - first));
                return (_sorted[sortedIndex], length);
            }
            index += count;
            first = checked((first + count) << 1);
        }
        throw new InvalidDataException("The LZMS Huffman code is incomplete.");
    }

    private void Rebuild()
    {
        BuildLengths();
        BuildLookup();
    }

    private void BuildLengths()
    {
        var symbolCount = _counts.Length;
        var order = Enumerable.Range(0, symbolCount).ToArray();
        Array.Sort(order, (left, right) =>
        {
            var compare = _counts[left].CompareTo(_counts[right]);
            return compare != 0 ? compare : left.CompareTo(right);
        });
        var leafCounts = new uint[symbolCount];
        for (var i = 0; i < symbolCount; i++) { leafCounts[i] = _counts[order[i]]; }

        while (true)
        {
            var leafParent = new int[symbolCount];
            var nodeCount = new uint[symbolCount - 1];
            var nodeParent = new int[symbolCount - 1];
            nodeCount[0] = checked(leafCounts[0] + leafCounts[1]);
            leafParent[0] = 0;
            leafParent[1] = 0;
            var nextLeaf = 2;
            var nextNode = 0;
            var created = 1;
            while (nextLeaf < symbolCount || nextNode + 1 < created)
            {
                var current = created++;
                uint sum = 0;
                for (var child = 0; child < 2; child++)
                {
                    var takeNode = nextLeaf == symbolCount
                        || (nextNode < current && nodeCount[nextNode] < leafCounts[nextLeaf]);
                    if (takeNode)
                    {
                        sum = checked(sum + nodeCount[nextNode]);
                        nodeParent[nextNode] = current;
                        nextNode++;
                    }
                    else
                    {
                        sum = checked(sum + leafCounts[nextLeaf]);
                        leafParent[nextLeaf] = current;
                        nextLeaf++;
                    }
                }
                nodeCount[current] = sum;
            }

            var root = created - 1;
            var nodeDepth = new int[symbolCount - 1];
            nodeDepth[root] = 0;
            for (var node = root - 1; node >= 0; node--) { nodeDepth[node] = nodeDepth[nodeParent[node]] + 1; }
            var maxDepth = 0;
            for (var leaf = 0; leaf < symbolCount; leaf++)
            {
                var depth = nodeDepth[leafParent[leaf]] + 1;
                _lengths[order[leaf]] = checked((byte)depth);
                maxDepth = Math.Max(maxDepth, depth);
            }
            if (maxDepth <= MaximumCodeLength) { return; }
            for (var leaf = 0; leaf < leafCounts.Length; leaf++) { leafCounts[leaf] = (leafCounts[leaf] + 1) >> 1; }
        }
    }

    private void BuildLookup()
    {
        Array.Clear(_perLength);
        foreach (var length in _lengths) { _perLength[length]++; }
        var starts = new int[MaximumCodeLength + 2];
        for (var length = 1; length <= MaximumCodeLength; length++)
        {
            starts[length + 1] = checked(starts[length] + (int)_perLength[length]);
        }
        var next = (int[])starts.Clone();
        for (var symbol = 0; symbol < _lengths.Length; symbol++)
        {
            var length = _lengths[symbol];
            _sorted[next[length]++] = symbol;
        }

        Array.Clear(_lookup);
        var code = 0;
        for (var length = 1; length <= LookupBits; length++)
        {
            var span = 1 << (LookupBits - length);
            for (var at = starts[length]; at < starts[length + 1]; at++)
            {
                var symbol = _sorted[at];
                var entryValue = checked((symbol << 4) | length);
                if (entryValue > ushort.MaxValue) { throw new InvalidDataException("The LZMS Huffman lookup entry is out of range."); }
                Array.Fill(_lookup, (ushort)entryValue, code * span, span);
                code++;
            }
            code <<= 1;
        }
    }
}
