using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static System.Runtime.CompilerServices.Unsafe;
using static UotanStudio.Compress.Processor.Lz4.Internal.Mem;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Single-shot fast LZ4 block compressor with a freshly initialized state: no dictionary, no dictionary issue,
/// and a byU16 hash table for inputs below 64 KB + 11 or a byU32 table for larger inputs on 64-bit targets.
/// Match selection probes the position <c>ip - 2</c> and then <c>ip</c>.
/// </summary>
internal static unsafe class LZ4Fast
{
    public const int LZ4_MEMORY_USAGE = 14;
    public const int LZ4_HASHLOG = LZ4_MEMORY_USAGE - 2;
    public const int LZ4_HASHTABLESIZE = 1 << LZ4_MEMORY_USAGE;        // bytes
    public const int LZ4_64Klimit = (64 * KB) + (MFLIMIT - 1);
    public const int LZ4_skipTrigger = 6;
    public const int ACCELERATION_DEFAULT = 1;
    public const int ACCELERATION_MAX = 65537;

    // compile-time directives : generic value-type parameters are specialized by the JIT,
    // so that branches on them are removed, like the C version relies on inlining for.
    internal interface ITableType
    {
    }
    internal struct ByU16 : ITableType
    {
    }
    internal struct ByU32 : ITableType
    {
    }

    internal interface IModeDirective
    {
    }
    internal struct NoDict : IModeDirective
    {
    }
    internal struct Prefix : IModeDirective
    {
    }

    internal interface IOutputDirective
    {
    }
    internal struct NotLimited : IOutputDirective
    {
    }
    internal struct LimitedOutput : IOutputDirective
    {
    }

