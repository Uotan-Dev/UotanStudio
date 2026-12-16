// SPDX-License-Identifier: MIT
//
// Copyright (C) 2023, Alibaba Cloud
// Copyright (C) 2023, Gao Xiang <xiang@kernel.org>
// Dual-licensed under GPL-2.0+ OR MIT; this distribution selects MIT.

namespace UotanStudio.Compress.Processor.KiteDeflate;

/// <summary>
/// Stateful DEFLATE encoder for the requested level and dictionary size, carrying match-finder state across successive
/// calls.
/// <para>有状态 DEFLATE 编码器：按请求的级别与字典大小编码，并在连续调用之间保留匹配器状态。</para>
/// </summary>
/// <remarks>
/// <para>
/// The constructor allocates the 65536-entry hash table, the chain buffer of <see cref="DictionarySize"/> entries,
/// a symbol buffer of 16385 slots, two per-block Huffman tables with their frequency tables, and the 32-bit bit
/// register; a compress call itself allocates nothing and runs entirely on that instance state. The match finder
/// accumulates an absolute position base across calls, so a second call continues the previous window instead of
/// starting from scratch.
/// </para>
/// <para>
/// 构造函数分配 65536 项哈希表、<see cref="DictionarySize"/> 项的链缓冲、16385 槽的符号缓冲、两个块级 Huffman 表及其频次表，
/// 以及 32 位比特寄存器；压缩调用本身不再分配，全部跑在该实例状态上。匹配器在多次调用之间累积绝对位置基址，
/// 因此第二次调用延续上一次的窗口，而不是重新开始。
/// </para>
/// <para>
/// Instances are not thread-safe: one instance must not be used from two threads at the same time, not even for
/// independent calls.
/// </para>
/// <para>非线程安全：同一实例不得被两个线程同时使用，即使调用互不相关。</para>
/// </remarks>
public sealed class KiteDeflateEncoder
{
    /// <summary>Sliding window size and default dictionary size.
    /// <para>滑动窗口大小，也是默认字典大小。</para></summary>
    private const int HistorySize32 = 1 << 15;

    private const int NumLenSymbols32 = 256;
    private const int SymbolEndOfBlock = 256;
    private const int SymbolMatch = SymbolEndOfBlock + 1;
    private const int NumLenSlots = 29;
    private const int MainTableSize = SymbolMatch + NumLenSlots;
    private const int FixedLenTableSize = SymbolMatch + 31;
    private const int DistTableSize32 = 30;
    private const int NumLitLenCodesMin = 257;
    private const int NumDistCodesMin = 1;
    private const int NumLensCodesMin = 4;
    private const int LensTableSize = 19;
    private const int MatchMinLen = 3;
    private const int TableDirectLevels = 16;
    private const int BitLensRepNumber36 = TableDirectLevels;
    private const int BitLens0Number310 = BitLensRepNumber36 + 1;
    private const int BitLens0Number11138 = BitLens0Number310 + 1;
    private const int MaxLen = TableDirectLevels - 1;
    private const int NumBits = 10;
    private const uint HuffMask = (1U << NumBits) - 1;
    private const int NumLogBits = 9;
    private const int MaxSymbols = 16384;
    private const uint ZlibDistanceTooFar = 4096;
    private const int StoredBlock = 0;
    private const int FixedHuffman = 1;
    private const int DynamicHuffman = 2;
    private const int MinLevel = 1;
    private const int MaxLevel = 9;
    private const int MatchMatrixSize = 4;

