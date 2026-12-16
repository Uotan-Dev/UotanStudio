using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static System.Runtime.CompilerServices.Unsafe;
using static UotanStudio.Compress.Processor.Lz4.Internal.Mem;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Single-shot high compression path with a freshly initialized state (no dictionary, no dictionary context),
/// covering the three strategies : lz4mid (level 2), hash chain (levels 3-9) and optimal parser (levels 10-12).
/// Output is deterministic for the same input and parameters.
/// </summary>
/// <remarks>
/// Positions are managed references (<c>ref byte</c>). In single-shot mode, the prefix (hc4->prefixStart) is the source :
/// it is passed explicitly as <c>prefixPtr</c>. The C helpers updating ip / op / anchor through pointers to pointers
/// (LZ4HC_encodeSequence, LZ4HC_encodeLastLiterals) return the number of bytes written instead.
/// </remarks>
internal static unsafe class LZ4HC
{
    public const int CLEVEL_MIN = 2;
    public const int CLEVEL_DEFAULT = 9;
    public const int CLEVEL_OPT_MIN = 10;
    public const int CLEVEL_MAX = 12;

    private const int DICTIONARY_LOGSIZE = 16;
    private const int MAXD = 1 << DICTIONARY_LOGSIZE;
    private const int HASH_LOG = 15;
    private const int HASHTABLESIZE = 1 << HASH_LOG;

    private const int MID_HASHSIZE = 8;
    private const int MID_HASHLOG = HASH_LOG - 1;
    private const int MID_HASHTABLESIZE = 1 << MID_HASHLOG;

    private const int OPTIMAL_ML = (int)((ML_MASK - 1) + MINMATCH);
    private const int LZ4_OPT_NUM = 1 << 12;
    private const int TRAILING_LITERALS = 3;

    /// <summary>Returned by EncodeSequence / EncodeLastLiterals when dst is too small (limitedOutput).</summary>
    private const nint Overflow = -1;

    internal enum Strategy
    {
        Mid, HC, Opt
    }

    /// <summary>How a strategy handles the output capacity.</summary>
    internal enum OutputLimit
    {
        /// <summary>Not limited : dst holds the maximum compressed bound, so no check is needed.</summary>
        NotLimited = 0,

        /// <summary>limitedOutput : compression fails (returns 0) when dst is too small.</summary>
        Limited = 1,

        /// <summary>Fill output : encode as much of the input as fits.</summary>
        FillOutput = 2,
    }

    /// <param name="fullUpdate">Whether the optimal parser searches every position: it is set from
    /// <see cref="CLEVEL_MAX"/> on (level 12 only).</param>
    internal readonly struct CParams(Strategy strat, int nbSearches, int targetLength, bool fullUpdate)
    {
        public readonly Strategy Strat = strat;
        public readonly int NbSearches = nbSearches;
        public readonly int TargetLength = targetLength;
        public readonly bool FullUpdate = fullUpdate;
    }

    private static readonly CParams[] ClTable =
    [
        new(Strategy.Mid, 2, 16, false),     // 0, unused
        new(Strategy.Mid, 2, 16, false),     // 1, unused
        new(Strategy.Mid, 2, 16, false),     // 2
        new(Strategy.HC, 4, 16, false),      // 3
        new(Strategy.HC, 8, 16, false),      // 4
        new(Strategy.HC, 16, 16, false),     // 5
        new(Strategy.HC, 32, 16, false),     // 6
        new(Strategy.HC, 64, 16, false),     // 7
        new(Strategy.HC, 128, 16, false),    // 8
        new(Strategy.HC, 256, 16, false),    // 9
        new(Strategy.Opt, 96, 64, false),    // 10 == CLEVEL_OPT_MIN
        new(Strategy.Opt, 512, 128, false),  // 11
        new(Strategy.Opt, 16384, LZ4_OPT_NUM, true), // 12 == CLEVEL_MAX, ultra mode
    ];

    private static CParams GetCLevelParams(int cLevel)
    {
        if (cLevel < 1)
        {
            cLevel = CLEVEL_DEFAULT;
        }

        cLevel = Math.Min(CLEVEL_MAX, cLevel);
        return ClTable[cLevel];
    }

    // ---------------------------------------------------------------- state

    [StructLayout(LayoutKind.Sequential)]
    internal struct Optimal
    {
        public int Price;
        public int Off;
        public int Mlen;   // 1 means literal
        public int Litlen;
    }

    private struct Match
    {
        public int Off;
        public int Len;
        public int Back;   // negative value
    }

    /// <summary>LZ4HC_CCtx_internal (without prefixStart, passed as prefixPtr, nor the dictionary related fields).</summary>
    internal struct Ctx
    {
        public uint* HashTable;
        public ushort* ChainTable;
        public uint DictLimit;
        public uint LowLimit;
        public uint NextToUpdate;
        public bool FavorDecSpeed;
        public Optimal* Opt;
    }

    /// <summary>
    /// Working memory : tables (256 KB) and optimal parser buffer (64 KB), pinned.
    /// Single-shot compression uses one per thread ; each frame encoder stream owns one.
    /// </summary>
    internal sealed class Workspace
    {
        public readonly uint[] HashTable = GC.AllocateUninitializedArray<uint>(HASHTABLESIZE, pinned: true);
        public readonly ushort[] ChainTable = GC.AllocateUninitializedArray<ushort>(MAXD, pinned: true);
        public readonly Optimal[] Opt = GC.AllocateUninitializedArray<Optimal>(LZ4_OPT_NUM + TRAILING_LITERALS, pinned: true);

        /// <summary>
        /// Single-shot compression : the index the next call can start at without clearing the tables, at least 64 KB past
        /// every index they hold ; 0 when they must be cleared (new, or used by a frame).
        /// </summary>
        public uint NextIndex;
    }

    /// <summary>Highest index a single-shot call may reach without clearing the tables (indexes stay below 2 GB).</summary>
    private const uint ReuseIndexLimit = 0x7FFF0000 - (64 * KB);

    [ThreadStatic] private static Workspace? t_workspace;

    /// <summary>Tests : where the next single-shot call of this thread starts (0 : the tables will be cleared).</summary>
    internal static uint SingleShotNextIndex
    {
        get => (t_workspace ??= new Workspace()).NextIndex;
        set => (t_workspace ??= new Workspace()).NextIndex = value;
    }

    /// <summary>Tests : the highest index a single-shot call reaches without clearing the tables.</summary>
    internal const uint SingleShotReuseLimit = ReuseIndexLimit;

    // ---------------------------------------------------------------- hashing

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashPtr(ref byte p) => (ReadUnaligned<uint>(ref p) * 2654435761U) >> ((MINMATCH * 8) - HASH_LOG);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint MidHash4Ptr(ref byte p) => (ReadUnaligned<uint>(ref p) * 2654435761U) >> (32 - MID_HASHLOG);

    /// <summary>LZ4MID_hash7 of LZ4_readLE64 : hashes the lower 56 bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint MidHash8Ptr(ref byte p) => (uint)(((ReadUnaligned<ulong>(ref p) << (64 - 56)) * 58295818150454627UL) >> (64 - MID_HASHLOG));

    // ---------------------------------------------------------------- entry point

    /// <summary>
    /// LZ4_compress_HC() equivalent. favorDecSpeed matches LZ4_favorDecompressionSpeed() (only used by levels >= 10).
    /// </summary>
    public static int Compress(ref byte src, ref byte dst, int srcSize, int dstCapacity, int compressionLevel, bool favorDecSpeed)
    {
        OutputLimit limit = dstCapacity < LZ4Codec.CompressBound(srcSize) ? OutputLimit.Limited : OutputLimit.NotLimited;
        return CompressCore(ref src, ref dst, srcSize, dstCapacity, compressionLevel, favorDecSpeed, limit, out _);
    }

    /// <summary>
    /// LZ4_compress_HC_destSize() : compresses as much of the input as fits into <paramref name="dstCapacity"/> bytes.
    /// </summary>
    /// <param name="consumed">Number of input bytes encoded : the prefix of the input that was compressed.</param>
    /// <returns>Number of bytes written into dst (never more than dstCapacity), or 0 if nothing can be stored.</returns>
    /// <remarks>
    /// LZ4_compress_HC_destSize() always compresses with fillOutput ; once dstCapacity reaches LZ4_compressBound(),
    /// no check can fail and the output is that of LZ4_compress_HC(), which <see cref="Compress"/> produces directly.
    /// </remarks>
    public static int CompressDestSize(ref byte src, ref byte dst, int srcSize, int dstCapacity, int compressionLevel, bool favorDecSpeed,
        out int consumed)
    {
        compressionLevel = ClampLevel(compressionLevel);   // LZ4_setCompressionLevel()

        if (dstCapacity >= LZ4Codec.CompressBound(srcSize))   // the whole input fits
        {
            int full = CompressCore(ref src, ref dst, srcSize, dstCapacity, compressionLevel, favorDecSpeed, OutputLimit.NotLimited, out _);
            consumed = full > 0 ? srcSize : 0;
            return full;
        }

        return CompressCore(ref src, ref dst, srcSize, dstCapacity, compressionLevel, favorDecSpeed, OutputLimit.FillOutput, out consumed);
    }

    private static int ClampLevel(int compressionLevel)
    {
        if (compressionLevel < 1)
        {
            return CLEVEL_DEFAULT;
        }

        return Math.Min(CLEVEL_MAX, compressionLevel);
    }

