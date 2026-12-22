namespace UotanStudio.Compress.Processor.Lzms;

internal sealed class LzmsAdaptiveHuffmanEncoder
{
    private const int MaximumCodeLength = 15;
    private readonly int _period;
    private readonly uint[] _counts;
    private readonly byte[] _lengths;
    private readonly ushort[] _codes;
    private readonly int[] _sorted;
    private readonly uint[] _perLength = new uint[MaximumCodeLength + 1];
    private readonly int[] _starts = new int[MaximumCodeLength + 2];
    private int _encoded;

    internal LzmsAdaptiveHuffmanEncoder(int symbolCount, int rebuildPeriod)
    {
        if (symbolCount < 2) { throw new ArgumentOutOfRangeException(nameof(symbolCount)); }
        if (rebuildPeriod <= 0) { throw new ArgumentOutOfRangeException(nameof(rebuildPeriod)); }
        _period = rebuildPeriod;
        _counts = new uint[symbolCount];
        Array.Fill(_counts, 1u);
        _lengths = new byte[symbolCount];
        _codes = new ushort[symbolCount];
        _sorted = new int[symbolCount];
        Rebuild();
    }

    internal void Encode(int symbol, LzmsBackwardBitWriter writer)
    {
        writer.Write(_codes[symbol], _lengths[symbol]);
        _counts[symbol] = checked(_counts[symbol] + 1);
        _encoded++;
        if (_encoded == _period)
        {
            Rebuild();
            for (var i = 0; i < _counts.Length; i++) { _counts[i] = (_counts[i] >> 1) + 1; }
            _encoded = 0;
        }
    }

    private void Rebuild()
    {
        BuildLengths();
        BuildCodes();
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

    private void BuildCodes()
    {
        Array.Clear(_perLength);
        Array.Clear(_starts);
        foreach (var length in _lengths) { _perLength[length]++; }
        for (var length = 1; length <= MaximumCodeLength; length++)
        {
            _starts[length + 1] = checked(_starts[length] + (int)_perLength[length]);
        }
        var next = (int[])_starts.Clone();
        for (var symbol = 0; symbol < _lengths.Length; symbol++)
        {
            var length = _lengths[symbol];
            _sorted[next[length]++] = symbol;
        }
        var code = 0;
        var index = 0;
        for (var length = 1; length <= MaximumCodeLength; length++)
        {
            var count = (int)_perLength[length];
            for (var i = 0; i < count; i++)
            {
                _codes[_sorted[index++]] = checked((ushort)code);
                code++;
            }
            code <<= 1;
        }
    }
}