    /// <summary>fillOutput : encode as much of the input as fits into maxOutputSize (LZ4_compress_destSize()).</summary>
    internal struct FillOutput : IOutputDirective
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashPosition<TTable>(ref byte p) where TTable : struct, ITableType
    {
        if (typeof(TTable) == typeof(ByU16))
        {
            // LZ4_hash4, hashLog = LZ4_HASHLOG+1
            return (ReadUnaligned<uint>(ref p) * 2654435761U) >> ((MINMATCH * 8) - (LZ4_HASHLOG + 1));
        }
        // LZ4_hash5 (64-bit, little endian)
        // ((sequence << 24) * prime5bytes) == sequence * (prime5bytes << 24) (mod 2^64) : one shift less, and the load
        // folds into the multiplication (as native compilers do)
        const ulong prime5bytesShifted = 889523592379UL << 24;
        return (uint)((ReadUnaligned<ulong>(ref p) * prime5bytesShifted) >> (64 - LZ4_HASHLOG));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetIndexOnHash<TTable>(uint h, void* table) where TTable : struct, ITableType
    {
        if (typeof(TTable) == typeof(ByU16))
        {
            return ((ushort*)table)[h];
        }

        return ((uint*)table)[h];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PutIndexOnHash<TTable>(uint idx, uint h, void* table) where TTable : struct, ITableType
    {
        if (typeof(TTable) == typeof(ByU16))
        {
            ((ushort*)table)[h] = (ushort)idx;
        }
        else
        {
            ((uint*)table)[h] = idx;
        }
    }

    public static int ClampAcceleration(int acceleration)
    {
        if (acceleration < 1)
        {
            return ACCELERATION_DEFAULT;
        }

        if (acceleration > ACCELERATION_MAX)
        {
            return ACCELERATION_MAX;
        }

        return acceleration;
    }

    /// <summary>LZ4_compress_fast() equivalent. dst must be valid for dstCapacity bytes.</summary>
    [SkipLocalsInit]
    public static int Compress(ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration)
    {
        acceleration = ClampAcceleration(acceleration);
        bool notLimited = dstCapacity >= LZ4Codec.CompressBound(srcSize);

        if ((uint)srcSize > (uint)LZ4Codec.MaxInputSize)
        {
            return 0;
        }

        if (!notLimited && dstCapacity <= 0)
        {
            return 0;
        }

        if (srcSize == 0)
        {
            dst = 0;
            return 1;
        }

        // fresh state : the hash table is zeroed (LZ4_initStream)
        ulong* table = stackalloc ulong[LZ4_HASHTABLESIZE / sizeof(ulong)];
        new Span<byte>(table, LZ4_HASHTABLESIZE).Clear();

        if (srcSize < LZ4_64Klimit)
        {
            return notLimited
                ? CompressGeneric<ByU16, NotLimited, NoDict>(table, ref src, 0, 0, ref dst, srcSize, 0, acceleration, out _)
                : CompressGeneric<ByU16, LimitedOutput, NoDict>(table, ref src, 0, 0, ref dst, srcSize, dstCapacity, acceleration, out _);
        }

        return notLimited
            ? CompressGeneric<ByU32, NotLimited, NoDict>(table, ref src, 0, 0, ref dst, srcSize, 0, acceleration, out _)
            : CompressGeneric<ByU32, LimitedOutput, NoDict>(table, ref src, 0, 0, ref dst, srcSize, dstCapacity, acceleration, out _);
    }

    /// <summary>
    /// LZ4_compress_destSize() : compresses as much of the input as fits into <paramref name="dstCapacity"/> bytes.
    /// </summary>
    /// <param name="consumed">Number of input bytes encoded : the prefix of the input that was compressed.</param>
    /// <returns>Number of bytes written into dst (never more than dstCapacity), or 0 if nothing can be stored.</returns>
    /// <remarks>
    /// LZ4_compress_destSize_extState_internal() : up to LZ4_compressBound() the whole input is compressed (no check can fail,
    /// so the output is that of the plain compressor) ; below, LZ4_compress_generic() is instantiated with fillOutput, noDict.
    /// The state is fresh in both cases (LZ4_initStream()).
    /// </remarks>
    [SkipLocalsInit]
    public static int CompressDestSize(ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration, out int consumed)
    {
        acceleration = ClampAcceleration(acceleration);

        if (dstCapacity >= LZ4Codec.CompressBound(srcSize))   // compression success is guaranteed
        {
            int full = Compress(ref src, ref dst, srcSize, dstCapacity, acceleration);
            consumed = full > 0 ? srcSize : 0;
            return full;
        }

        consumed = 0;
        if ((uint)srcSize > (uint)LZ4Codec.MaxInputSize || dstCapacity <= 0)
        {
            return 0;
        }

        if (srcSize == 0)
        {
            dst = 0;
            return 1;
        }

        // fresh state : the hash table is zeroed (LZ4_initStream())
        ulong* table = stackalloc ulong[LZ4_HASHTABLESIZE / sizeof(ulong)];
        new Span<byte>(table, LZ4_HASHTABLESIZE).Clear();

        return srcSize < LZ4_64Klimit
            ? CompressGeneric<ByU16, FillOutput, NoDict>(table, ref src, 0, 0, ref dst, srcSize, dstCapacity, acceleration, out consumed)
            : CompressGeneric<ByU32, FillOutput, NoDict>(table, ref src, 0, 0, ref dst, srcSize, dstCapacity, acceleration, out consumed);
    }

    /// <summary>
    /// Compresses one linked block of a frame (LZ4F_compressFrame()) : LZ4_compress_fast_continue() on a stream
    /// initialized at frame start (LZ4_initStream()), with consecutive blocks. Each block is then compressed
    /// in prefix mode (withPrefix64k, byU32, noDictIssue, limitedOutput), with all previous blocks as history :
    /// indexes are positions within the frame (currentOffset == dictSize == position of the block).
    /// The history in memory can be limited to a window : <paramref name="window"/> holds the frame from position
    /// <paramref name="windowIndex"/>, at least 64 KB before the block (or from the frame start), up to the end of the block,
    /// at position <paramref name="blockIndex"/>. Candidates beyond 64 KB are rejected before being read,
    /// and the catch up of a match can't reach the window start : same output as with the whole frame in memory.
    /// <paramref name="hashTable"/> (LZ4_HASHTABLESIZE bytes) must be zeroed at frame start, then kept across blocks.
    /// Indexes must stay below 2 GB (see <see cref="RenormDictT"/>).
    /// </summary>
    public static int CompressLinkedBlock(void* hashTable, ref byte window, uint windowIndex, int blockIndex, ref byte dst,
        int blockSize, int dstCapacity, int acceleration)
    {
        acceleration = ClampAcceleration(acceleration);
        if ((uint)blockSize > (uint)LZ4Codec.MaxInputSize || dstCapacity <= 0)
        {
            return 0;
        }

        if (blockSize == 0)
        {
            dst = 0;
            return 1;
        }

        return CompressGeneric<ByU32, LimitedOutput, Prefix>(hashTable, ref window, windowIndex, blockIndex, ref dst, blockSize, dstCapacity, acceleration, out _);
    }

    /// <summary>
    /// LZ4_renormDictT() : before compressing <paramref name="nextSize"/> bytes at index <paramref name="currentOffset"/>,
    /// if indexes would exceed 2 GB, they are shifted down, so that currentOffset becomes 64 KB (older entries are dropped).
    /// Returns the shift (0 : none), to subtract from the indexes of the caller.
    /// </summary>
    public static uint RenormDictT(void* hashTable, uint currentOffset, int nextSize)
    {
        if (currentOffset + (uint)nextSize <= 0x80000000U)
        {
            return 0;
        }

        uint delta = currentOffset - (64 * KB);
        uint* table = (uint*)hashTable;
        for (int i = 0; i < LZ4_HASHTABLESIZE / sizeof(uint); i++)
        {
            table[i] = table[i] < delta ? 0 : table[i] - delta;
        }

        return delta;
    }

    // ---------------------------------------------------------------- dictionaries

    /// <summary>LZ4_DICTCTX_COPY_THRESHOLD : from this input size, an attached dictionary's table is copied (extDict mode).</summary>
    public const int DictCtxCopyThreshold = 2 * KB;

    /// <summary>LZ4_CLEAR_TABLE_THRESHOLD : from this input size, a new stream clears its table.</summary>
    public const int ClearTableThreshold = 1 * KB;

    private const int HashUnit = 8;   // HASH_UNIT : sizeof(reg_t)

    /// <summary>
    /// LZ4_loadDictSlow() on a reset stream : fills <paramref name="table"/> (zeroed, byU32) with the positions of
    /// <paramref name="dict"/> (at most 64 KB), indexed so that it ends at currentOffset == 64 KB.
    /// Returns the dictionary size, 0 for a dictionary smaller than 8 bytes (none : LZ4_loadDict() ignores it).
    /// </summary>
    public static int LoadDictSlow(uint* table, ReadOnlySpan<byte> dict)
    {
        const uint currentOffset = 64 * KB;
        if (dict.Length < HashUnit)
        {
            return 0;
        }

        ref byte p = ref MemoryMarshal.GetReference(dict);
        int size = dict.Length;
        uint start = currentOffset - (uint)size;
        for (int i = 0; i <= size - HashUnit; i += 3)
        {
            table[HashPosition<ByU32>(ref Add(ref p, i))] = start + (uint)i;   // overwriting : favors the end of the dictionary
        }

        // additional references (_ld_slow) : not overwriting, favors the beginning of the dictionary
        for (int i = 0; i <= size - HashUnit; i++)
        {
            uint h = HashPosition<ByU32>(ref Add(ref p, i));
            if (table[h] <= currentOffset - (64 * KB))
            {
                table[h] = start + (uint)i;
            }
        }

        return size;
    }

    /// <summary>A dictionary digested for the fast levels (the fastCtx of LZ4F_CDict : LZ4_loadDictSlow()).</summary>
    internal sealed class Digest
    {
        public readonly uint[] Table = GC.AllocateArray<uint>(LZ4_HASHTABLESIZE / sizeof(uint), pinned: true);
        public readonly int Size;   // 0 : smaller than 8 bytes, ignored

        public Digest(ReadOnlySpan<byte> dict)
        {
            fixed (uint* table = Table)
            {
                Size = LoadDictSlow(table, dict);
            }
        }

        public uint* TablePtr => (uint*)AsPointer(ref MemoryMarshal.GetArrayDataReference(Table));   // pinned
    }

    private const uint DictIndex = 64 * KB;   // currentOffset of a loaded dictionary : the index where it ends

    /// <summary>
    /// Common checks of LZ4_compress_generic() (limitedOutput) : returns false with the result for an empty input or no room.
    /// </summary>
    private static bool Trivial(ref byte dst, int srcSize, int dstCapacity, out int result)
    {
        result = 0;
        if ((uint)srcSize > (uint)LZ4Codec.MaxInputSize || dstCapacity <= 0)
        {
            return true;
        }

        if (srcSize == 0)
        {
            dst = 0;
            result = 1;
            return true;
        }

        return false;
    }

    /// <summary>
    /// A block compressed with a dictionary as history : LZ4_loadDictSlow() then LZ4_compress_fast_continue().
    /// The dictionary is external (dictSmall when smaller than 64 KB, the table possibly holding nothing before it) ;
    /// a dictionary of less than 8 bytes is none : the stream is new (cleared table from 1 KB of input).
    /// </summary>
    [SkipLocalsInit]
    public static int CompressUsingDict(ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration,
        Digest digest, ReadOnlySpan<byte> dict)
    {
        acceleration = ClampAcceleration(acceleration);
        if (Trivial(ref dst, srcSize, dstCapacity, out int result))
        {
            return result;
        }

        uint* table = stackalloc uint[LZ4_HASHTABLESIZE / sizeof(uint)];
        if (digest.Size == 0)
        {
            return CompressWithoutDict(table, ref src, ref dst, srcSize, dstCapacity, acceleration);
        }

        digest.Table.AsSpan().CopyTo(new Span<uint>(table, LZ4_HASHTABLESIZE / sizeof(uint)));
        ref byte d = ref MemoryMarshal.GetReference(dict);
        return digest.Size < 64 * KB
            ? CompressDict<UsingExtDict, DictSmall>(table, DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration, ref d, digest.Size, null, 0)
            : CompressDict<UsingExtDict, NoDictIssue>(table, DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration, ref d, digest.Size, null, 0);
    }

    /// <summary>
    /// LZ4_compress_fast_continue() on a stream without history (a dictionary too small to be one) : from 1 KB, the table
    /// is cleared and indexes restart from 0 (as single-shot compression, byU32) ; below, stale entries are rejected
    /// (prefix mode, dictSmall : only the input's positions are candidates).
    /// </summary>
    private static int CompressWithoutDict(uint* table, ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration)
    {
        new Span<byte>(table, LZ4_HASHTABLESIZE).Clear();
        return srcSize >= ClearTableThreshold
            ? CompressGeneric<ByU32, LimitedOutput, NoDict>(table, ref src, 0, 0, ref dst, srcSize, dstCapacity, acceleration, out _)
            : CompressDict<UsingExtDict, DictSmall>(table, 2 * DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration, ref NullRef<byte>(), 0, null, 0);
    }

    /// <summary>
    /// LZ4F_compressBlock() with a CDict : an independent block (or the single block of a frame), on a stream reset with
    /// the dictionary attached (LZ4_attach_dictionary()), then LZ4_compress_fast_continue() : from 2 KB, the dictionary's
    /// table is copied (extDict mode) ; below, looked into on a miss (dictCtx mode). <paramref name="table"/> : scratch,
    /// LZ4_HASHTABLESIZE bytes.
    /// </summary>
    public static int CompressIndependentUsingDict(uint* table, ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration,
        Digest digest, ReadOnlySpan<byte> dict)
    {
        acceleration = ClampAcceleration(acceleration);
        if (Trivial(ref dst, srcSize, dstCapacity, out int result))
        {
            return result;
        }

        if (digest.Size == 0)
        {
            return CompressWithoutDict(table, ref src, ref dst, srcSize, dstCapacity, acceleration);   // not attached
        }

        ref byte d = ref MemoryMarshal.GetReference(dict);
        if (srcSize >= DictCtxCopyThreshold)
        {
            digest.Table.AsSpan().CopyTo(new Span<uint>(table, LZ4_HASHTABLESIZE / sizeof(uint)));
            return CompressDict<UsingExtDict, NoDictIssue>(table, DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration, ref d, digest.Size, null, 0);
        }

        // the stream's own entries (stale : before the 64 KB gap of the reset) are all misses : as a cleared table
        new Span<byte>(table, LZ4_HASHTABLESIZE).Clear();
        return CompressDict<UsingDictCtx, NoDictIssue>(table, 2 * DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration,
            ref d, digest.Size, digest.TablePtr, DictIndex);
    }

    /// <summary>
    /// The first block of a frame of linked blocks with a CDict (a full block, larger than 2 KB) : the dictionary's table
    /// copied into the frame's <paramref name="table"/>, extDict mode. The next blocks continue in prefix mode, with
    /// indexes offset by 64 KB (the frame starts at index 64 KB) : the dictionary is then out of reach.
    /// </summary>
    public static int CompressFirstLinkedUsingDict(uint* table, ref byte src, ref byte dst, int srcSize, int dstCapacity, int acceleration,
        Digest digest, ReadOnlySpan<byte> dict)
    {
        acceleration = ClampAcceleration(acceleration);
        digest.Table.AsSpan().CopyTo(new Span<uint>(table, LZ4_HASHTABLESIZE / sizeof(uint)));
        if (Trivial(ref dst, srcSize, dstCapacity, out int result))
        {
            return result;
        }

        return CompressDict<UsingExtDict, NoDictIssue>(table, DictIndex, ref src, srcSize, ref dst, dstCapacity, acceleration,
            ref MemoryMarshal.GetReference(dict), digest.Size, null, 0);
    }

    /// <summary>Index of the first block of a linked frame with a (non-empty) dictionary.</summary>
    public const uint LinkedDictIndex = DictIndex;

    // compile-time directives of the dictionary modes
    internal interface IDictMode
    {
    }

    /// <summary>usingExtDict : the dictionary's positions are in the context's own table (below startIndex).</summary>
    internal struct UsingExtDict : IDictMode
    {
    }

    /// <summary>usingDictCtx : the context's table holds the input's positions, the dictionary's table is looked into on a miss.</summary>
    internal struct UsingDictCtx : IDictMode
    {
    }

    internal interface IDictIssue
    {
    }

    internal struct NoDictIssue : IDictIssue
    {
    }

    /// <summary>dictSmall : the table may hold stale entries, from before the dictionary : they are rejected.</summary>
    internal struct DictSmall : IDictIssue
    {
    }

    /// <summary>
    /// LZ4_compress_generic_validated() with an external dictionary (byU32, limitedOutput) : usingExtDict or usingDictCtx,
    /// noDictIssue or dictSmall. The input (<paramref name="source"/>, at index <paramref name="startIndex"/> of
    /// <paramref name="table"/>) follows the dictionary <paramref name="dict"/> (<paramref name="dictSize"/> bytes, ending
    /// at index startIndex for usingExtDict ; at index <paramref name="dictCtxOffset"/> of <paramref name="dictTable"/>
    /// for usingDictCtx). Candidates are positions : a reference is formed only once a candidate passes the checks
    /// which reject the stale or empty entries (as native, whose pointers then lie outside the buffers).
    /// The continuation in prefix mode of native (LZ4_compress_resumeWithPrefix(), once the dictionary is out of reach)
    /// is a speed-up : the extDict mode continues instead, with the same output.
    /// Presumes 0 &lt; inputSize &lt;= LZ4_MAX_INPUT_SIZE, maxOutputSize &gt; 0.
    /// </summary>
    internal static int CompressDict<TDict, TIssue>(uint* table, uint startIndex, ref byte source, int inputSize, ref byte dest,
        int maxOutputSize, int acceleration, ref byte dict, int dictSize, uint* dictTable, uint dictCtxOffset)
        where TDict : struct, IDictMode
        where TIssue : struct, IDictIssue
    {
        bool dictCtx = typeof(TDict) == typeof(UsingDictCtx);
        bool dictSmall = typeof(TIssue) == typeof(DictSmall);
        uint dictDelta = dictCtx ? startIndex - dictCtxOffset : 0;   // dictCtx indexes comparable with the context's
        uint prefixIdxLimit = startIndex - (uint)dictSize;            // dictSmall

        ref byte ip = ref source;
        ref byte anchor = ref source;
        ref byte iend = ref Add(ref source, inputSize);
        ref byte matchlimit = ref source;     // set after the size check : would precede a small input
        nint mflimitPlusOne = 0;              // position of iend - MFLIMIT + 1, within source

        ref byte op = ref dest;
        ref byte olimit = ref Add(ref dest, maxOutputSize);

        uint forwardH;
        uint offset = 0;
        bool inDict = false;                  // the match is within the dictionary (lowLimit == dictionary)
        nint matchPos = 0;                    // position of the match : within the dictionary if inDict, within source otherwise
        ref byte match = ref source;          // placeholders (parameter-derived refs : same ref-safe scope)
        ref byte token = ref dest;

        if (inputSize < LZ4_minLength)
        {
            goto _last_literals;   // Input too small, no compression (all literals)
        }

        mflimitPlusOne = inputSize - MFLIMIT + 1;
        matchlimit = ref Subtract(ref iend, LASTLITERALS);

        // First Byte
        table[HashPosition<ByU32>(ref ip)] = startIndex;
        ip = ref Add(ref ip, 1);
        forwardH = HashPosition<ByU32>(ref ip);

        // Main Loop
        for (; ; )
        {
            // Find a match
            {
                nint forwardIp = ByteOffset(ref source, ref ip);
                int step = 1;
                int searchMatchNb = acceleration << LZ4_skipTrigger;
                do
                {
                    uint h = forwardH;
                    uint curIndex = startIndex + (uint)forwardIp;
                    uint matchIndex = table[h];
                    ip = ref Add(ref source, forwardIp);
                    forwardIp += step;
                    step = searchMatchNb++ >> LZ4_skipTrigger;

                    if (forwardIp > mflimitPlusOne)
                    {
                        goto _last_literals;
                    }

                    if (dictCtx && (matchIndex < startIndex))
                    {
                        // there was no match, try the dictionary
                        matchIndex = dictTable[h] + dictDelta;
                    }

                    forwardH = HashPosition<ByU32>(ref Add(ref source, forwardIp));
                    table[h] = curIndex;

                    if (dictSmall && (matchIndex < prefixIdxLimit))
                    {
                        continue;   // match outside of valid area
                    }

                    if (matchIndex + LZ4_DISTANCE_MAX < curIndex)
                    {
                        continue;   // too far
                    }

                    match = ref Candidate(matchIndex, startIndex, dictSize, ref source, ref dict, out inDict, out matchPos, out bool valid);
                    if (!valid)
                    {
                        continue;   // before the dictionary : stale entry (see Candidate)
                    }

                    if (ReadUnaligned<uint>(ref match) == ReadUnaligned<uint>(ref ip))
                    {
                        offset = curIndex - matchIndex;
                        break;   // match found
                    }
                } while (true);
            }

            // Catch up : the match can't extend before the start of its buffer (lowLimit)
            if ((matchPos > 0) && (Subtract(ref ip, 1) == Subtract(ref match, 1)))
            {
                do
                {
                    ip = ref Subtract(ref ip, 1);
                    match = ref Subtract(ref match, 1);
                    matchPos--;
                }
                while ((IsAddressGreaterThan(ref ip, ref anchor) & (matchPos > 0)) && (Subtract(ref ip, 1) == Subtract(ref match, 1)));
            }

            // Encode Literals
            {
                uint litLength = (uint)ByteOffset(ref anchor, ref ip);
                token = ref op;
                op = ref Add(ref op, 1);
                if ((nint)litLength + (2 + 1 + LASTLITERALS) + (nint)(litLength / 255) > ByteOffset(ref op, ref olimit))
                {
                    return 0;   // cannot compress within dst budget
                }

                if (litLength >= RUN_MASK)
                {
                    uint len = litLength - RUN_MASK;
                    token = (byte)(RUN_MASK << ML_BITS);
                    for (; len >= 255; len -= 255)
                    {
                        op = 255;
                        op = ref Add(ref op, 1);
                    }
                    op = (byte)len;
                    op = ref Add(ref op, 1);
                }
                else
                {
                    token = (byte)(litLength << ML_BITS);
                }

                // Copy Literals
                WildCopy8(ref op, ref anchor, ref Add(ref op, litLength));
                op = ref Add(ref op, litLength);
            }

        _next_match:
            // Encode Offset
            WriteUnaligned<ushort>(ref op, (ushort)offset);
            op = ref Add(ref op, 2);

            // Encode MatchLength
            {
                uint matchCode;
                if (inDict)
                {
                    // match within the dictionary : counted up to its end, then on into the input
                    nint inDictLength = dictSize - matchPos;
                    ref byte limit = ref (inDictLength < ByteOffset(ref ip, ref matchlimit)) ? ref Add(ref ip, inDictLength) : ref matchlimit;
                    matchCode = Count(ref Add(ref ip, MINMATCH), ref Add(ref match, MINMATCH), ref limit);
                    ip = ref Add(ref ip, (nint)matchCode + MINMATCH);
                    if (AreSame(ref ip, ref limit))
                    {
                        uint more = Count(ref limit, ref source, ref matchlimit);
                        matchCode += more;
                        ip = ref Add(ref ip, more);
                    }
                }
                else
                {
                    matchCode = Count(ref Add(ref ip, MINMATCH), ref Add(ref match, MINMATCH), ref matchlimit);
                    ip = ref Add(ref ip, (nint)matchCode + MINMATCH);
                }

                if ((1 + LASTLITERALS) + (nint)((matchCode + 240) / 255) > ByteOffset(ref op, ref olimit))
                {
                    return 0;
                }

                if (matchCode >= ML_MASK)
                {
                    token += (byte)ML_MASK;
                    matchCode -= ML_MASK;
                    WriteUnaligned<uint>(ref op, 0xFFFFFFFF);
                    while (matchCode >= 4 * 255)
                    {
                        op = ref Add(ref op, 4);
                        WriteUnaligned<uint>(ref op, 0xFFFFFFFF);
                        matchCode -= 4 * 255;
                    }
                    op = ref Add(ref op, matchCode / 255);
                    op = (byte)(matchCode % 255);
                    op = ref Add(ref op, 1);
                }
                else
                {
                    token += (byte)matchCode;
                }
            }

            anchor = ref ip;

            // Test end of chunk
            if (ByteOffset(ref source, ref ip) >= mflimitPlusOne)
            {
                break;
            }

            // Fill table, and test next position : the position ip - 2, then the position ip itself.
            {
                uint curIndex = startIndex + (uint)ByteOffset(ref source, ref ip);
                table[HashPosition<ByU32>(ref Subtract(ref ip, 2))] = curIndex - 2;
                uint h = HashPosition<ByU32>(ref ip);
                uint matchIndex = table[h];
                if (dictCtx && (matchIndex < startIndex))
                {
                    // no occurrence in the current context : try the dictionary
                    matchIndex = dictTable[h] + dictDelta;
                }

                table[h] = curIndex;
                if ((!dictSmall || (matchIndex >= prefixIdxLimit))
                    && (matchIndex + LZ4_DISTANCE_MAX >= curIndex))
                {
                    match = ref Candidate(matchIndex, startIndex, dictSize, ref source, ref dict, out inDict, out matchPos, out bool valid);
                    if (valid && (ReadUnaligned<uint>(ref match) == ReadUnaligned<uint>(ref ip)))
                    {
                        token = ref op;
                        op = ref Add(ref op, 1);
                        token = 0;
                        offset = curIndex - matchIndex;
                        goto _next_match;
                    }
                }
            }

            // Prepare next loop
            ip = ref Add(ref ip, 1);
            forwardH = HashPosition<ByU32>(ref ip);
        }

    _last_literals:
        // Encode Last Literals
        {
            nint lastRun = ByteOffset(ref anchor, ref iend);
            if (lastRun + 1 + ((lastRun + 255 - (nint)RUN_MASK) / 255) > ByteOffset(ref op, ref olimit))
            {
                return 0;
            }

            if (lastRun >= RUN_MASK)
            {
                nint accumulator = lastRun - (nint)RUN_MASK;
                op = (byte)(RUN_MASK << ML_BITS);
                op = ref Add(ref op, 1);
                for (; accumulator >= 255; accumulator -= 255)
                {
                    op = 255;
                    op = ref Add(ref op, 1);
                }
                op = (byte)accumulator;
                op = ref Add(ref op, 1);
            }
            else
            {
                op = (byte)(lastRun << ML_BITS);
                op = ref Add(ref op, 1);
            }
            MemoryMarshal.CreateReadOnlySpan(ref anchor, (int)lastRun).CopyTo(MemoryMarshal.CreateSpan(ref op, (int)lastRun));
            op = ref Add(ref op, lastRun);
        }

        return (int)ByteOffset(ref dest, ref op);
    }

    /// <summary>
    /// The candidate of index <paramref name="matchIndex"/> (comparable with the context's) : within the dictionary
    /// below startIndex (which ends there, in both modes), within the input otherwise. false for a position before the
    /// dictionary start : with valid tables, the checks reject those first (native would point outside the buffers).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte Candidate(uint matchIndex, uint startIndex, int dictSize, ref byte source, ref byte dict,
        out bool inDict, out nint pos, out bool valid)
    {
        if (matchIndex >= startIndex)
        {
            inDict = false;
            pos = (nint)(matchIndex - startIndex);
            valid = true;
            return ref Add(ref source, pos);
        }

        inDict = true;
        pos = dictSize - (nint)(startIndex - matchIndex);
        valid = pos >= 0;
        return ref valid ? ref Add(ref dict, pos) : ref dict;
    }

    /// <summary>
    /// LZ4_compress_generic_validated() with noDictIssue, and startIndex == currentOffset == the position of the input
    /// within <paramref name="base"/> : indexes are positions relative to base.
    /// startIndex == 0 : noDict (single-shot compression).
    /// startIndex &gt; 0 : withPrefix64k, the preceding bytes of base being the history (lowLimit == base) ;
    /// the prefix mode tests the distance before comparing candidates, noDict compares first : same result.
    /// Presumes inputSize > 0.
    /// </summary>
    private static int CompressGeneric<TTable, TOut, TMode>(void* hashTable, ref byte @base, uint baseIndex, int startIndex, ref byte dest,
        int inputSize, int maxOutputSize, int acceleration, out int consumed)
        where TTable : struct, ITableType
        where TOut : struct, IOutputDirective
        where TMode : struct, IModeDirective
    {
        if (typeof(TMode) == typeof(NoDict))
        {
            baseIndex = 0;
            startIndex = 0;
        }

        bool limited = typeof(TOut) == typeof(LimitedOutput);
        bool fillOutput = typeof(TOut) == typeof(FillOutput);
        bool byU16 = typeof(TTable) == typeof(ByU16);

        consumed = 0;

        ref byte source = ref Add(ref @base, startIndex - (nint)baseIndex);
        ref byte ip = ref source;
        ref byte lowLimit = ref @base;
        ref byte anchor = ref source;
        ref byte iend = ref Add(ref source, inputSize);
        ref byte matchlimit = ref source;     // set after the size check : would precede a small input
        nint mflimitPlusOne = 0;              // position (index) of iend - MFLIMIT + 1

        ref byte op = ref dest;
        ref byte olimit = ref Add(ref dest, maxOutputSize);

        uint forwardH;
        ref byte match = ref source;   // placeholders (parameter-derived refs : same ref-safe scope)
        ref byte token = ref dest;
        ref byte filledIp = ref source;   // fillOutput only ; set by catch up

        if (inputSize < LZ4_minLength)
        {
            goto _last_literals;   // Input too small, no compression (all literals)
        }

        mflimitPlusOne = startIndex + inputSize - MFLIMIT + 1;
        matchlimit = ref Subtract(ref iend, LASTLITERALS);

        // First Byte
        PutIndexOnHash<TTable>((uint)startIndex, HashPosition<TTable>(ref ip), hashTable);
        ip = ref Add(ref ip, 1);
        forwardH = HashPosition<TTable>(ref ip);

        // Main Loop
        for (; ; )
        {
            // Find a match
            {
                // forwardIp is tracked as a position : with a large acceleration, it can jump far beyond the input
                nint forwardIp = ByteOffset(ref @base, ref ip) + (nint)baseIndex;
                int step = 1;
                int searchMatchNb = acceleration << LZ4_skipTrigger;
                nint ipPos;
                nint matchPos;
                do
                {
                    uint h = forwardH;
                    uint curIndex = (uint)forwardIp;
                    uint matchIndex = GetIndexOnHash<TTable>(h, hashTable);
                    ipPos = forwardIp - (nint)baseIndex;
                    forwardIp += step;
                    step = searchMatchNb++ >> LZ4_skipTrigger;

                    if (forwardIp > mflimitPlusOne)
                    {
                        goto _last_literals;
                    }

                    forwardH = HashPosition<TTable>(ref Add(ref @base, forwardIp - (nint)baseIndex));
                    PutIndexOnHash<TTable>(curIndex, h, hashTable);

                    // byU16 with LZ4_DISTANCE_MAX == 65535 : distance can't be exceeded.
                    // A match must be within the distance and equal : the result is the same in either order.
                    // noDict : every candidate is a position of the input, so it is read first and the distance is tested
                    // only on equality, off the hot path (as native compilers arrange it).
                    // prefix mode : the distance is tested first, a candidate too far can precede base, where no
                    // reference can be formed.
                    matchPos = (nint)matchIndex - (nint)baseIndex;
                    if (typeof(TMode) == typeof(NoDict))
                    {
                        if (ReadUnaligned<uint>(ref Add(ref @base, matchPos)) == ReadUnaligned<uint>(ref Add(ref @base, ipPos))
                            && (byU16 || (matchIndex + LZ4_DISTANCE_MAX >= curIndex)))
                        {
                            ip = ref Add(ref @base, ipPos);
                            match = ref Add(ref @base, matchPos);
                            break;   // match found
                        }

                        continue;
                    }

                    if (!byU16 && (matchIndex + LZ4_DISTANCE_MAX < curIndex))
                    {
                        continue;   // too far
                    }

                    if (ReadUnaligned<uint>(ref Add(ref @base, matchPos)) == ReadUnaligned<uint>(ref Add(ref @base, ipPos)))
                    {
                        ip = ref Add(ref @base, ipPos);
                        match = ref Add(ref @base, matchPos);
                        break;   // match found
                    }
                } while (true);
            }

            // Catch up
            filledIp = ref ip;
            if (IsAddressGreaterThan(ref match, ref lowLimit) && (Subtract(ref ip, 1) == Subtract(ref match, 1)))
            {
                do
                {
                    ip = ref Subtract(ref ip, 1);
                    match = ref Subtract(ref match, 1);
                }
                while ((IsAddressGreaterThan(ref ip, ref anchor) & IsAddressGreaterThan(ref match, ref lowLimit)) && (Subtract(ref ip, 1) == Subtract(ref match, 1)));
            }

            // Encode Literals
            {
                uint litLength = (uint)ByteOffset(ref anchor, ref ip);
                token = ref op;
                op = ref Add(ref op, 1);
                if (limited && ((nint)litLength + (2 + 1 + LASTLITERALS) + (nint)(litLength / 255) > ByteOffset(ref op, ref olimit)))
                {
                    return 0;   // cannot compress within dst budget
                }

                if (fillOutput && ((nint)((litLength + 240) / 255) + (nint)litLength + (2 + 1 + MFLIMIT - MINMATCH) > ByteOffset(ref op, ref olimit)))
                {
                    // not enough room for this sequence and the last literals : all literals from anchor
                    op = ref token;
                    goto _last_literals;
                }

                if (litLength >= RUN_MASK)
                {
                    uint len = litLength - RUN_MASK;
                    token = (byte)(RUN_MASK << ML_BITS);
                    for (; len >= 255; len -= 255)
                    {
                        op = 255;
                        op = ref Add(ref op, 1);
                    }
                    op = (byte)len;
                    op = ref Add(ref op, 1);
                }
                else
                {
                    token = (byte)(litLength << ML_BITS);
                }

                // Copy Literals
                WildCopy8(ref op, ref anchor, ref Add(ref op, litLength));
                op = ref Add(ref op, litLength);
            }

        _next_match:
            if (fillOutput && ((2 + 1 + MFLIMIT - MINMATCH) > ByteOffset(ref op, ref olimit)))
            {
                // the match was too close to the end, rewind and go to last literals
                op = ref token;
                goto _last_literals;
            }

            // Encode Offset
            WriteUnaligned<ushort>(ref op, (ushort)ByteOffset(ref match, ref ip));
            op = ref Add(ref op, 2);

            // Encode MatchLength
            {
                uint matchCode = Count(ref Add(ref ip, MINMATCH), ref Add(ref match, MINMATCH), ref matchlimit);
                ip = ref Add(ref ip, (nint)matchCode + MINMATCH);

                if ((limited || fillOutput) && ((1 + LASTLITERALS) + (nint)((matchCode + 240) / 255) > ByteOffset(ref op, ref olimit)))
                {
                    if (!fillOutput)
                    {
                        return 0;
                    }

                    // Match description too long : reduce it
                    uint newMatchCode = 14u + (((uint)ByteOffset(ref op, ref olimit) - 1u - (uint)LASTLITERALS) * 255u);
                    ip = ref Subtract(ref ip, (nint)(matchCode - newMatchCode));
                    matchCode = newMatchCode;

                    // We have already filled up to filledIp : if ip ends up lower, the table holds positions
                    // beyond the current position, which must be removed (a reused table must not reference them).
                    if (ByteOffset(ref ip, ref filledIp) >= 0)   // ip <= filledIp
                    {
                        nint clearCount = ByteOffset(ref ip, ref filledIp);   // filledIp - ip
                        for (nint i = 0; i <= clearCount; i++)
                        {
                            PutIndexOnHash<TTable>(0, HashPosition<TTable>(ref Add(ref ip, i)), hashTable);
                        }
                    }
                }

                if (matchCode >= ML_MASK)
                {
                    token += (byte)ML_MASK;
                    matchCode -= ML_MASK;
                    WriteUnaligned<uint>(ref op, 0xFFFFFFFF);
                    while (matchCode >= 4 * 255)
                    {
                        op = ref Add(ref op, 4);
                        WriteUnaligned<uint>(ref op, 0xFFFFFFFF);
                        matchCode -= 4 * 255;
                    }
                    op = ref Add(ref op, matchCode / 255);
                    op = (byte)(matchCode % 255);
                    op = ref Add(ref op, 1);
                }
                else
                {
                    token += (byte)matchCode;
                }
            }

            anchor = ref ip;

            // Test end of chunk
            if (ByteOffset(ref @base, ref ip) + (nint)baseIndex >= mflimitPlusOne)
            {
                break;
            }

            // Fill table, and test next position : the position ip - 2, then the position ip itself.
            {
                uint curIndex = (uint)(ByteOffset(ref @base, ref ip) + (nint)baseIndex);
                PutIndexOnHash<TTable>(curIndex - 2, HashPosition<TTable>(ref Subtract(ref ip, 2)), hashTable);
                uint h = HashPosition<TTable>(ref ip);
                uint matchIndex = GetIndexOnHash<TTable>(h, hashTable);
                PutIndexOnHash<TTable>(curIndex, h, hashTable);
                if (byU16 || (matchIndex + LZ4_DISTANCE_MAX >= curIndex))
                {
                    match = ref Add(ref @base, (nint)matchIndex - (nint)baseIndex);
                    if (ReadUnaligned<uint>(ref match) == ReadUnaligned<uint>(ref ip))
                    {
                        token = ref op;
                        op = ref Add(ref op, 1);
                        token = 0;
                        goto _next_match;
                    }
                }
            }

            // Prepare next loop
            ip = ref Add(ref ip, 1);
            forwardH = HashPosition<TTable>(ref ip);
        }

    _last_literals:
        // Encode Last Literals
        {
            nint lastRun = ByteOffset(ref anchor, ref iend);
            if (limited && (lastRun + 1 + ((lastRun + 255 - (nint)RUN_MASK) / 255) > ByteOffset(ref op, ref olimit)))
            {
                return 0;
            }

            if (fillOutput && (lastRun + 1 + ((lastRun + 255 - (nint)RUN_MASK) / 255) > ByteOffset(ref op, ref olimit)))
            {
                // adapt lastRun to fill dst
                lastRun = ByteOffset(ref op, ref olimit) - 1;
                lastRun -= (lastRun + 256 - (nint)RUN_MASK) / 256;
            }

            if (lastRun >= RUN_MASK)
            {
                nint accumulator = lastRun - (nint)RUN_MASK;
                op = (byte)(RUN_MASK << ML_BITS);
                op = ref Add(ref op, 1);
                for (; accumulator >= 255; accumulator -= 255)
                {
                    op = 255;
                    op = ref Add(ref op, 1);
                }
                op = (byte)accumulator;
                op = ref Add(ref op, 1);
            }
            else
            {
                op = (byte)(lastRun << ML_BITS);
                op = ref Add(ref op, 1);
            }
            MemoryMarshal.CreateReadOnlySpan(ref anchor, (int)lastRun).CopyTo(MemoryMarshal.CreateSpan(ref op, (int)lastRun));
            op = ref Add(ref op, lastRun);

            if (fillOutput)
            {
                // ip is anchor + lastRun : the input consumed is that prefix
                consumed = (int)(ByteOffset(ref source, ref anchor) + lastRun);
            }
        }

        return (int)ByteOffset(ref dest, ref op);
    }
}