    /// <summary>LZ4HC_compress_generic_internal() : input sanitization, state, then the strategy of the level.</summary>
    private static int CompressCore(ref byte src, ref byte dst, int srcSize, int dstCapacity, int compressionLevel, bool favorDecSpeed,
        OutputLimit limit, out int consumed)
    {
        compressionLevel = ClampLevel(compressionLevel);   // LZ4_setCompressionLevel()
        consumed = 0;

        // LZ4HC_compress_generic_internal() : input sanitization
        if ((uint)srcSize > (uint)LZ4Codec.MaxInputSize)
        {
            return 0;
        }

        if (dstCapacity < 1)
        {
            return 0;
        }

        if (srcSize == 0)
        {
            dst = 0;
            return 1;
        }

        Workspace ws = t_workspace ??= new Workspace();
        CParams cParam = GetCLevelParams(compressionLevel);
        fixed (uint* hashTable = ws.HashTable)
        fixed (ushort* chainTable = ws.ChainTable)
        fixed (Optimal* opt = ws.Opt)
        {
            // LZ4_initStreamHC() : the state is zeroed ; LZ4HC_init_internal() : indexes start at 64 KB.
            // The hash chain and the optimal parser (levels 3 to 12) skip the clearing when the tables hold only indexes at
            // least 64 KB below the start : the search rejects every candidate below the start (lowestMatchIndex), and a
            // chain entry from such an index is clamped to LZ4_DISTANCE_MAX, as from a zeroed entry. Same output, as native
            // gives when a state is reused without being cleared. Level 2 (lz4mid) keeps a zeroed state.
            // The rule doesn't depend on how much of the input is consumed : the tables are dropped as a whole
            // (native LZ4HC_dropPositions() only serves a reused stream, and never changes the bytes of this call).
            uint startIndex = ws.NextIndex;
            if (cParam.Strat == Strategy.Mid || startIndex == 0 || (ulong)startIndex + (uint)srcSize > ReuseIndexLimit)
            {
                new Span<uint>(hashTable, HASHTABLESIZE).Clear();
                new Span<ushort>(chainTable, MAXD).Clear();
                startIndex = 64 * KB;
            }

            ws.NextIndex = 0;   // until this call completes
            Ctx ctx;
            ctx.HashTable = hashTable;
            ctx.ChainTable = chainTable;
            ctx.DictLimit = startIndex;
            ctx.LowLimit = startIndex;
            ctx.NextToUpdate = startIndex;
            ctx.FavorDecSpeed = favorDecSpeed;
            ctx.Opt = opt;

            int result = CompressWithStrategy(ref ctx, cParam, ref src, ref src, ref dst, srcSize, dstCapacity, limit, out consumed);
            ws.NextIndex = startIndex + (uint)srcSize + (64 * KB);
            return result;
        }
    }

    /// <summary>LZ4HC_compress_generic_internal() : runs the strategy of the level, for input [src, src + srcSize) of prefix prefixPtr.</summary>
    private static int CompressWithStrategy(ref Ctx ctx, CParams cParam, ref byte prefixPtr, ref byte src, ref byte dst,
        int srcSize, int dstCapacity, OutputLimit limit, out int consumed)
    {
        return cParam.Strat switch
        {
            Strategy.Mid => MidCompress(ref ctx, ref prefixPtr, ref src, ref dst, srcSize, dstCapacity, limit, out consumed),
            Strategy.HC => CompressHashChain(ref ctx, ref prefixPtr, ref src, ref dst, srcSize, dstCapacity, cParam.NbSearches, limit, out consumed),
            _ => CompressOptimal(ref ctx, ref prefixPtr, ref src, ref dst, srcSize, dstCapacity,
                    cParam.NbSearches, cParam.TargetLength, cParam.FullUpdate, limit, ctx.FavorDecSpeed, out consumed),
        };
    }

    // ---------------------------------------------------------------- frames (LZ4F_compressFrame())

    /// <summary>
    /// HC state of a frame (LZ4F_compressFrame()) : an extended LZ4_streamHC_t, zeroed at frame start (LZ4F_initLZ4State()),
    /// kept across the blocks of the frame. Its tables are those of a <see cref="Workspace"/>, which must remain alive.
    /// Linked blocks : HC indexes are frame positions + <see cref="IndexDelta"/> (64 KB at frame start).
    /// </summary>
    internal struct FrameState
    {
        internal Ctx Ctx;
        internal CParams Params;
        internal uint EndIndex;      // independent blocks : dictLimit + (end - prefixStart) of the previous block
        internal bool Started;       // linked blocks : LZ4HC_init_internal() done (first block)
        internal long IndexDelta;    // linked blocks : HC index of frame position p = p + IndexDelta
        internal long PrefixStart;   // linked blocks : frame position of prefixStart (0, or the dictionary reloaded at 2 GB)
    }

    /// <summary>LZ4F_initLZ4State() + LZ4F_startStream(), on the per-thread workspace (one-shot compression).</summary>
    public static void BeginFrame(ref FrameState state, int compressionLevel, bool favorDecSpeed) =>
        BeginFrame(ref state, t_workspace ??= new Workspace(), compressionLevel, favorDecSpeed);

    /// <summary>LZ4F_initLZ4State() + LZ4F_startStream() : zeroed tables, compression level, favorDecSpeed.</summary>
    public static void BeginFrame(ref FrameState state, Workspace ws, int compressionLevel, bool favorDecSpeed)
    {
        ws.NextIndex = 0;   // the frame fills the tables with its own indexes
        state = default;
        // pinned arrays (pinned object heap) : their address is stable
        state.Ctx.HashTable = (uint*)AsPointer(ref MemoryMarshal.GetArrayDataReference(ws.HashTable));
        state.Ctx.ChainTable = (ushort*)AsPointer(ref MemoryMarshal.GetArrayDataReference(ws.ChainTable));
        state.Ctx.Opt = (Optimal*)AsPointer(ref MemoryMarshal.GetArrayDataReference(ws.Opt));
        new Span<uint>(state.Ctx.HashTable, HASHTABLESIZE).Clear();
        new Span<ushort>(state.Ctx.ChainTable, MAXD).Clear();
        state.Ctx.DictLimit = 0;
        state.Ctx.LowLimit = 0;
        state.Ctx.NextToUpdate = 0;
        state.Ctx.FavorDecSpeed = favorDecSpeed;
        state.EndIndex = 0;

        // LZ4_setCompressionLevel()
        if (compressionLevel < 1)
        {
            compressionLevel = CLEVEL_DEFAULT;
        }

        state.Params = GetCLevelParams(Math.Min(compressionLevel, CLEVEL_MAX));
    }

    /// <summary>
    /// LZ4F_compressBlockHC_continue() : LZ4_compress_HC_continue() on consecutive blocks of a frame.
    /// The stream starts at the first block (LZ4HC_init_internal() : indexes from 64 KB), and continues in prefix mode :
    /// the prefix is the frame start, all previous blocks are history (within LZ4_DISTANCE_MAX).
    /// The history in memory can be limited to a window : <paramref name="window"/> holds the frame from position
    /// <paramref name="windowPos"/> to the end of the block (at <paramref name="blockPos"/>), and must start at or before
    /// <see cref="HistoryStart"/> of the previous block. When indexes would exceed 2 GB, the stream restarts from the last
    /// 64 KB as dictionary (LZ4_loadDictHC()), as native.
    /// </summary>
    public static int CompressLinkedBlock(ref FrameState state, ref byte window, long windowPos, long blockPos, ref byte dst,
        int blockSize, int dstCapacity)
    {
        if (!state.Started)
        {
            // LZ4HC_init_internal() : prefixStart == first block
            state.Started = true;
            state.PrefixStart = blockPos;
            state.IndexDelta = (64 * KB) - blockPos;
            state.Ctx.DictLimit = 64 * KB;
            state.Ctx.LowLimit = 64 * KB;
            state.Ctx.NextToUpdate = 64 * KB;
        }
        else if (blockPos + state.IndexDelta > 1L << 31)
        {
            // Check overflow : (end - prefixStart) + dictLimit > 2 GB
            LoadDict(ref state, ref window, windowPos, blockPos - (64 * KB), 64 * KB);
        }

        if ((uint)blockSize > (uint)LZ4Codec.MaxInputSize || dstCapacity < 1)
        {
            return 0;
        }

        if (blockSize == 0)
        {
            dst = 0;
            return 1;
        }

        // prefix : the window start, or prefixStart if later (no position before it is referenced)
        long prefixPos = Math.Max(windowPos, state.PrefixStart);
        state.Ctx.DictLimit = (uint)(prefixPos + state.IndexDelta);
        ref byte prefixPtr = ref Add(ref window, (nint)(prefixPos - windowPos));
        OutputLimit limit = dstCapacity < LZ4Codec.CompressBound(blockSize) ? OutputLimit.Limited : OutputLimit.NotLimited;
        return CompressWithStrategy(ref state.Ctx, state.Params, ref prefixPtr, ref Add(ref window, (nint)(blockPos - windowPos)), ref dst,
            blockSize, dstCapacity, limit, out _);
    }