    private static readonly uint[] StaticHuffMainCodes = new uint[FixedLenTableSize];
    private static readonly uint[] StaticHuffDistCodes = new uint[FixedLenTableSize];
    private static readonly byte[] StaticHuffLitLenLevels = CreateStaticLitLenLevels();
    private static readonly int[] LenStart32 =
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 28, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 255,
    ];
    private static readonly int[] LenExtraBits32 =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0,
    ];
    private static readonly uint[] DistStart =
    [
        0, 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64, 96, 128, 192, 256, 384, 512, 768, 1024, 1536, 2048, 3072, 4096, 6144,
        8192, 12288, 16384, 24576,
    ];
    private static readonly int[] DistExtraBits =
    [
        0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13,
    ];
    private static readonly int[] CodeLengthAlphabetOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];
    private static readonly int[] LevelExtraBits = [2, 3, 7];
    private static readonly byte[] LenSlots = new byte[NumLenSymbols32];
    private static readonly byte[] FastPos = new byte[1 << NumLogBits];
    private static readonly ushort[] CrcCcittTable =
    [
        0x0000, 0x1189, 0x2312, 0x329b, 0x4624, 0x57ad, 0x6536, 0x74bf,
        0x8c48, 0x9dc1, 0xaf5a, 0xbed3, 0xca6c, 0xdbe5, 0xe97e, 0xf8f7,
        0x1081, 0x0108, 0x3393, 0x221a, 0x56a5, 0x472c, 0x75b7, 0x643e,
        0x9cc9, 0x8d40, 0xbfdb, 0xae52, 0xdaed, 0xcb64, 0xf9ff, 0xe876,
        0x2102, 0x308b, 0x0210, 0x1399, 0x6726, 0x76af, 0x4434, 0x55bd,
        0xad4a, 0xbcc3, 0x8e58, 0x9fd1, 0xeb6e, 0xfae7, 0xc87c, 0xd9f5,
        0x3183, 0x200a, 0x1291, 0x0318, 0x77a7, 0x662e, 0x54b5, 0x453c,
        0xbdcb, 0xac42, 0x9ed9, 0x8f50, 0xfbef, 0xea66, 0xd8fd, 0xc974,
        0x4204, 0x538d, 0x6116, 0x709f, 0x0420, 0x15a9, 0x2732, 0x36bb,
        0xce4c, 0xdfc5, 0xed5e, 0xfcd7, 0x8868, 0x99e1, 0xab7a, 0xbaf3,
        0x5285, 0x430c, 0x7197, 0x601e, 0x14a1, 0x0528, 0x37b3, 0x263a,
        0xdecd, 0xcf44, 0xfddf, 0xec56, 0x98e9, 0x8960, 0xbbfb, 0xaa72,
        0x6306, 0x728f, 0x4014, 0x519d, 0x2522, 0x34ab, 0x0630, 0x17b9,
        0xef4e, 0xfec7, 0xcc5c, 0xddd5, 0xa96a, 0xb8e3, 0x8a78, 0x9bf1,
        0x7387, 0x620e, 0x5095, 0x411c, 0x35a3, 0x242a, 0x16b1, 0x0738,
        0xffcf, 0xee46, 0xdcdd, 0xcd54, 0xb9eb, 0xa862, 0x9af9, 0x8b70,
        0x8408, 0x9581, 0xa71a, 0xb693, 0xc22c, 0xd3a5, 0xe13e, 0xf0b7,
        0x0840, 0x19c9, 0x2b52, 0x3adb, 0x4e64, 0x5fed, 0x6d76, 0x7cff,
        0x9489, 0x8500, 0xb79b, 0xa612, 0xd2ad, 0xc324, 0xf1bf, 0xe036,
        0x18c1, 0x0948, 0x3bd3, 0x2a5a, 0x5ee5, 0x4f6c, 0x7df7, 0x6c7e,
        0xa50a, 0xb483, 0x8618, 0x9791, 0xe32e, 0xf2a7, 0xc03c, 0xd1b5,
        0x2942, 0x38cb, 0x0a50, 0x1bd9, 0x6f66, 0x7eef, 0x4c74, 0x5dfd,
        0xb58b, 0xa402, 0x9699, 0x8710, 0xf3af, 0xe226, 0xd0bd, 0xc134,
        0x39c3, 0x284a, 0x1ad1, 0x0b58, 0x7fe7, 0x6e6e, 0x5cf5, 0x4d7c,
        0xc60c, 0xd785, 0xe51e, 0xf497, 0x8028, 0x91a1, 0xa33a, 0xb2b3,
        0x4a44, 0x5bcd, 0x6956, 0x78df, 0x0c60, 0x1de9, 0x2f72, 0x3efb,
        0xd68d, 0xc704, 0xf59f, 0xe416, 0x90a9, 0x8120, 0xb3bb, 0xa232,
        0x5ac5, 0x4b4c, 0x79d7, 0x685e, 0x1ce1, 0x0d68, 0x3ff3, 0x2e7a,
        0xe70e, 0xf687, 0xc41c, 0xd595, 0xa12a, 0xb0a3, 0x8238, 0x93b1,
        0x6b46, 0x7acf, 0x4854, 0x59dd, 0x2d62, 0x3ceb, 0x0e70, 0x1ff9,
        0xf78f, 0xe606, 0xd49d, 0xc514, 0xb1ab, 0xa022, 0x92b9, 0x8330,
        0x7bc7, 0x6a4e, 0x58d5, 0x495c, 0x3de3, 0x2c6a, 0x1ef1, 0x0f78,
    ];

    private static readonly KiteMatchFinderConfig[] KiteMatchFinderCfg =
    [
        new KiteMatchFinderConfig(0, 0, 0, 0, false),
        new KiteMatchFinderConfig(4, 4, 8, 4, false),
        new KiteMatchFinderConfig(4, 5, 16, 8, false),
        new KiteMatchFinderConfig(4, 6, 32, 32, false),
        new KiteMatchFinderConfig(4, 4, 16, 16, true),
        new KiteMatchFinderConfig(8, 16, 32, 32, true),
        new KiteMatchFinderConfig(8, 16, 128, 128, true),
        new KiteMatchFinderConfig(8, 32, 128, 256, true),
        new KiteMatchFinderConfig(32, 128, 258, 1024, true),
        new KiteMatchFinderConfig(32, 258, 258, 4096, true),
    ];

    private readonly uint[] _hash = new uint[0x10000];
    private readonly uint[] _chain;
    private readonly KiteMatch[][] _matchesMatrix = [new KiteMatch[MatchMatrixSize], new KiteMatch[MatchMatrixSize]];
    private readonly uint[] _mainFreqs = new uint[MainTableSize];
    private readonly uint[] _distFreqs = new uint[DistTableSize32];
    private readonly uint[] _levelFreqs = new uint[LensTableSize];
    private readonly KiteHuffmanTable[] _tables = [new KiteHuffmanTable(), new KiteHuffmanTable()];
    // The C encoder allocates exactly MaxSymbols symbols and, when the slow path ends on the input boundary with
    // a pending lazy match, writes one symbol past that array before reading it back from the same block. The
    // spare slot reproduces that write-then-read instead of throwing at the boundary.
    private readonly KiteSymbol[] _symbolsBuffer = new KiteSymbol[MaxSymbols + 1];
    private readonly int _level;
    private readonly int _dictionarySize;
    private readonly bool _lazySearch;
    private readonly int _wsiz;
    private readonly int _niceLen;
    private readonly int _depth;
    private readonly int _maxLazy;
    private readonly int _goodLen;
    private uint _base;
    private uint _offset;
    private int _cyclicPos;
    private int _matchesIndex;
    private int _posIn;
    private int _posOut;
    private int _outLen;
    private uint _inflightBits;
    private int _bitPos;
    private int _symbolCount;
    private uint _costBits;
    private int _startPos;
    private int _encodeMode;
    private bool _freqChanged;
    private bool _lastBlock;
    private bool _prevValid;
    private int _prevLongest;
    private int _tabIndex;

    static KiteDeflateEncoder()
    {
        var blCount = new uint[MaxLen + 1];
        blCount[7] = 279 - 256 + 1;
        blCount[8] = (143 + 1) + (287 - 280 + 1);
        blCount[9] = 255 - 144 + 1;
        DeflateGenHuffCodes(StaticHuffLitLenLevels, StaticHuffMainCodes, FixedLenTableSize, blCount);
        HuffmanReverseBits(StaticHuffMainCodes, StaticHuffLitLenLevels, FixedLenTableSize);

        for (var i = 0; i < StaticHuffDistCodes.Length; i++)
        {
            StaticHuffDistCodes[i] = DeflateReverseBitsOne((uint)i, 5);
        }

        for (var i = 0; i < NumLenSlots; i++)
        {
            var c = LenStart32[i];
            var count = 1 << LenExtraBits32[i];

            for (var k = 0; k < count; k++, c++)
            {
                LenSlots[c] = (byte)i;
            }
        }

        var pos = 0;
        for (var i = 0; i < NumLogBits * 2; i++)
        {
            var count = 1 << DistExtraBits[i];

            for (var k = 0; k < count; k++)
            {
                FastPos[pos++] = (byte)i;
            }
        }
    }

    /// <summary>
    /// Creates an encoder for one compression level and dictionary size, allocating the match finder tables once.
    /// <para>为指定压缩级别与字典大小创建编码器，匹配表在构造期一次性分配。</para>
    /// </summary>
    /// <param name="level">Compression level from 1 (fastest) through 9 (maximum compression).
    /// <para>压缩级别，1 最快，9 压缩率最高。</para></param>
    /// <param name="dictionarySize">Sliding window size in bytes: zero selects 32768, otherwise a power of two no larger
    /// than 32768. <para>滑动窗口字节数：0 表示 32768，否则必须是不超过 32768 的 2 的幂。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 1 through 9, or
    /// <paramref name="dictionarySize"/> is negative, larger than 32768, or not a power of two.
    /// <para><paramref name="level"/> 不在 1 到 9 之间，或 <paramref name="dictionarySize"/> 为负、超过 32768 或不是 2 的幂。</para></exception>
    public KiteDeflateEncoder(int level, int dictionarySize = 0)
    {
        if (level is < MinLevel or > MaxLevel)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Level must be between 1 and 9.");
        }

        if (dictionarySize is < 0 or > HistorySize32)
        {
            throw new ArgumentOutOfRangeException(nameof(dictionarySize), dictionarySize, "Dictionary size must be zero or at most 32768.");
        }

        if (dictionarySize != 0 && (dictionarySize & (dictionarySize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dictionarySize), dictionarySize, "Dictionary size must be a power of two.");
        }

        var cfg = KiteMatchFinderCfg[level];

        _level = level;
        _dictionarySize = dictionarySize == 0 ? HistorySize32 : dictionarySize;
        _wsiz = _dictionarySize;
        _goodLen = cfg.GoodLength;
        _maxLazy = cfg.MaxLazy;
        _niceLen = cfg.NiceLength;
        _depth = cfg.Depth;
        _lazySearch = cfg.LazySearch;
        _chain = new uint[_wsiz];
    }

    /// <summary>Compression level this encoder was created for. <para>本编码器使用的压缩级别。</para></summary>
    public int Level => _level;

    /// <summary>Sliding window size in bytes used by the match finder. <para>匹配器使用的滑动窗口字节数。</para></summary>
    public int DictionarySize => _dictionarySize;

    /// <summary>
    /// Compresses a source span into a raw DEFLATE stream using the state left by previous calls on this instance.
    /// <para>使用本实例上一次调用留下的状态，把源数据压缩成裸 DEFLATE 流。</para>
    /// </summary>
    /// <param name="source">Bytes to compress; they are only read. <para>待压缩字节，只读。</para></param>
    /// <param name="destination">Buffer that receives the stream. <para>接收压缩流的缓冲区。</para></param>
    /// <param name="consumed">Number of leading source bytes this call actually encoded; smaller than the source length
    /// when the destination budget ran out. <para>本次真正编码的源字节数；目标预算不足时小于源长度。</para></param>
    /// <returns>The number of bytes written to <paramref name="destination"/>.
    /// <para>写入 <paramref name="destination"/> 的字节数。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than 2 bytes.
    /// <para><paramref name="destination"/> 不足 2 字节。</para></exception>
    /// <remarks>
    /// <para>
    /// An empty source returns zero bytes and zero consumed and leaves the instance state untouched.
    /// A destination shorter than the stream the encoder wants to emit never causes an out-of-bounds write: the
    /// encoder's budget stops the stream early and the return value never exceeds the destination length, but the
    /// bytes produced in that case are not a complete stream.
    /// </para>
    /// <para>
    /// 空源返回 0 字节、consumed 为 0，且不改动实例状态。
    /// 目标缓冲区小于编码器想输出的流时不会越界写：编码器的比特预算会提前收尾，返回值不会超过目标长度，但此时产出的字节不是完整流。
    /// </para>
    /// </remarks>
    public int Compress(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed)
    {
        if (destination.Length < KiteDeflateCodec.MinimumDestinationSize)
        {
            throw new ArgumentException("Destination buffer must hold at least two bytes.", nameof(destination));
        }

        if (source.IsEmpty)
        {
            consumed = 0;
            return 0;
        }

        ResetCallState();
        _outLen = destination.Length;
        ResetMatchFinder();

        if (_lazySearch)
        {
            while (!CompressSlow(source, destination))
            {
            }
        }
        else
        {
            while (!CompressFast(source, destination))
            {
            }
        }

        FlushBits(destination);
        consumed = _startPos;
        return _posOut <= _outLen ? _posOut : _outLen;
    }

    private static byte[] CreateStaticLitLenLevels()
    {
        var levels = new byte[FixedLenTableSize];

        for (var i = 0; i < 144; i++)
        {
            levels[i] = 8;
        }

        for (var i = 144; i < 256; i++)
        {
            levels[i] = 9;
        }

        for (var i = 256; i < 280; i++)
        {
            levels[i] = 7;
        }

        for (var i = 280; i < FixedLenTableSize; i++)
        {
            levels[i] = 8;
        }

        return levels;
    }

    private static uint DeflateReverseBitsOne(uint code, int bits)
    {
        var x = code;

        x = ((x & 0x5555U) << 1) | ((x & 0xAAAAU) >> 1);
        x = ((x & 0x3333U) << 2) | ((x & 0xCCCCU) >> 2);
        x = ((x & 0x0F0FU) << 4) | ((x & 0xF0F0U) >> 4);
        return (((x & 0x00FFU) << 8) | ((x & 0xFF00U) >> 8)) >> (16 - bits);
    }

    private static void HuffmanReverseBits(uint[] codes, byte[] lens, int count)
    {
        for (var i = 0; i < count; i++)
        {
            codes[i] = DeflateReverseBitsOne(codes[i], lens[i]);
        }
    }

    private static void DeflateGenHuffCodes(byte[] lens, uint[] codes, int numCodes, ReadOnlySpan<uint> blCount)
    {
        Span<uint> nextCodes = stackalloc uint[MaxLen + 1];

        nextCodes.Clear();
        var code = 0U;

        for (var bits = 1; bits <= MaxLen; bits++)
        {
            code = (code + blCount[bits - 1]) << 1;
            nextCodes[bits] = code;
        }

        for (var k = 0; k < numCodes; k++)
        {
            codes[k] = nextCodes[lens[k]]++;
        }
    }

    private static void HeapSortDown(uint[] p, int k, int size, uint temp)
    {
        while (true)
        {
            var s = (k << 1) - 1;

            if (s >= size)
            {
                break;
            }

            if (s + 1 < size && p[s + 1] > p[s])
            {
                s++;
            }

            if (temp >= p[s])
            {
                break;
            }

            p[k - 1] = p[s];
            k = s + 1;
        }

        p[k - 1] = temp;
    }

    private static void HeapSort(uint[] p, int size)
    {
        if (size <= 1)
        {
            return;
        }

        var i = size / 2;

        do
        {
            var temp = p[i - 1];

            HeapSortDown(p, i, size, temp);
        }
        while (--i != 0);

        while (size > 3)
        {
            var temp = p[size - 1];
            var k = p[2] > p[1] ? 3 : 2;

            p[size - 1] = p[0];
            size--;
            p[0] = p[k - 1];
            HeapSortDown(p, k, size, temp);
        }

        {
            var temp = p[size - 1];

            p[size - 1] = p[0];

            if (size > 2 && p[1] < temp)
            {
                p[0] = p[1];
                p[1] = temp;
            }
            else
            {
                p[0] = temp;
            }
        }
    }

    private static void HuffmanGenerate(uint[] freqs, uint[] codes, byte[] lens, int numSymbols, int maxLen)
    {
        uint num = 0;

        for (var i = 0; i < numSymbols; i++)
        {
            var freq = freqs[i];

            if (freq == 0)
            {
                lens[i] = 0;
            }
            else
            {
                codes[num++] = (uint)i | (freq << NumBits);
            }
        }

        HeapSort(codes, (int)num);

        if (num < 2)
        {
            var minCode = 0U;
            var maxCode = 1U;

            if (num == 1)
            {
                maxCode = codes[0] & HuffMask;

                if (maxCode == 0)
                {
                    maxCode++;
                }
            }

            codes[minCode] = 0;
            codes[maxCode] = 1;
            lens[minCode] = 1;
            lens[maxCode] = 1;
            return;
        }

        var leafIndex = 0U;
        var nodeIndex = 0U;
        var outputIndex = 0U;

        do
        {
            var n = 0U;

            if (leafIndex != num && (nodeIndex == outputIndex || (codes[leafIndex] >> NumBits) <= (codes[nodeIndex] >> NumBits)))
            {
                n = leafIndex++;
            }
            else
            {
                n = nodeIndex++;
            }

            var freq = codes[n] & ~HuffMask;

            codes[n] = (codes[n] & HuffMask) | (outputIndex << NumBits);

            var m = 0U;

            if (leafIndex != num && (nodeIndex == outputIndex || (codes[leafIndex] >> NumBits) <= (codes[nodeIndex] >> NumBits)))
            {
                m = leafIndex++;
            }
            else
            {
                m = nodeIndex++;
            }

            freq += codes[m] & ~HuffMask;
            codes[m] = (codes[m] & HuffMask) | (outputIndex << NumBits);
            codes[outputIndex] = (codes[outputIndex] & HuffMask) | freq;
            outputIndex++;
        }
        while (num - outputIndex > 1);

        Span<uint> lenCounters = stackalloc uint[MaxLen + 1];

        lenCounters.Clear();
        codes[--outputIndex] &= HuffMask;
        lenCounters[1] = 2;

        while (outputIndex > 0)
        {
            var len = (codes[codes[--outputIndex] >> NumBits] >> NumBits) + 1;

            codes[outputIndex] = (codes[outputIndex] & HuffMask) | (len << NumBits);

            if (len >= maxLen)
            {
                len = (uint)maxLen - 1;

                while (lenCounters[(int)len] == 0)
                {
                    len--;
                }
            }

            lenCounters[(int)len]--;
            lenCounters[(int)len + 1] += 2;
        }

        var symbolIndex = 0U;

        for (var level = maxLen; level != 0; level--)
        {
            for (var repeat = lenCounters[level]; repeat != 0; repeat--)
            {
                lens[codes[symbolIndex++] & HuffMask] = (byte)level;
            }
        }

        DeflateGenHuffCodes(lens, codes, numSymbols, lenCounters);
    }

    private static uint HuffmanGetPrice(uint[] freqs, int freqOffset, byte[] lens, int count)
    {
        var price = 0U;

        for (var i = 0; i < count; i++)
        {
            price += lens[i] * freqs[freqOffset + i];
        }

        return price;
    }

    private static uint HuffmanGetPrice(uint[] freqs, int freqOffset, int[] bits, int count)
    {
        var price = 0U;

        for (var i = 0; i < count; i++)
        {
            price += (uint)bits[i] * freqs[freqOffset + i];
        }

        return price;
    }

    private static uint HuffmanGetPriceEx(uint[] freqs, byte[] lens, int num, int[] extraBits, int extraBase) =>
        HuffmanGetPrice(freqs, 0, lens, num) + HuffmanGetPrice(freqs, extraBase, extraBits, num - extraBase);

    private void ResetCallState()
    {
        _posIn = 0;
        _posOut = 0;
        _inflightBits = 0;
        _bitPos = 0;
        _symbolCount = 0;
        _costBits = 0;
        _startPos = 0;
        _encodeMode = 0;
        _freqChanged = false;
        _lastBlock = false;
        _prevValid = false;
        _prevLongest = 0;
    }

    private void ResetMatchFinder()
    {
        _base = unchecked(_base + _offset + HistorySize32 + 1);

        if (_base > 0x7FFFFFFF)
        {
            _base = HistorySize32 + 1;
            Array.Clear(_hash);
        }

        _offset = 0;
        _cyclicPos = 0;
        _matchesIndex = 0;
        _matchesMatrix[0][0].Len = MatchMinLen - 1;
        _matchesMatrix[1][0].Len = MatchMinLen - 1;
    }

    private KiteMatch[] Matches => _matchesMatrix[_matchesIndex];

    private void WriteBits(Span<byte> destination, uint value, int bits)
    {
        var rem = 32 - _bitPos;

        _inflightBits |= rem != 0 ? value << _bitPos : 0U;

        if (bits > rem)
        {
            if (_posOut + 4 <= _outLen)
            {
                destination[_posOut] = (byte)_inflightBits;
                destination[_posOut + 1] = (byte)(_inflightBits >> 8);
                destination[_posOut + 2] = (byte)(_inflightBits >> 16);
                destination[_posOut + 3] = (byte)(_inflightBits >> 24);
            }
            else
            {
                for (var i = 0; i < 4 && _posOut + i < _outLen; i++)
                {
                    destination[_posOut + i] = (byte)(_inflightBits >> (i * 8));
                }
            }

            _posOut += 4;
            _inflightBits = value >> rem;
            _bitPos = bits - rem;
            return;
        }

        _bitPos += bits;
    }

    private void FlushBits(Span<byte> destination)
    {
        if (_bitPos == 0)
        {
            return;
        }

        var bytes = (_bitPos + 7) >> 3;

        for (var i = 0; i < bytes; i++)
        {
            if (_posOut + i >= _outLen)
            {
                break;
            }

            destination[_posOut + i] = (byte)(_inflightBits >> (i * 8));
        }

        _posOut += bytes;
        _bitPos = 0;
        _inflightBits = 0;
    }

    private static int DeflateDistSlot(uint pos)
    {
        var zz = 8U & unchecked(((1U << NumLogBits) - 1U - pos) >> (31 - 3));

        return FastPos[pos >> (int)zz] + (int)(zz * 2);
    }

    private static int Memcmp2(ReadOnlySpan<byte> buffer, int offset1, int offset2, int count)
    {
        var i = 0;

        while (i < count && buffer[offset1 + i] == buffer[offset2 + i])
        {
            i++;
        }

        return i;
    }

    private int GetMatches(ReadOnlySpan<byte> buffer, int depth, int bestLen)
    {
        var cur = (int)_offset;

        if (buffer.Length - cur < bestLen + 1)
        {
            return -1;
        }

        var v = (uint)(buffer[cur] | (buffer[cur + 1] << 8));
        var hv = v ^ CrcCcittTable[buffer[cur + 2]];
        var curMatch = _hash[hv];
        var p = unchecked(_base + _offset);

        _hash[hv] = p;
        _chain[_cyclicPos] = curMatch;

        var wsiz = (uint)_wsiz;
        var k = 1;

        if (depth != 0)
        {
            var wpos = wsiz + (uint)_cyclicPos;

            var maxLen = Math.Min(_niceLen, buffer.Length - cur);

            do
            {
                var diff = unchecked(p - curMatch);

                if (diff >= wsiz)
                {
                    break;
                }

                var q = (int)unchecked(curMatch - _base);

                curMatch = _chain[unchecked(wpos - diff) & (wsiz - 1)];

                if (v == (uint)(buffer[q] | (buffer[q + 1] << 8)) &&
                    (bestLen < 3 ||
                     ((uint)(buffer[cur + bestLen - 1] | (buffer[cur + bestLen] << 8)) ==
                      (uint)(buffer[q + bestLen - 1] | (buffer[q + bestLen] << 8)) &&
                      buffer.Slice(cur + 3, bestLen - 3).SequenceEqual(buffer.Slice(q + 3, bestLen - 3)))))
                {
                    var i = Memcmp2(buffer, cur + bestLen + 1, q + bestLen + 1, (int)(maxLen - bestLen - 1));

                    bestLen += 1 + i;
                    k -= k >= MatchMatrixSize ? 1 : 0;
                    Matches[k++] = new KiteMatch { Len = (uint)bestLen, Dist = diff };

                    if (bestLen >= maxLen)
                    {
                        break;
                    }
                }
            }
            while (--depth != 0);
        }

        _offset++;
        _cyclicPos = (int)(unchecked((uint)_cyclicPos + 1) & (wsiz - 1));
        return k - 1;
    }

    private void Skip(ReadOnlySpan<byte> buffer)
    {
        if (GetMatches(buffer, 0, MatchMinLen - 1) >= 0)
        {
            return;
        }

        _offset++;
    }

    private void StartBlock()
    {
        Array.Clear(_mainFreqs);
        Array.Clear(_distFreqs);

        // The C encoder clears only the first table; the alternating table is rewritten before it is used.
        var t = _tables[0];

        Array.Clear(t.MainCodes);
        Array.Clear(t.LitLenLevels);
        Array.Clear(t.DistCodes);
        Array.Clear(t.DistLevels);
        Array.Clear(t.LevelCodes);
        Array.Clear(t.LevelLens);
        t.NumLitLens = 0;
        t.NumDistLens = 0;
        t.NumBlCodes = 0;

        _symbolCount = 0;
        _mainFreqs[SymbolEndOfBlock]++;
        _encodeMode = FixedHuffman;
        _tabIndex = 0;
        _costBits = 3U + StaticHuffLitLenLevels[SymbolEndOfBlock];
    }

    private void ScanLens(int numLens, byte[] lens, uint[] freqs)
    {
        var prevLen = -1;
        var nextLen = (int)lens[0];
        var count = 0;
        var maxCount = 7;
        var minCount = 4;

        if (nextLen == 0)
        {
            maxCount = 138;
            minCount = 3;
        }

        for (var n = 0; n < numLens; n++)
        {
            var curLen = nextLen;

            nextLen = n + 1 < numLens ? lens[n + 1] : -1;
            ++count;

            if (count < maxCount && curLen == nextLen)
            {
                continue;
            }

            if (count < minCount)
            {
                freqs[curLen] += (uint)count;
            }
            else if (curLen != 0)
            {
                if (curLen != prevLen)
                {
                    freqs[curLen]++;
                }

                freqs[BitLensRepNumber36]++;
            }
            else if (count <= 10)
            {
                freqs[BitLens0Number310]++;
            }
            else
            {
                freqs[BitLens0Number11138]++;
            }

            count = 0;
            prevLen = curLen;

            if (nextLen == 0)
            {
                maxCount = 138;
                minCount = 3;
            }
            else if (curLen == nextLen)
            {
                maxCount = 6;
                minCount = 3;
            }
            else
            {
                maxCount = 7;
                minCount = 4;
            }
        }
    }

    private void SendTree(Span<byte> destination, byte[] lens, int numLens)
    {
        var prevLen = -1;
        var nextLen = (int)lens[0];
        var count = 0;
        var maxCount = 7;
        var minCount = 4;
        var table = _tables[_tabIndex];
        var blLens = table.LevelLens;
        var blCodes = table.LevelCodes;

        if (nextLen == 0)
        {
            maxCount = 138;
            minCount = 3;
        }

        for (var n = 0; n < numLens; n++)
        {
            var curLen = nextLen;

            nextLen = n + 1 < numLens ? lens[n + 1] : -1;
            ++count;

            if (count < maxCount && curLen == nextLen)
            {
                continue;
            }

            if (count < minCount)
            {
                for (var i = 0; i < count; i++)
                {
                    WriteBits(destination, blCodes[curLen], blLens[curLen]);
                }
            }
            else if (curLen != 0)
            {
                if (curLen != prevLen)
                {
                    WriteBits(destination, blCodes[curLen], blLens[curLen]);
                    count--;
                }

                WriteBits(destination, blCodes[BitLensRepNumber36], blLens[BitLensRepNumber36]);
                WriteBits(destination, (uint)(count - 3), 2);
            }
            else if (count <= 10)
            {
                WriteBits(destination, blCodes[BitLens0Number310], blLens[BitLens0Number310]);
                WriteBits(destination, (uint)(count - 3), 3);
            }
            else
            {
                WriteBits(destination, blCodes[BitLens0Number11138], blLens[BitLens0Number11138]);
                WriteBits(destination, (uint)(count - 11), 7);
            }

            count = 0;
            prevLen = curLen;

            if (nextLen == 0)
            {
                maxCount = 138;
                minCount = 3;
            }
            else if (curLen == nextLen)
            {
                maxCount = 6;
                minCount = 3;
            }
            else
            {
                maxCount = 7;
                minCount = 4;
            }
        }
    }

    private void SetFixedTrees(Span<byte> destination) =>
        WriteBits(destination, (uint)((FixedHuffman << 1) + (_lastBlock ? 1 : 0)), 3);

    private void SendTrees(Span<byte> destination)
    {
        var t = _tables[_tabIndex];

        WriteBits(destination, (uint)((DynamicHuffman << 1) + (_lastBlock ? 1 : 0)), 3);
        WriteBits(destination, (uint)(t.NumLitLens - NumLitLenCodesMin), 5);
        WriteBits(destination, (uint)(t.NumDistLens - NumDistCodesMin), 5);
        WriteBits(destination, (uint)(t.NumBlCodes - NumLensCodesMin), 4);

        for (var i = 0; i < t.NumBlCodes; i++)
        {
            WriteBits(destination, t.LevelLens[CodeLengthAlphabetOrder[i]], 3);
        }

        HuffmanReverseBits(t.LevelCodes, t.LevelLens, LensTableSize);
        SendTree(destination, t.LitLenLevels, t.NumLitLens);
        SendTree(destination, t.DistLevels, t.NumDistLens);
    }

    private void FixDynBlock()
    {
        var t = _tables[_tabIndex];

        if (!_freqChanged)
        {
            return;
        }

        HuffmanGenerate(_mainFreqs, t.MainCodes, t.LitLenLevels, MainTableSize, MaxLen);
        HuffmanGenerate(_distFreqs, t.DistCodes, t.DistLevels, DistTableSize32, MaxLen);

        var numLitLens = MainTableSize;

        while (numLitLens > NumLitLenCodesMin && t.LitLenLevels[numLitLens - 1] == 0)
        {
            --numLitLens;
        }

        var numDistLens = DistTableSize32;

        while (numDistLens > NumDistCodesMin && t.DistLevels[numDistLens - 1] == 0)
        {
            --numDistLens;
        }

        Array.Clear(_levelFreqs);
        ScanLens(numLitLens, t.LitLenLevels, _levelFreqs);
        ScanLens(numDistLens, t.DistLevels, _levelFreqs);
        HuffmanGenerate(_levelFreqs, t.LevelCodes, t.LevelLens, LensTableSize, 7);

        var numBlCodes = LensTableSize;

        while (numBlCodes > NumLensCodesMin && t.LevelLens[CodeLengthAlphabetOrder[numBlCodes - 1]] == 0)
        {
            --numBlCodes;
        }

        t.NumLitLens = numLitLens;
        t.NumDistLens = numDistLens;
        t.NumBlCodes = numBlCodes;

        var optMainLen = HuffmanGetPriceEx(_mainFreqs, t.LitLenLevels, MainTableSize, LenExtraBits32, SymbolMatch) +
            HuffmanGetPriceEx(_distFreqs, t.DistLevels, DistTableSize32, DistExtraBits, 0);

        _costBits = unchecked(3U + 5 + 5 + 4 + (uint)(3 * numBlCodes) +
            HuffmanGetPriceEx(_levelFreqs, t.LevelLens, LensTableSize, LevelExtraBits, TableDirectLevels) +
            optMainLen);
        _freqChanged = false;
    }

    private bool CountCode(bool literal, int lenSlot, int distSlot)
    {
        var t = _tables[_tabIndex];
        var lenBase = literal ? 0 : SymbolMatch;
        var rem = unchecked((ulong)(uint)(_outLen - _posOut) * 8UL - (uint)_bitPos);
        var recalc = false;
        var bits = 0U;

        _freqChanged = true;
        _mainFreqs[lenBase + lenSlot]++;

        if (!literal)
        {
            _distFreqs[distSlot]++;
        }

        if (_encodeMode == FixedHuffman)
        {
            if (literal)
            {
                bits = StaticHuffLitLenLevels[lenSlot];
            }
            else
            {
                bits = (uint)(StaticHuffLitLenLevels[SymbolMatch + lenSlot] + LenExtraBits32[lenSlot] + 5 + DistExtraBits[distSlot]);
            }
        }
        else
        {
            recalc = (!literal && t.DistLevels[distSlot] == 0) || t.LitLenLevels[lenBase + lenSlot] == 0;

            if (recalc)
            {
                _tabIndex ^= 1;
                FixDynBlock();
                bits = 0;
            }
            else if (literal)
            {
                bits = t.LitLenLevels[lenSlot];
            }
            else
            {
                bits = (uint)(t.DistLevels[distSlot] + DistExtraBits[distSlot] + t.LitLenLevels[SymbolMatch + lenSlot] + LenExtraBits32[lenSlot]);
            }
        }

        var cost = unchecked(_costBits + bits);

        if (rem < cost)
        {
            --_mainFreqs[lenBase + lenSlot];

            if (!literal)
            {
                --_distFreqs[distSlot];
            }

            if (recalc)
            {
                _tabIndex ^= 1;
            }

            return false;
        }

        _costBits += bits;
        return true;
    }

    private bool Tally(uint matchLen, uint matchDist)
    {
        var index = _symbolCount;
        var fixedCost = uint.MaxValue;
        var hasSpace = false;

        _symbolsBuffer[index].Len = (ushort)matchLen;
        _symbolsBuffer[index].Dist = (ushort)matchDist;

        while (true)
        {
            if (_symbolsBuffer[index].Len < MatchMinLen)
            {
                hasSpace = CountCode(true, _symbolsBuffer[index].Dist, 0);
            }
            else
            {
                var lc = (uint)(_symbolsBuffer[index].Len - MatchMinLen);
                var lenSlot = LenSlots[(int)lc];
                var distSlot = DeflateDistSlot((uint)(_symbolsBuffer[index].Dist - 1));

                hasSpace = CountCode(false, lenSlot, distSlot);
            }

            if (hasSpace)
            {
                break;
            }

            if (_encodeMode == FixedHuffman)
            {
                fixedCost = _costBits;
                _encodeMode = DynamicHuffman;
                continue;
            }

            _lastBlock = true;

            if (fixedCost <= _costBits)
            {
                _encodeMode = FixedHuffman;
            }

            return true;
        }

        ++_symbolCount;
        return false;
    }

    private void WriteStore(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        var firstBlock = _startPos == 0 && _bitPos == 0;
        var totalSize = unchecked((uint)(_posIn - (_prevValid ? 1 : 0) - _startPos));

        do
        {
            var len = Math.Min(totalSize, 65535U);

            totalSize -= len;
            WriteBits(destination, (uint)((firstBlock ? 1 << 3 : 0) | (StoredBlock << 1) | (_lastBlock && totalSize == 0 ? 1 : 0)), 3 + (firstBlock ? 1 : 0));
            FlushBits(destination);
            WriteBits(destination, len, 16);
            WriteBits(destination, len ^ 0xffffU, 16);
            FlushBits(destination);

            var copy = (int)Math.Min(len, (uint)Math.Max(0, _outLen - _posOut));

            if (copy > 0)
            {
                source.Slice(_startPos, copy).CopyTo(destination.Slice(_posOut, copy));
            }

            _posOut += (int)len;
            _startPos += (int)len;
        }
        while (totalSize != 0);
    }

    private void WriteBlock(Span<byte> destination, bool fixedBlock)
    {
        uint[] mainCodes;
        uint[] distCodes;
        byte[] litLenLevels;
        byte[]? distLevels;

        if (!fixedBlock)
        {
            var t = _tables[_tabIndex];

            mainCodes = t.MainCodes;
            distCodes = t.DistCodes;
            litLenLevels = t.LitLenLevels;
            distLevels = t.DistLevels;
            HuffmanReverseBits(mainCodes, litLenLevels, MainTableSize);
            HuffmanReverseBits(distCodes, distLevels, DistTableSize32);
        }
        else
        {
            mainCodes = StaticHuffMainCodes;
            distCodes = StaticHuffDistCodes;
            litLenLevels = StaticHuffLitLenLevels;
            distLevels = null;
        }

        for (var i = 0; i < _symbolCount; ++i)
        {
            var sym = _symbolsBuffer[i];

            if (sym.Len < MatchMinLen)
            {
                WriteBits(destination, mainCodes[sym.Dist], litLenLevels[sym.Dist]);
            }
            else
            {
                var lc = (uint)(sym.Len - MatchMinLen);
                var lenSlot = LenSlots[(int)lc];

                WriteBits(destination, mainCodes[SymbolMatch + lenSlot], litLenLevels[SymbolMatch + lenSlot]);
                WriteBits(destination, lc - (uint)LenStart32[lenSlot], LenExtraBits32[lenSlot]);

                var distSlot = DeflateDistSlot((uint)(sym.Dist - 1));

                WriteBits(destination, distCodes[distSlot], fixedBlock ? 5 : distLevels![distSlot]);
                WriteBits(destination, (uint)(sym.Dist - 1) - DistStart[distSlot], DistExtraBits[distSlot]);
            }
        }

        WriteBits(destination, mainCodes[SymbolEndOfBlock], litLenLevels[SymbolEndOfBlock]);
    }

    private void EndBlock()
    {
        var remaining = unchecked((ulong)(uint)(_outLen - _posOut));

        if (_encodeMode == FixedHuffman)
        {
            var fixedCost = _costBits;

            FixDynBlock();

            if (fixedCost > _costBits)
            {
                _encodeMode = DynamicHuffman;
            }
            else
            {
                _costBits = fixedCost;
            }

            var storeLen = unchecked((uint)(_posIn - (_prevValid ? 1 : 0) - _startPos));
            var storeBlocks = Math.Max((storeLen + 65534U) / 65535U, 1U);
            var storeCost = unchecked((uint)(8 - _bitPos) + storeBlocks - 1U + (storeBlocks * 32U) + (storeLen * 8U));

            if (_costBits > storeCost)
            {
                _costBits = storeCost;
                _encodeMode = StoredBlock;
            }
        }

        if (unchecked(_costBits + (uint)_bitPos + 3U + StaticHuffLitLenLevels[SymbolEndOfBlock]) >= remaining * 8UL)
        {
            _lastBlock = true;
        }
    }

    private bool CommitBlock(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (_encodeMode == FixedHuffman)
        {
            SetFixedTrees(destination);
            WriteBlock(destination, true);
        }
        else if (_encodeMode == DynamicHuffman)
        {
            SendTrees(destination);
            WriteBlock(destination, false);
        }
        else
        {
            WriteStore(source, destination);
        }

        _startPos = unchecked(_posIn - (_prevValid ? 1 : 0));
        return _lastBlock;
    }

    private bool CompressFast(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        StartBlock();

        while (true)
        {
            var matches = GetMatches(source, _depth, MatchMinLen - 1);
            var haveMatch = matches > 0;
            var len = 0U;
            var dist = 0U;

            if (haveMatch)
            {
                len = Matches[matches].Len;
                dist = Matches[matches].Dist;

                if (len == MatchMinLen && dist > ZlibDistanceTooFar)
                {
                    haveMatch = false;
                }
            }

            if (haveMatch)
            {
                if (Tally(len, dist))
                {
                    break;
                }

                _posIn += (int)len;

                while (--len != 0)
                {
                    Skip(source);
                }
            }
            else
            {
                Matches[0].Dist = source[_posIn];

                if (Tally(Matches[0].Len, Matches[0].Dist))
                {
                    break;
                }

                ++_posIn;
            }

            _lastBlock |= _posIn >= source.Length;

            if (_posIn >= source.Length || _symbolCount >= MaxSymbols)
            {
                EndBlock();
                break;
            }
        }

        return CommitBlock(source, destination);
    }

    private bool CompressSlow(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        var flush = false;
        var eos = false;

        StartBlock();

        while (true)
        {
            var prev = Matches;
            var len = (uint)(MatchMinLen - 1);
            var matches = 0;
            var len0 = 0U;

            _matchesIndex ^= 1;
            Matches[0].Dist = source[_posIn];

            len0 = prev[_prevLongest].Len;

            if (len0 < _maxLazy)
            {
                matches = GetMatches(source, _depth >> (len0 >= _goodLen ? 1 : 0), (int)len0);

                if (matches > 0)
                {
                    len = Matches[matches].Len;

                    if (len == MatchMinLen && Matches[matches].Dist > ZlibDistanceTooFar)
                    {
                        matches = 0;
                        len = MatchMinLen - 1;
                    }
                }
                else
                {
                    matches = 0;
                }
            }
            else
            {
                matches = 0;
                Skip(source);
            }

            if (len < len0)
            {
                if (Tally(prev[_prevLongest].Len, prev[_prevLongest].Dist))
                {
                    break;
                }

                _posIn += (int)--len0;

                while (--len0 != 0)
                {
                    Skip(source);
                }

                _prevValid = false;
                _prevLongest = 0;
            }
            else
            {
                if (!_prevValid)
                {
                    _prevValid = true;
                }
                else if (Tally(prev[0].Len, prev[0].Dist))
                {
                    break;
                }

                ++_posIn;
                _prevLongest = matches;
            }

            eos = _posIn >= source.Length;

            if (eos || _symbolCount >= MaxSymbols)
            {
                _lastBlock |= eos;
                flush = true;
                break;
            }
        }

        if (flush)
        {
            if (eos && _prevValid)
            {
                if (!Tally(Matches[_prevLongest].Len, Matches[_prevLongest].Dist))
                {
                    _prevValid = false;
                }
            }

            EndBlock();
        }

        return CommitBlock(source, destination);
    }

    private struct KiteMatch
    {
        public uint Len;
        public uint Dist;
    }

    private struct KiteSymbol
    {
        public ushort Len;
        public ushort Dist;
    }

    private readonly struct KiteMatchFinderConfig(int goodLength, int maxLazy, int niceLength, int depth, bool lazySearch)
    {
        public int GoodLength { get; } = goodLength;

        public int MaxLazy { get; } = maxLazy;

        public int NiceLength { get; } = niceLength;

        public int Depth { get; } = depth;

        public bool LazySearch { get; } = lazySearch;
    }

    private sealed class KiteHuffmanTable
    {
        public uint[] MainCodes { get; } = new uint[MainTableSize];

        public byte[] LitLenLevels { get; } = new byte[MainTableSize];

        public uint[] DistCodes { get; } = new uint[DistTableSize32];

        public byte[] DistLevels { get; } = new byte[DistTableSize32];

        public uint[] LevelCodes { get; } = new uint[LensTableSize];

        public byte[] LevelLens { get; } = new byte[LensTableSize];

        public int NumLitLens { get; set; }

        public int NumDistLens { get; set; }

        public int NumBlCodes { get; set; }
    }
}