    /// <summary>
    /// Linked blocks : frame position from which the history must be kept in memory to compress the next block,
    /// after a block ending at <paramref name="blockEnd"/> : the last 64 KB, and the positions not inserted
    /// into the hash chains yet (nextToUpdate, which lazy insertion can leave a block behind ; not used by lz4mid).
    /// </summary>
    public static long HistoryStart(ref FrameState state, long blockEnd)
    {
        long start = blockEnd - (64 * KB);
        if (state.Started && state.Params.Strat != Strategy.Mid)
        {
            start = Math.Min(start, state.Ctx.NextToUpdate - state.IndexDelta);
        }

        return Math.Max(start, state.Started ? state.PrefixStart : 0);
    }

    /// <summary>
    /// LZ4_loadDictHC() : the stream restarts (zeroed tables, same parameters) with the dictionary at frame position
    /// <paramref name="dictPos"/> (<paramref name="dictSize"/> bytes, within the window) as prefix, indexed from 64 KB.
    /// </summary>
    private static void LoadDict(ref FrameState state, ref byte window, long windowPos, long dictPos, int dictSize)
    {
        new Span<uint>(state.Ctx.HashTable, HASHTABLESIZE).Clear();
        new Span<ushort>(state.Ctx.ChainTable, MAXD).Clear();
        state.PrefixStart = dictPos;
        state.IndexDelta = (64 * KB) - dictPos;
        state.Ctx.DictLimit = 64 * KB;
        state.Ctx.LowLimit = 64 * KB;
        state.Ctx.NextToUpdate = 64 * KB;
        ref byte dict = ref Add(ref window, (nint)(dictPos - windowPos));
        if (state.Params.Strat == Strategy.Mid)
        {
            MidFillHTable(ref state.Ctx, ref dict, dictSize);
        }
        else if (dictSize >= 4)
        {
            Insert(ref state.Ctx, ref dict, ref Add(ref dict, dictSize - 3));   // LZ4HC_Insert(ctx, end - 3)
        }
    }

    /// <summary>LZ4MID_fillHTable() : fills the lz4mid hash tables with references into the dictionary (the prefix).</summary>
    private static void MidFillHTable(ref Ctx ctx, ref byte prefixPtr, int size)
    {
        uint* hash4Table = ctx.HashTable;
        uint* hash8Table = hash4Table + MID_HASHTABLESIZE;
        uint prefixIdx = ctx.DictLimit;
        uint target = prefixIdx + (uint)size - MID_HASHSIZE;
        uint idx = ctx.NextToUpdate;
        if (size <= MID_HASHSIZE)
        {
            return;
        }

        for (; idx < target; idx += 3)
        {
            hash4Table[MidHash4Ptr(ref Add(ref prefixPtr, idx - prefixIdx))] = idx;
            hash8Table[MidHash8Ptr(ref Add(ref prefixPtr, idx + 1 - prefixIdx))] = idx + 1;
        }

        idx = (size > (32 * KB) + MID_HASHSIZE) ? target - (32 * KB) : ctx.NextToUpdate;
        for (; idx < target; idx += 1)
        {
            hash8Table[MidHash8Ptr(ref Add(ref prefixPtr, idx - prefixIdx))] = idx;
        }

        ctx.NextToUpdate = target;
    }

    /// <summary>
    /// LZ4F_compressBlockHC() : LZ4_resetStreamHC_fast() then LZ4_compress_HC_extStateHC_fastReset() for each block.
    /// Tables are not cleared : the indexes of each block start 64 KB beyond the end of the previous one,
    /// so that its entries are out of reach (LZ4HC_init_internal()), until indexes exceed 1 GB (tables cleared then).
    /// </summary>
    public static int CompressIndependentBlock(ref FrameState state, ref byte src, ref byte dst, int blockSize, int dstCapacity)
    {
        uint start = state.EndIndex;
        if (start > 1u << 30)
        {
            new Span<uint>(state.Ctx.HashTable, HASHTABLESIZE).Clear();
            new Span<ushort>(state.Ctx.ChainTable, MAXD).Clear();
            start = 0;
        }

        start += 64 * KB;
        state.Ctx.DictLimit = start;
        state.Ctx.LowLimit = start;
        state.Ctx.NextToUpdate = start;
        state.EndIndex = start + (uint)blockSize;

        if ((uint)blockSize > (uint)LZ4Codec.MaxInputSize || dstCapacity < 1)
        {
            return 0;
        }

        if (blockSize == 0)
        {
            dst = 0;
            return 1;
        }

        OutputLimit limit = dstCapacity < LZ4Codec.CompressBound(blockSize) ? OutputLimit.Limited : OutputLimit.NotLimited;
        return CompressWithStrategy(ref state.Ctx, state.Params, ref src, ref src, ref dst, blockSize, dstCapacity, limit, out _);
    }

    // ---------------------------------------------------------------- encoding

    /// <summary>
    /// LZ4HC_encodeSequence() : encodes the literals [anchor, ip) and a match at ip into op.
    /// Returns the number of bytes written into op, or <see cref="Overflow"/> if oend would be exceeded (limit only).
    /// On success, the caller advances op by the returned size, ip by matchLength, and sets anchor = ip.
    /// </summary>
    /// <param name="oend">End of dst. fillOutput : the checks reserve LASTLITERALS bytes for the final run of literals.</param>
    /// <param name="oendAdjust">LASTLITERALS in fillOutput mode (native oend precedes the end of dst by that much), 0 otherwise.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint EncodeSequence(ref byte ip, ref byte anchor, ref byte op, int matchLength, int offset, OutputLimit limit,
        ref byte oend, nint oendAdjust)
    {
        ref byte token = ref op;
        ref byte o = ref Add(ref op, 1);

        // Encode Literal length
        {
            nint litLen = ByteOffset(ref anchor, ref ip);
            // Check output limit : op + litLen/255 + litLen + (2+1+LASTLITERALS) > oend
            if ((limit != OutputLimit.NotLimited) && ((litLen / 255) + litLen + (2 + 1 + LASTLITERALS) > ByteOffset(ref o, ref oend) - oendAdjust))
            {
                return Overflow;
            }

            if (litLen >= (nint)RUN_MASK)
            {
                nint len = litLen - (nint)RUN_MASK;
                token = (byte)(RUN_MASK << ML_BITS);
                for (; len >= 255; len -= 255)
                {
                    o = 255;
                    o = ref Add(ref o, 1);
                }
                o = (byte)len;
                o = ref Add(ref o, 1);
            }
            else
            {
                token = (byte)(litLen << ML_BITS);
            }

            // Copy Literals
            WildCopy8(ref o, ref anchor, ref Add(ref o, litLen));
            o = ref Add(ref o, litLen);
        }

        // Encode Offset
        WriteUnaligned<ushort>(ref o, (ushort)offset);
        o = ref Add(ref o, 2);

        // Encode MatchLength
        {
            nint mlCode = (nint)matchLength - MINMATCH;
            if ((limit != OutputLimit.NotLimited) && ((mlCode / 255) + (1 + LASTLITERALS) > ByteOffset(ref o, ref oend) - oendAdjust))
            {
                return Overflow;
            }

            if (mlCode >= (nint)ML_MASK)
            {
                token += (byte)ML_MASK;
                mlCode -= (nint)ML_MASK;
                for (; mlCode >= 510; mlCode -= 510)
                {
                    o = 255;
                    Add(ref o, 1) = 255;
                    o = ref Add(ref o, 2);
                }
                if (mlCode >= 255)
                {
                    mlCode -= 255;
                    o = 255;
                    o = ref Add(ref o, 1);
                }
                o = (byte)mlCode;
                o = ref Add(ref o, 1);
            }
            else
            {
                token += (byte)mlCode;
            }
        }

        return ByteOffset(ref op, ref o);
    }

    /// <summary>
    /// LZ4HC_encodeLastLiterals() : encodes [anchor, iend) into op, truncated in fillOutput mode to fit into dst.
    /// Returns the number of bytes written, or <see cref="Overflow"/> if dst is too small (limitedOutput only).
    /// </summary>
    /// <param name="lastRun">The number of literals written : the caller moves ip to anchor + lastRun
    /// (before iend when the run was truncated).</param>
    private static nint EncodeLastLiterals(ref byte anchor, ref byte op, ref byte iend, OutputLimit limit, ref byte oend, out nint lastRun)
    {
        lastRun = ByteOffset(ref anchor, ref iend);
        nint llAdd = (lastRun + 255 - (nint)RUN_MASK) / 255;
        nint totalSize = 1 + llAdd + lastRun;
        if ((limit != OutputLimit.NotLimited) && (ByteOffset(ref op, ref oend) < totalSize))
        {
            if (limit == OutputLimit.Limited)
            {
                return Overflow;   // not enough space in dst
            }

            // adapt the run to fill dst
            lastRun = ByteOffset(ref op, ref oend) - 1;   /* token */
            llAdd = (lastRun + 256 - (nint)RUN_MASK) / 256;   /* additional length tokens */
            lastRun -= llAdd;
        }

        ref byte o = ref op;
        if (lastRun >= (nint)RUN_MASK)
        {
            nint accumulator = lastRun - (nint)RUN_MASK;
            o = (byte)(RUN_MASK << ML_BITS);
            o = ref Add(ref o, 1);
            for (; accumulator >= 255; accumulator -= 255)
            {
                o = 255;
                o = ref Add(ref o, 1);
            }
            o = (byte)accumulator;
            o = ref Add(ref o, 1);
        }
        else
        {
            o = (byte)(lastRun << ML_BITS);
            o = ref Add(ref o, 1);
        }
        MemoryMarshal.CreateReadOnlySpan(ref anchor, (int)lastRun).CopyTo(MemoryMarshal.CreateSpan(ref o, (int)lastRun));
        o = ref Add(ref o, lastRun);
        return ByteOffset(ref op, ref o);
    }

    /// <summary>
    /// LZ4HC_encodeLastSequence_fillOutput() : the current sequence doesn't fit into dst (fillOutput).
    /// It is encoded anyway if all its literals fit, its match shortened if need be,
    /// but only when that leaves enough room for the final run of literals (MFLIMIT).
    /// </summary>
    /// <param name="op">Start of the sequence (before the failed <see cref="EncodeSequence"/>).</param>
    /// <param name="encodedLength">Match length actually encoded (shortened when needed), 0 when nothing was encoded.</param>
    /// <returns>Number of bytes written into op, 0 when the sequence was not encoded. Native advances op, ip and anchor
    /// through pointers to pointers : the caller applies them, as a <c>ref</c> parameter reassignment would not propagate.</returns>
    private static nint EncodeLastSequenceFillOutput(ref byte ip, ref byte anchor, ref byte op, int matchLength, int offset,
        ref byte oend, nint oendAdjust, out int encodedLength)
    {
        encodedLength = 0;
        nint ll = ByteOffset(ref anchor, ref ip);
        nint llAddBytes = (ll + 240) / 255;
        nint llTotalCost = 1 + llAddBytes + ll;
        nint maxLitPos = ByteOffset(ref op, ref oend) - oendAdjust - 3;   /* maxLitPos - op : 2 for offset, 1 for token */
        if ((maxLitPos >= 0) && (llTotalCost <= maxLitPos))   /* all literals fit */
        {
            nint bytesLeftForMl = maxLitPos - llTotalCost;
            nint maxMlSize = MINMATCH + ((nint)ML_MASK - 1) + (bytesLeftForMl * 255);
            if (matchLength > maxMlSize)
            {
                matchLength = (int)maxMlSize;
            }

            if ((ByteOffset(ref op, ref oend) - llTotalCost - 2 - 1 + matchLength) >= MFLIMIT)
            {
                encodedLength = matchLength;
                return EncodeSequence(ref ip, ref anchor, ref op, matchLength, offset, OutputLimit.NotLimited, ref oend, 0);
            }
        }

        return 0;
    }

    // ---------------------------------------------------------------- lz4mid (level 2)

    /// <summary>
    /// lz4mid strategy (level 2), matching through the 4-byte and 8-byte hash tables of the state. The match start
    /// table entries use the current position.
    /// </summary>
    private static int MidCompress(ref Ctx ctx, ref byte prefixPtr, ref byte src, ref byte dst, int srcSize, int maxOutputSize,
        OutputLimit limit, out int consumed)
    {
        uint* hash4Table = ctx.HashTable;
        uint* hash8Table = hash4Table + MID_HASHTABLESIZE;
        ref byte ip = ref src;
        ref byte anchor = ref ip;
        ref byte iend = ref Add(ref src, srcSize);
        ref byte matchlimit = ref src;   // set after the size check
        nint mflimit = 0;                // position of iend - MFLIMIT (a skip can jump beyond the input)
        ref byte op = ref dst;
        ref byte oend = ref Add(ref dst, maxOutputSize);
        // fillOutput : keep room for the final run of literals (LZ4 format restriction)
        nint oendAdjust = (limit == OutputLimit.FillOutput) ? LASTLITERALS : 0;

        uint prefixIdx = ctx.DictLimit;
        uint ilimitIdx;
        nint written;
        consumed = 0;

        if (srcSize < LZ4_minLength)
        {
            goto _lz4mid_last_literals;
        }

        mflimit = srcSize - MFLIMIT;
        matchlimit = ref Subtract(ref iend, LASTLITERALS);
        ilimitIdx = (uint)(ByteOffset(ref prefixPtr, ref src) + srcSize - MID_HASHSIZE) + prefixIdx;

        // main loop
        while (ByteOffset(ref src, ref ip) <= mflimit)
        {
            uint ipIndex = (uint)ByteOffset(ref prefixPtr, ref ip) + prefixIdx;
            uint matchLength;
            uint matchDistance;
            // search long match
            {
                uint h8 = MidHash8Ptr(ref ip);
                uint pos8 = hash8Table[h8];
                hash8Table[h8] = ipIndex;
                if (((ipIndex - pos8) <= LZ4_DISTANCE_MAX) && (pos8 >= prefixIdx))
                {
                    matchLength = Count(ref ip, ref Add(ref prefixPtr, pos8 - prefixIdx), ref matchlimit);
                    if (matchLength >= MINMATCH)
                    {
                        matchDistance = ipIndex - pos8;
                        goto _lz4mid_encode_sequence;
                    }
                }
            }
            // search short match
            {
                uint h4 = MidHash4Ptr(ref ip);
                uint pos4 = hash4Table[h4];
                hash4Table[h4] = ipIndex;
                if (((ipIndex - pos4) <= LZ4_DISTANCE_MAX) && (pos4 >= prefixIdx))
                {
                    matchLength = Count(ref ip, ref Add(ref prefixPtr, pos4 - prefixIdx), ref matchlimit);
                    if (matchLength >= MINMATCH)
                    {
                        // short match found : just check ip+1 for a longer one
                        uint h8 = MidHash8Ptr(ref Add(ref ip, 1));
                        uint pos8 = hash8Table[h8];
                        uint m2Distance = ipIndex + 1 - pos8;
                        matchDistance = ipIndex - pos4;
                        if ((m2Distance <= LZ4_DISTANCE_MAX) && (pos8 >= prefixIdx)
                            && (ByteOffset(ref src, ref ip) < mflimit))
                        {
                            uint ml2 = Count(ref Add(ref ip, 1), ref Add(ref prefixPtr, pos8 - prefixIdx), ref matchlimit);
                            if (ml2 > matchLength)
                            {
                                hash8Table[h8] = ipIndex + 1;
                                ip = ref Add(ref ip, 1);
                                matchLength = ml2;
                                matchDistance = m2Distance;
                            }
                        }

                        goto _lz4mid_encode_sequence;
                    }
                }
            }
            // no match found : skip faster over incompressible data (the loop ends if ip goes beyond mflimit)
            {
                nint step = 1 + (ByteOffset(ref anchor, ref ip) >> 9);
                if (ByteOffset(ref src, ref ip) + step > mflimit)
                {
                    break;
                }

                ip = ref Add(ref ip, step);
            }
            continue;

        _lz4mid_encode_sequence:
            // catch back
            while ((IsAddressGreaterThan(ref ip, ref anchor) & ((uint)ByteOffset(ref prefixPtr, ref ip) > matchDistance))
                   && (Subtract(ref ip, 1) == Subtract(ref ip, (nint)matchDistance + 1)))
            {
                ip = ref Subtract(ref ip, 1);
                matchLength++;
            }

            // fill table with beginning of match : the entries are indexed with the loop-top index, which ip may have
            // left behind (longer match at ip + 1, catch back)
            {
                hash8Table[MidHash8Ptr(ref Add(ref ip, 1))] = ipIndex + 1;
                hash8Table[MidHash8Ptr(ref Add(ref ip, 2))] = ipIndex + 2;
                hash4Table[MidHash4Ptr(ref Add(ref ip, 1))] = ipIndex + 1;
            }

            // encode
            written = EncodeSequence(ref ip, ref anchor, ref op, (int)matchLength, (int)matchDistance, limit, ref oend, oendAdjust);
            if (written == Overflow)
            {
                if (limit != OutputLimit.FillOutput)
                {
                    return 0;   // compression failed
                }

                // the rest of input is left to the next block : the session ends with this sequence
                nint fillWritten = EncodeLastSequenceFillOutput(ref ip, ref anchor, ref op, (int)matchLength, (int)matchDistance,
                    ref oend, oendAdjust, out int fillLength);
                if (fillLength > 0)   // nothing encoded : ip, op and anchor are unchanged
                {
                    op = ref Add(ref op, fillWritten);
                    ip = ref Add(ref ip, fillLength);
                    anchor = ref ip;
                }

                break;
            }

            op = ref Add(ref op, written);
            ip = ref Add(ref ip, (int)matchLength);
            anchor = ref ip;

            // fill table with end of match
            {
                uint endMatchIdx = (uint)ByteOffset(ref prefixPtr, ref ip) + prefixIdx;
                uint pos_m2 = endMatchIdx - 2;
                if (pos_m2 < ilimitIdx)
                {
                    if (ByteOffset(ref prefixPtr, ref ip) > 5)
                    {
                        hash8Table[MidHash8Ptr(ref Subtract(ref ip, 5))] = endMatchIdx - 5;
                    }
                    hash8Table[MidHash8Ptr(ref Subtract(ref ip, 3))] = endMatchIdx - 3;
                    hash8Table[MidHash8Ptr(ref Subtract(ref ip, 2))] = endMatchIdx - 2;
                    hash4Table[MidHash4Ptr(ref Subtract(ref ip, 2))] = endMatchIdx - 2;
                    hash4Table[MidHash4Ptr(ref Subtract(ref ip, 1))] = endMatchIdx - 1;
                }
            }
        }

    _lz4mid_last_literals:
        written = EncodeLastLiterals(ref anchor, ref op, ref iend, limit, ref oend, out nint lastRun);
        if (written == Overflow)
        {
            return 0;   // not enough space in dst
        }

        ip = ref Add(ref anchor, lastRun);
        consumed = (int)ByteOffset(ref src, ref ip);
        return (int)(ByteOffset(ref dst, ref op) + written);
    }

    // ---------------------------------------------------------------- HC search

    /// <summary>LZ4HC_Insert() : update chains up to ip (excluded).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Insert(ref Ctx hc4, ref byte prefixPtr, ref byte ip)
    {
        ushort* chainTable = hc4.ChainTable;
        uint* hashTable = hc4.HashTable;
        uint prefixIdx = hc4.DictLimit;
        uint target = (uint)ByteOffset(ref prefixPtr, ref ip) + prefixIdx;
        uint idx = hc4.NextToUpdate;

        while (idx < target)
        {
            uint h = HashPtr(ref Add(ref prefixPtr, idx - prefixIdx));
            uint delta = idx - hashTable[h];
            if (delta > LZ4_DISTANCE_MAX)
            {
                delta = LZ4_DISTANCE_MAX;
            }

            chainTable[(ushort)idx] = (ushort)delta;
            hashTable[h] = idx;
            idx++;
        }

        hc4.NextToUpdate = target;
    }

    /// <summary>LZ4HC_countBack() : negative value, nb of common bytes before ip/match.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CountBack(ref byte ip, ref byte match, ref byte iMin, ref byte mMin)
    {
        int back = 0;
        int min = (int)Math.Max(ByteOffset(ref ip, ref iMin), ByteOffset(ref match, ref mMin));
        while ((back - min) > 3)
        {
            uint v = ReadUnaligned<uint>(ref Add(ref ip, back - 4)) ^ ReadUnaligned<uint>(ref Add(ref match, back - 4));
            if (v != 0)
            {
                return back - (int)((uint)BitOperations.LeadingZeroCount(v) >> 3);
            }
            back -= 4;
        }
        // check remainder if any
        while ((back > min) && (Add(ref ip, back - 1) == Add(ref match, back - 1)))
        {
            back--;
        }

        return back;
    }

    /// <summary>LZ4HC_countPattern() : pattern32 must be a sample of repetitive pattern of length 1, 2 or 4.</summary>
    private static uint CountPattern(ref byte ip, ref byte iEnd, uint pattern32)
    {
        nint pos = 0;
        nint end = ByteOffset(ref ip, ref iEnd);
        ulong pattern = pattern32 + ((ulong)pattern32 << 32);

        while (pos < end - 7)
        {
            ulong diff = ReadUnaligned<ulong>(ref Add(ref ip, pos)) ^ pattern;
            if (diff == 0)
            {
                pos += 8;
                continue;
            }
            return (uint)(pos + (nint)((uint)BitOperations.TrailingZeroCount(diff) >> 3));
        }

        ulong patternByte = pattern;
        while ((pos < end) && (Add(ref ip, pos) == (byte)patternByte))
        {
            pos++;
            patternByte >>= 8;
        }
        return (uint)pos;
    }

    /// <summary>LZ4HC_reverseCountPattern()</summary>
    private static uint ReverseCountPattern(ref byte ip, ref byte iLow, uint pattern)
    {
        nint back = 0;
        nint avail = ByteOffset(ref iLow, ref ip);

        while (avail - back >= 4)
        {
            if (ReadUnaligned<uint>(ref Subtract(ref ip, back + 4)) != pattern)
            {
                break;
            }

            back += 4;
        }
        {
            int byteIdx = 3;   // bytes of pattern, in memory order (little endian), compared backwards
            while (avail - back > 0)
            {
                if (Subtract(ref ip, back + 1) != (byte)(pattern >> (8 * byteIdx)))
                {
                    break;
                }

                back++;
                byteIdx--;
            }
        }
        return (uint)back;
    }

    /// <summary>LZ4HC_protectDictEnd() : true if the match index is not within the last 3 bytes of the dictionary.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ProtectDictEnd(uint dictLimit, uint matchIndex) => (uint)((dictLimit - 1) - matchIndex) >= 3;

    /// <summary>LZ4HC_sparsestChain()</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SparsestChain(ushort* chainTable, uint matchIndex, int longest, ref uint matchChainPos)
    {
        const int kTrigger = 4;
        uint distanceToNextMatch = 1;
        int end = longest - MINMATCH + 1;
        int step = 1;
        int accel = 1 << kTrigger;
        for (int pos = 0; pos < end; pos += step)
        {
            uint candidateDist = chainTable[(ushort)(matchIndex + (uint)pos)];
            step = accel++ >> kTrigger;
            if (candidateDist > distanceToNextMatch)
            {
                distanceToNextMatch = candidateDist;
                matchChainPos = (uint)pos;
                accel = 1 << kTrigger;
            }
        }
        return distanceToNextMatch;
    }

    /// <summary>LZ4HC_patternSegment() : prefix only (no extDict in single-shot mode).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PatternSegment(ref Ctx hc4, ref byte prefixPtr, uint candidateIdx, uint pattern, ref byte iHighLimit,
        uint lowestMatchIndex, out nuint forward, out nuint back)
    {
        uint prefixIdx = hc4.DictLimit;
        ref byte matchPtr = ref Add(ref prefixPtr, candidateIdx - prefixIdx);
        if (ReadUnaligned<uint>(ref matchPtr) != pattern)
        {
            forward = 0;
            back = 0;
            return false;
        }

        forward = CountPattern(ref Add(ref matchPtr, sizeof(uint)), ref iHighLimit, pattern) + sizeof(uint);
        back = ReverseCountPattern(ref matchPtr, ref prefixPtr, pattern);
        // don't go below lowestMatchIndex
        back = candidateIdx - Math.Max(candidateIdx - (uint)back, lowestMatchIndex);
        return true;
    }

    private enum Repeat
    {
        Untested, Not, Confirmed
    }

    // compile-time switches of the search : generic value-type parameters are specialized by the JIT, so that each
    // instantiation keeps only its own branches, as the C version relies on inlining with constant arguments for.
    internal interface IFlag
    {
        static abstract bool Value { get; }
    }
    internal struct On : IFlag
    {
        public static bool Value => true;
    }
    internal struct Off : IFlag
    {
        public static bool Value => false;
    }

    /// <summary>State a repeated pattern updates, out of the search loop (<see cref="AnalyzePattern"/>).</summary>
    private struct PatternState
    {
        public uint MatchIndex;
        public int Longest;
        public int Offset;
        public Repeat Repeat;
        public nuint SrcPatternLength;
    }

    private const int PatternFollowChain = 0;   // not a usable pattern : follow the chain as usual
    private const int PatternContinue = 1;      // the search goes on at state.MatchIndex
    private const int PatternStop = 2;          // the search ends

    /// <summary>
    /// The pattern analysis of LZ4HC_InsertAndGetWiderMatch() : the candidate is one position past another of the same hash,
    /// maybe a repeated pattern, which the chain would walk a position at a time. Rare : a method of its own, so that the
    /// search loop keeps its values in registers ; the state it updates goes through <paramref name="state"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AnalyzePattern(ref Ctx hc4, ref byte prefixPtr, ref byte ip, ref byte iHighLimit, uint pattern,
        uint lowestMatchIndex, uint ipIndex, int lookBackLength, ref PatternState state)
    {
        uint prefixIdx = hc4.DictLimit;
        uint matchCandidateIdx = state.MatchIndex - 1;
        // may be a repeated pattern
        if (state.Repeat == Repeat.Untested)
        {
            if ((((pattern & 0xFFFF) == (pattern >> 16)) & ((pattern & 0xFF) == (pattern >> 24))))
            {
                state.Repeat = Repeat.Confirmed;
                state.SrcPatternLength = CountPattern(ref Add(ref ip, sizeof(uint)), ref iHighLimit, pattern) + sizeof(uint);
            }
            else
            {
                state.Repeat = Repeat.Not;
            }
        }

        if (!((state.Repeat == Repeat.Confirmed) && (matchCandidateIdx >= lowestMatchIndex)
            && ProtectDictEnd(prefixIdx, matchCandidateIdx)
            && PatternSegment(ref hc4, ref prefixPtr, matchCandidateIdx, pattern, ref iHighLimit, lowestMatchIndex,
                              out nuint forwardPatternLength, out nuint backLength)))
        {
            return PatternFollowChain;
        }

        nuint srcPatternLength = state.SrcPatternLength;
        nuint currentSegmentLength = backLength + forwardPatternLength;
        bool fullPatternFits = (currentSegmentLength >= srcPatternLength)
                               && (forwardPatternLength <= srcPatternLength);
        uint newMatchIndex = fullPatternFits
            ? matchCandidateIdx + (uint)forwardPatternLength - (uint)srcPatternLength
            : matchCandidateIdx - (uint)backLength;
        if (!ProtectDictEnd(prefixIdx, newMatchIndex))
        {
            state.MatchIndex = prefixIdx;
            return PatternContinue;
        }

        uint matchIndex = newMatchIndex;
        if (!fullPatternFits && lookBackLength == 0)
        {
            // no back possible : the match length is known
            nuint maxML = Math.Min(currentSegmentLength, srcPatternLength);
            if ((nuint)state.Longest < maxML)
            {
                if ((ulong)ipIndex - matchIndex > LZ4_DISTANCE_MAX)
                {
                    return PatternStop;
                }

                state.Longest = (int)maxML;
                state.Offset = (int)(ipIndex - matchIndex);
            }

            uint distToNextPattern = hc4.ChainTable[(ushort)matchIndex];
            if (distToNextPattern > matchIndex)
            {
                return PatternStop;   // avoid overflow
            }

            matchIndex -= distToNextPattern;
        }

        state.MatchIndex = matchIndex;
        return PatternContinue;
    }

    /// <summary>LZ4HC_InsertAndGetWiderMatch() : noDictCtx.</summary>
    /// <remarks>
    /// The search loop keeps the 2 bytes a candidate must match to be longer (at longest - 1) and their position relative to
    /// the candidate, refreshed when <c>longest</c> grows, and leaves the pattern analysis to <see cref="AnalyzePattern"/>.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Match InsertAndGetWiderMatch<TPattern, TSwap, TFavor>(ref Ctx hc4, ref byte prefixPtr, ref byte ip, ref byte iLowLimit,
        ref byte iHighLimit, int longest, int maxNbAttempts)
        where TPattern : struct, IFlag
        where TSwap : struct, IFlag
        where TFavor : struct, IFlag
    {
        ushort* chainTable = hc4.ChainTable;
        uint* hashTable = hc4.HashTable;
        uint prefixIdx = hc4.DictLimit;
        uint ipIndex = (uint)ByteOffset(ref prefixPtr, ref ip) + prefixIdx;
        bool withinStartDistance = hc4.LowLimit + (LZ4_DISTANCE_MAX + 1) > ipIndex;
        uint lowestMatchIndex = withinStartDistance ? hc4.LowLimit : ipIndex - LZ4_DISTANCE_MAX;
        int lookBackLength = (int)ByteOffset(ref iLowLimit, ref ip);
        int maxLength = (int)ByteOffset(ref iLowLimit, ref iHighLimit);   // no match can be longer
        int nbAttempts = maxNbAttempts;
        uint matchChainPos = 0;
        uint pattern = ReadUnaligned<uint>(ref ip);
        uint matchIndex;
        int offset = 0, sBack = 0;

        // repeat and srcPatternLength are used only by the pattern analysis : kept in its state (memory), not in registers
        PatternState state;
        state.MatchIndex = 0;
        state.Longest = 0;
        state.Offset = 0;
        state.Repeat = Repeat.Untested;
        state.SrcPatternLength = 0;

        // LZ4_read16(iLowLimit + longest - 1) == LZ4_read16(matchPtr - lookBackLength + longest - 1) : the needle, and its
        // position from the candidate, change only with longest
        ushort needle = ReadUnaligned<ushort>(ref Add(ref iLowLimit, longest - 1));
        nint needleOffset = longest - 1 - lookBackLength;

        // First Match
        Insert(ref hc4, ref prefixPtr, ref ip);
        matchIndex = hashTable[HashPtr(ref ip)];

        // longest < maxLength is tested where longest grows, not on every candidate : once longest reaches maxLength, the rest
        // of the iteration can't change the match found (the pattern analysis only lengthens a match without look back, which
        // then can't be longer than maxLength), so leaving right away gives the same result.
        if (longest >= maxLength)
        {
            nbAttempts = 0;
        }

        while ((matchIndex >= lowestMatchIndex) && (nbAttempts > 0))
        {
            int matchLength = 0;
            nbAttempts--;
            if (TFavor.Value && (ipIndex - matchIndex < 8))
            {
                // favorDecSpeed intentionally skips matches with offset < 8
            }
            else
            {
                // within current Prefix (matchIndex >= lowestMatchIndex >= prefixIdx : no extDict)
                ref byte matchPtr = ref Add(ref prefixPtr, (nint)(matchIndex - prefixIdx));
                if (ReadUnaligned<ushort>(ref Add(ref matchPtr, needleOffset)) == needle
                    && ReadUnaligned<uint>(ref matchPtr) == pattern)
                {
                    int back = lookBackLength != 0 ? CountBack(ref ip, ref matchPtr, ref iLowLimit, ref prefixPtr) : 0;
                    matchLength = MINMATCH + (int)Count(ref Add(ref ip, MINMATCH), ref Add(ref matchPtr, MINMATCH), ref iHighLimit);
                    matchLength -= back;
                    if (matchLength > longest)
                    {
                        longest = matchLength;
                        offset = (int)(ipIndex - matchIndex);
                        sBack = back;
                        if (longest >= maxLength)
                        {
                            break;
                        }

                        needle = ReadUnaligned<ushort>(ref Add(ref iLowLimit, longest - 1));
                        needleOffset = longest - 1 - lookBackLength;
                    }
                }
            }

            if (TSwap.Value && matchLength == longest && matchIndex + (uint)longest <= ipIndex)
            {
                // better match => select a better chain
                uint distanceToNextMatch = SparsestChain(chainTable, matchIndex, longest, ref matchChainPos);
                if (distanceToNextMatch > 1)
                {
                    if (distanceToNextMatch > matchIndex)
                    {
                        break;   // avoid overflow
                    }

                    matchIndex -= distanceToNextMatch;
                    continue;
                }
            }

            uint distNextMatch = chainTable[(ushort)matchIndex];
            if (TPattern.Value && distNextMatch == 1 && matchChainPos == 0 && state.Repeat != Repeat.Not)
            {
                state.MatchIndex = matchIndex;
                state.Longest = longest;
                state.Offset = offset;
                int next = AnalyzePattern(ref hc4, ref prefixPtr, ref ip, ref iHighLimit, pattern, lowestMatchIndex, ipIndex,
                    lookBackLength, ref state);
                if (next == PatternStop)
                {
                    longest = state.Longest;   // a pattern may have lengthened the match before the search stopped
                    offset = state.Offset;
                    break;
                }

                if (next == PatternContinue)
                {
                    matchIndex = state.MatchIndex;
                    if (state.Longest != longest)
                    {
                        longest = state.Longest;
                        offset = state.Offset;
                        if (longest >= maxLength)
                        {
                            break;
                        }

                        needle = ReadUnaligned<ushort>(ref Add(ref iLowLimit, longest - 1));
                        needleOffset = longest - 1 - lookBackLength;
                    }

                    continue;
                }

                // not a usable pattern : follow the chain, whose entry is 1 here (matchChainPos is 0), so that the entry need
                // not be kept across the call
                matchIndex -= 1;
                continue;
            }

            // follow current chain (without chain swap, matchChainPos stays 0 : the entry just read)
            matchIndex -= TSwap.Value ? chainTable[(ushort)(matchIndex + matchChainPos)] : distNextMatch;
        }

        Match md;
        md.Len = longest;
        md.Off = offset;
        md.Back = sBack;
        return md;
    }

    // ---------------------------------------------------------------- hash chain (levels 3-9)

    private static int CompressHashChain(ref Ctx ctx, ref byte prefixPtr, ref byte src, ref byte dst, int inputSize, int maxOutputSize,
        int maxNbAttempts, OutputLimit limit, out int consumed) =>
        maxNbAttempts > 128   // levels 9+ : pattern analysis
            ? CompressHashChain<On>(ref ctx, ref prefixPtr, ref src, ref dst, inputSize, maxOutputSize, maxNbAttempts, limit, out consumed)
            : CompressHashChain<Off>(ref ctx, ref prefixPtr, ref src, ref dst, inputSize, maxOutputSize, maxNbAttempts, limit, out consumed);

    private static int CompressHashChain<TPattern>(ref Ctx ctx, ref byte prefixPtr, ref byte src, ref byte dst, int inputSize, int maxOutputSize,
        int maxNbAttempts, OutputLimit limit, out int consumed)
        where TPattern : struct, IFlag
    {

        ref byte ip = ref src;
        ref byte anchor = ref ip;
        ref byte iend = ref Add(ref src, inputSize);
        ref byte mflimit = ref src;      // set after the size check : would precede a small input
        ref byte matchlimit = ref src;

        ref byte op = ref dst;
        ref byte oend = ref Add(ref dst, maxOutputSize);
        // fillOutput : keep room for the final run of literals (LZ4 format restriction)
        nint oendAdjust = (limit == OutputLimit.FillOutput) ? LASTLITERALS : 0;

        ref byte start0 = ref src;
        ref byte start2 = ref src;
        ref byte start3 = ref src;
        Match m0 = default, m1, m2, m3;
        Match nomatch = default;
        nint written;
        consumed = 0;

        if (inputSize < LZ4_minLength)
        {
            goto _last_literals;
        }

        mflimit = ref Subtract(ref iend, MFLIMIT);
        matchlimit = ref Subtract(ref iend, LASTLITERALS);

        // Main Loop
        while (!IsAddressGreaterThan(ref ip, ref mflimit))
        {
            m1 = InsertAndGetWiderMatch<TPattern, Off, Off>(ref ctx, ref prefixPtr, ref ip, ref ip, ref matchlimit, MINMATCH - 1, maxNbAttempts);
            if (m1.Len < MINMATCH)
            {
                ip = ref Add(ref ip, 1);
                continue;
            }

            // saved, in case we would skip too much
            start0 = ref ip;
            m0 = m1;

        _Search2:
            // m1 (at ip) is the next match to encode, m0 (at start0 <= ip) its fallback.
            if (m1.Len <= ByteOffset(ref ip, ref mflimit))   // ip + m1.len <= mflimit
            {
                start2 = ref Add(ref ip, m1.Len - 2);
                m2 = InsertAndGetWiderMatch<TPattern, Off, Off>(ref ctx, ref prefixPtr, ref start2, ref ip, ref matchlimit, m1.Len,
                                                                maxNbAttempts);
                start2 = ref Add(ref start2, m2.Back);
            }
            else
            {
                m2 = nomatch;
            }

            if (m2.Len <= m1.Len)
            {
                // No better match => encode m1 immediately
                written = EncodeSequence(ref ip, ref anchor, ref op, m1.Len, m1.Off, limit, ref oend, oendAdjust);
                if (written == Overflow)
                {
                    goto _dest_overflow;
                }

                op = ref Add(ref op, written);
                ip = ref Add(ref ip, m1.Len);
                anchor = ref ip;
                continue;
            }

            if (IsAddressLessThan(ref start0, ref ip) && (ByteOffset(ref ip, ref start2) < m0.Len))   // start2 < ip + m0.len
            {
                // m1 was skipped at least once, and m2 starts early enough : restore m0
                ip = ref start0;
                m1 = m0;
            }

            if (ByteOffset(ref ip, ref start2) < 3)
            {
                // m1 too short before m2 : removed
                ip = ref start2;
                m1 = m2;
                goto _Search2;
            }

            // m2 (at start2) is the candidate after m1.
            while (true)
            {
                // m1 will be cut where m2 starts, but keeps up to OPTIMAL_ML bytes
                if (ByteOffset(ref ip, ref start2) < OPTIMAL_ML)
                {
                    int gap = (int)ByteOffset(ref ip, ref start2);
                    int newML = Math.Min(m1.Len, OPTIMAL_ML);
                    if (newML > gap + m2.Len - MINMATCH)
                    {
                        newML = gap + m2.Len - MINMATCH;
                    }

                    if (newML > gap)
                    {
                        // shift m2
                        start2 = ref Add(ref start2, newML - gap);
                        m2.Len -= newML - gap;
                    }
                }

                if (m2.Len <= ByteOffset(ref start2, ref mflimit))   // start2 + m2.len <= mflimit
                {
                    start3 = ref Add(ref start2, m2.Len - 3);
                    m3 = InsertAndGetWiderMatch<TPattern, Off, Off>(ref ctx, ref prefixPtr, ref start3, ref start2, ref matchlimit, m2.Len,
                                                                    maxNbAttempts);
                    start3 = ref Add(ref start3, m3.Back);
                }
                else
                {
                    m3 = nomatch;
                }

                if ((m3.Len > m2.Len) && (ByteOffset(ref ip, ref start3) < m1.Len + 3))   // start3 < ip + m1.len + 3
                {
                    // not enough room for m2 between m1 and m3
                    if (ByteOffset(ref ip, ref start3) >= m1.Len)   // start3 >= ip + m1.len
                    {
                        // m3 starts after m1 : encode m1, then m3 becomes m1, and m2 becomes the fallback m0
                        if (ByteOffset(ref ip, ref start2) < m1.Len)   // start2 < ip + m1.len
                        {
                            int correction = m1.Len - (int)ByteOffset(ref ip, ref start2);
                            start2 = ref Add(ref start2, correction);
                            m2.Len -= correction;
                            if (m2.Len < MINMATCH)
                            {
                                start2 = ref start3;
                                m2 = m3;
                            }
                        }

                        written = EncodeSequence(ref ip, ref anchor, ref op, m1.Len, m1.Off, limit, ref oend, oendAdjust);
                        if (written == Overflow)
                        {
                            goto _dest_overflow;
                        }

                        op = ref Add(ref op, written);
                        ip = ref Add(ref ip, m1.Len);
                        anchor = ref ip;
                        ip = ref start3;
                        m1 = m3;

                        start0 = ref start2;
                        m0 = m2;
                        goto _Search2;
                    }

                    // m3 starts within m1 : m3 replaces m2
                    start2 = ref start3;
                    m2 = m3;
                    continue;
                }

                // encode m1, cut where m2 starts
                if (ByteOffset(ref ip, ref start2) < m1.Len)
                {
                    m1.Len = (int)ByteOffset(ref ip, ref start2);
                }

                written = EncodeSequence(ref ip, ref anchor, ref op, m1.Len, m1.Off, limit, ref oend, oendAdjust);
                if (written == Overflow)
                {
                    goto _dest_overflow;
                }

                op = ref Add(ref op, written);
                ip = ref Add(ref ip, m1.Len);
                anchor = ref ip;

                // m2 becomes m1
                ip = ref start2;
                m1 = m2;

                if (m3.Len <= m1.Len)
                {
                    // No better match => encode m1 (former m2)
                    written = EncodeSequence(ref ip, ref anchor, ref op, m1.Len, m1.Off, limit, ref oend, oendAdjust);
                    if (written == Overflow)
                    {
                        goto _dest_overflow;
                    }

                    op = ref Add(ref op, written);
                    ip = ref Add(ref ip, m1.Len);
                    anchor = ref ip;
                    break;
                }

                // m3 becomes m2
                start2 = ref start3;
                m2 = m3;
            }
        }

    _last_literals:
        written = EncodeLastLiterals(ref anchor, ref op, ref iend, limit, ref oend, out nint lastRun);
        if (written == Overflow)
        {
            return 0;
        }

        ip = ref Add(ref anchor, lastRun);
        consumed = (int)ByteOffset(ref src, ref ip);
        return (int)(ByteOffset(ref dst, ref op) + written);

    _dest_overflow:
        if (limit != OutputLimit.FillOutput)
        {
            return 0;   // compression failed
        }

        {
            nint fillWritten = EncodeLastSequenceFillOutput(ref ip, ref anchor, ref op, m1.Len, m1.Off, ref oend, oendAdjust, out int fillLength);
            if (fillLength > 0)   // nothing encoded : ip, op and anchor are unchanged
            {
                op = ref Add(ref op, fillWritten);
                ip = ref Add(ref ip, fillLength);
                anchor = ref ip;
            }
        }
        goto _last_literals;
    }

    // ---------------------------------------------------------------- optimal parser (levels 10-12)

    /// <summary>LZ4HC_literalsPrice() : price in bytes of a run of <paramref name="litlen"/> literals.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LiteralsPrice(int litlen)
    {
        int price = litlen;
        if (litlen >= (int)RUN_MASK)
        {
            price += 1 + ((litlen - (int)RUN_MASK) / 255);
        }

        return price;
    }

    /// <summary>LZ4HC_sequencePrice() : price in bytes of a sequence of <paramref name="litlen"/> literals and a match
    /// of <paramref name="mlen"/> bytes (requires <paramref name="mlen"/> &gt;= MINMATCH).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SequencePrice(int litlen, int mlen)
    {
        int price = 1 + 2;   // token + 16-bit offset
        price += LiteralsPrice(litlen);
        if (mlen >= (int)(ML_MASK + MINMATCH))
        {
            price += 1 + ((mlen - (int)(ML_MASK + MINMATCH)) / 255);
        }

        return price;
    }

    /// <summary>
    /// LZ4HC_FindLongerMatch() : the longest match at ip, searched for matches longer than <paramref name="minLen"/>
    /// only (none when the result has length zero). iLowLimit is ip, so no match can start before it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Match FindLongerMatch(ref Ctx ctx, ref byte prefixPtr, ref byte ip, ref byte iHighLimit, int minLen, int nbSearches,
        bool favorDecSpeed)
    {
        Match md = favorDecSpeed
            ? InsertAndGetWiderMatch<On, On, On>(ref ctx, ref prefixPtr, ref ip, ref ip, ref iHighLimit, minLen, nbSearches)
            : InsertAndGetWiderMatch<On, On, Off>(ref ctx, ref prefixPtr, ref ip, ref ip, ref iHighLimit, minLen, nbSearches);
        if (md.Len <= minLen)
        {
            return default;
        }

        if (favorDecSpeed)
        {
            if ((md.Len > 18) & (md.Len <= 36))
            {
                md.Len = 18;   // favor dec.speed (shortcut)
            }
        }

        return md;
    }

    /// <summary>Sets the optimal cell of a position reached by extending the current literal run.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetLiteral(Optimal* opt, int pos, int litlen, int price)
    {
        opt[pos].Mlen = 1;   // literal
        opt[pos].Off = 0;
        opt[pos].Litlen = litlen;
        opt[pos].Price = price;
    }

    /// <summary>Sets the optimal cell of a position reached by a match of <paramref name="mlen"/> bytes, preceded by
    /// the run of <paramref name="litlen"/> literals of its sequence (the length is kept for the literal extension of
    /// the next positions, as the native cell does).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetMatch(Optimal* opt, int pos, int mlen, int off, int litlen, int price)
    {
        opt[pos].Mlen = mlen;
        opt[pos].Off = off;
        opt[pos].Litlen = litlen;
        opt[pos].Price = price;
    }

    /// <summary>
    /// LZ4HC_compress_optimal() : levels 10 to 12, the optimal parser. Prices the cheapest path of sequences over a
    /// window of at most <c>LZ4_OPT_NUM</c> positions, then encodes it. Prices are counted in bytes, plus one extra
    /// byte per 255 literals or match bytes beyond the token fields (LZ4HC_literalsPrice / LZ4HC_sequencePrice).
    /// </summary>
    /// <param name="targetLength">Native <c>sufficient_len</c> : a match longer than it is encoded immediately.</param>
    /// <param name="fullUpdate">Native <c>fullUpdate</c>, set from <c>cLevel &gt;= LZ4HC_CLEVEL_MAX</c> (level 12) :
    /// search every position of the window, even when the next position costs no more; otherwise only matches reaching
    /// beyond the furthest position are worth a search.</param>
    private static int CompressOptimal(ref Ctx ctx, ref byte prefixPtr, ref byte source, ref byte dst, int inputSize, int dstCapacity,
        int nbSearches, int targetLength, bool fullUpdate, OutputLimit limit, bool favorDecSpeed, out int consumed)
    {
        Optimal* opt = ctx.Opt;
        ref byte ip = ref source;
        ref byte anchor = ref ip;
        ref byte iend = ref Add(ref source, inputSize);
        ref byte mflimit = ref source;      // set after the size check
        ref byte matchlimit = ref source;
        ref byte op = ref dst;
        ref byte oend = ref Add(ref dst, dstCapacity);
        // fillOutput : keep room for the final run of literals (LZ4 format restriction)
        nint oendAdjust = (limit == OutputLimit.FillOutput) ? LASTLITERALS : 0;
        int sufficientLen = Math.Min(targetLength, LZ4_OPT_NUM - 1);
        int fds = favorDecSpeed ? 1 : 0;
        nint written;
        int overflowLen = MINMATCH;   // overflow : last sequence
        int overflowOff = 0;
        consumed = 0;

        if (inputSize < LZ4_minLength)
        {
            goto _last_literals;
        }

        mflimit = ref Subtract(ref iend, MFLIMIT);
        matchlimit = ref Subtract(ref iend, LASTLITERALS);

        // Main Loop
        while (!IsAddressGreaterThan(ref ip, ref mflimit))
        {
            int llen = (int)ByteOffset(ref anchor, ref ip);
            int cur, lastPos;
            int lastSeqPos;   // position of the last sequence to encode
            Match lastSeq = default;

            Match firstMatch = FindLongerMatch(ref ctx, ref prefixPtr, ref ip, ref matchlimit, MINMATCH - 1, nbSearches, favorDecSpeed);
            if (firstMatch.Len == 0)
            {
                ip = ref Add(ref ip, 1);
                continue;
            }

            if (firstMatch.Len > sufficientLen)
            {
                // good enough solution : immediate encoding, the window is not priced
                written = EncodeSequence(ref ip, ref anchor, ref op, firstMatch.Len, firstMatch.Off, limit, ref oend, oendAdjust);
                if (written == Overflow)
                {
                    overflowLen = firstMatch.Len;
                    overflowOff = firstMatch.Off;
                    goto _dest_overflow;
                }

                op = ref Add(ref op, written);
                ip = ref Add(ref ip, firstMatch.Len);
                anchor = ref ip;
                continue;
            }

            // set prices for first positions (literals)
            for (int rPos = 0; rPos < MINMATCH; rPos++)
            {
                SetLiteral(opt, rPos, llen + rPos, LiteralsPrice(llen + rPos));
            }

            // set prices using initial match (necessarily shorter than sufficientLen < LZ4_OPT_NUM)
            for (int mlen = MINMATCH; mlen <= firstMatch.Len; mlen++)
            {
                SetMatch(opt, mlen, mlen, firstMatch.Off, llen, SequencePrice(llen, mlen));
            }

            lastPos = firstMatch.Len;

            // complete following positions with literals
            for (int addLit = 1; addLit <= TRAILING_LITERALS; addLit++)
            {
                SetLiteral(opt, lastPos + addLit, addLit, opt[lastPos].Price + LiteralsPrice(addLit));
            }

            // check further positions
            for (cur = 1; cur < lastPos; cur++)
            {
                Match newMatch;

                if (cur > ByteOffset(ref ip, ref mflimit))
                {
                    break;   // curPtr > mflimit
                }

                if (fullUpdate)
                {
                    // not useful to search here if the next position has the same (or a lower) cost
                    if ((opt[cur + 1].Price <= opt[cur].Price)
                        // in some cases the next position has the same cost, but the cost rises sharply after :
                        // a small match would still be beneficial
                        && (opt[cur + MINMATCH].Price < opt[cur].Price + 3 /* min sequence price */))
                    {
                        continue;
                    }

                    newMatch = FindLongerMatch(ref ctx, ref prefixPtr, ref Add(ref ip, cur), ref matchlimit, MINMATCH - 1, nbSearches,
                        favorDecSpeed);
                }
                else
                {
                    // not useful to search here if the next position has the same (or a lower) cost
                    if (opt[cur + 1].Price <= opt[cur].Price)
                    {
                        continue;
                    }

                    // only a match reaching beyond the furthest position is worth the search
                    newMatch = FindLongerMatch(ref ctx, ref prefixPtr, ref Add(ref ip, cur), ref matchlimit, lastPos - cur, nbSearches,
                        favorDecSpeed);
                }

                if (newMatch.Len == 0)
                {
                    continue;
                }

                if ((newMatch.Len > sufficientLen) || (newMatch.Len + cur >= LZ4_OPT_NUM))
                {
                    // immediate encoding : the sequence starts at cur and the window ends with it
                    lastPos = cur + 1;
                    lastSeqPos = cur;
                    lastSeq = newMatch;
                    goto encode;
                }

                // before the match : set the price of the positions reached with literals
                {
                    int baseLitlen = opt[cur].Litlen;
                    for (int litlen = 1; litlen < MINMATCH; litlen++)
                    {
                        int price = opt[cur].Price - LiteralsPrice(baseLitlen) + LiteralsPrice(baseLitlen + litlen);
                        int pos = cur + litlen;
                        if (price < opt[pos].Price)
                        {
                            SetLiteral(opt, pos, baseLitlen + litlen, price);
                        }
                    }
                }

                // set prices using the match at position cur
                {
                    int offset = newMatch.Off;
                    for (int ml = MINMATCH; ml <= newMatch.Len; ml++)
                    {
                        int pos = cur + ml;
                        int price;
                        int ll;
                        if (opt[cur].Mlen == 1)
                        {
                            ll = opt[cur].Litlen;
                            price = ((cur > ll) ? opt[cur - ll].Price : 0) + SequencePrice(ll, ml);
                        }
                        else
                        {
                            ll = 0;
                            price = opt[cur].Price + SequencePrice(0, ml);
                        }

                        // on equal price, favorDecSpeed keeps the existing solution
                        if ((pos > lastPos + TRAILING_LITERALS) || (price <= opt[pos].Price - fds))
                        {
                            if ((ml == newMatch.Len) && (lastPos < pos))
                            {
                                lastPos = pos;
                            }

                            SetMatch(opt, pos, ml, offset, ll, price);
                        }
                    }
                }

                // complete following positions with literals
                for (int addLit = 1; addLit <= TRAILING_LITERALS; addLit++)
                {
                    SetLiteral(opt, lastPos + addLit, addLit, opt[lastPos].Price + LiteralsPrice(addLit));
                }
            }

            lastSeq.Len = opt[lastPos].Mlen;
            lastSeq.Off = opt[lastPos].Off;
            lastSeqPos = lastPos - lastSeq.Len;

        encode: // lastSeqPos and lastSeq must be set
            // opt[pos] describes the step ending at pos : walk the path backward, moving every step to its start
            {
                int candidatePos = lastSeqPos;
                int selectedLen = lastSeq.Len;
                int selectedOff = lastSeq.Off;
                while (true)
                {
                    int nextLen = opt[candidatePos].Mlen;   // 1 means literal
                    int nextOff = opt[candidatePos].Off;
                    opt[candidatePos].Mlen = selectedLen;
                    opt[candidatePos].Off = selectedOff;
                    selectedLen = nextLen;
                    selectedOff = nextOff;
                    if (nextLen > candidatePos)
                    {
                        break;   // the last match was elected : the first match to encode
                    }

                    candidatePos -= nextLen;
                }
            }

            // encode all recorded sequences in order
            {
                int rPos = 0;   // relative position (to ip)
                while (rPos < lastPos)
                {
                    int ml = opt[rPos].Mlen;
                    int offset = opt[rPos].Off;
                    if (ml == 1)
                    {
                        ip = ref Add(ref ip, 1);
                        rPos++;
                        continue;   // literal ; several literals end up skipped one at a time
                    }

                    rPos += ml;
                    written = EncodeSequence(ref ip, ref anchor, ref op, ml, offset, limit, ref oend, oendAdjust);
                    if (written == Overflow)
                    {
                        overflowLen = ml;
                        overflowOff = offset;
                        goto _dest_overflow;
                    }

                    op = ref Add(ref op, written);
                    ip = ref Add(ref ip, ml);
                    anchor = ref ip;
                }
            }
        }

    _last_literals:
        written = EncodeLastLiterals(ref anchor, ref op, ref iend, limit, ref oend, out nint lastRun);
        if (written == Overflow)
        {
            return 0;
        }

        ip = ref Add(ref anchor, lastRun);
        consumed = (int)ByteOffset(ref source, ref ip);
        return (int)(ByteOffset(ref dst, ref op) + written);

    _dest_overflow:
        if (limit != OutputLimit.FillOutput)
        {
            return 0;   // compression failed
        }

        // the rest of the input is left to the next block : the session ends with this sequence
        {
            nint fillWritten = EncodeLastSequenceFillOutput(ref ip, ref anchor, ref op, overflowLen, overflowOff, ref oend,
                oendAdjust, out int fillLength);
            if (fillLength > 0)   // nothing encoded : ip, op and anchor are unchanged
            {
                op = ref Add(ref op, fillWritten);
                ip = ref Add(ref ip, fillLength);
                anchor = ref ip;
            }
        }

        goto _last_literals;
    }
}