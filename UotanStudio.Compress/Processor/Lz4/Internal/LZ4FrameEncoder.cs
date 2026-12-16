using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Single-threaded frame encoder without a dictionary: the frame header, then the input cut into blocks compressed
/// from the source buffer (autoFlush, stable source), then the endMark and optional content checksum.
/// The frame encoder stream produces the same frames, with <see cref="BlockEncoder"/> on a sliding window.
/// </summary>
internal static unsafe class LZ4FrameEncoder
{
    public const uint MagicNumber = 0x184D2204U;
    public const uint MagicSkippableStart = 0x184D2A50U;
    public const int HeaderSizeMin = 7;
    public const int HeaderSizeMax = 19;
    public const int BlockHeaderSize = 4;
    public const int BlockChecksumSize = 4;
    public const uint BlockUncompressedFlag = 0x80000000U;
    public const int DefaultBlockSizeId = 4;   // LZ4F_max64KB

    /// <summary>Normalized LZ4F_preferences_t of a frame.</summary>
    internal struct Prefs
    {
        public int BlockSizeId;           // 4..7
        public bool Independent;
        public bool ContentChecksum;
        public bool BlockChecksum;
        public ulong ContentSize;         // 0 : not written
        public uint DictId;
        public int CompressionLevel;
        public bool FavorDecSpeed;
        public LZ4Dictionary? Dictionary;  // LZ4F_compressFrame_usingCDict()

        public readonly int BlockSize => GetBlockSize(BlockSizeId);

        public readonly int HeaderSize => HeaderSizeMin + (ContentSize != 0 ? 8 : 0) + (DictId != 0 ? 4 : 0);

        public readonly int FooterSize => BlockHeaderSize + (ContentChecksum ? BlockChecksumSize : 0);

        /// <summary>
        /// LZ4F_compressFrame_usingCDict() : preferences of a frame of <paramref name="srcSize"/> bytes compressed in one pass :
        /// block size reduced to the smallest one holding the input (LZ4F_optimalBSID()), a single block is independent,
        /// content size auto-corrected to the input size.
        /// </summary>
        public static Prefs ForOnePass(LZ4FrameOptions options, long srcSize)
        {
            Prefs prefs;
            prefs.BlockSizeId = OptimalBlockSizeId((int)options.BlockSize, srcSize);
            prefs.Independent = options.IndependentBlocks;
            prefs.ContentChecksum = options.ContentChecksum;
            prefs.BlockChecksum = options.BlockChecksum;
            prefs.ContentSize = options.ContentSize ? (ulong)srcSize : 0;
            prefs.DictId = options.DictionaryId;
            prefs.CompressionLevel = options.CompressionLevel;
            prefs.FavorDecSpeed = options.FavorDecompressionSpeed;
            prefs.Dictionary = options.Dictionary;
            if (srcSize <= GetBlockSize(prefs.BlockSizeId))
            {
                prefs.Independent = true;   // only one block => no need for inter-block link
            }

            if (prefs.BlockSizeId == 0)
            {
                prefs.BlockSizeId = DefaultBlockSizeId;   // LZ4F_compressBegin_internal()
            }

            return prefs;
        }
    }

    /// <summary>LZ4F_getBlockSize() : blockSizeId 0 (default) or 4..7, presumed validated.</summary>
    public static int GetBlockSize(int blockSizeId) => (64 * 1024) << (2 * ((blockSizeId == 0 ? DefaultBlockSizeId : blockSizeId) - 4));

    public static bool IsValidBlockSizeId(int blockSizeId) => blockSizeId == 0 || (blockSizeId >= 4 && blockSizeId <= 7);

    /// <summary>LZ4F_compressFrameBound()</summary>
    public static long CompressFrameBound(long srcSize, LZ4FrameOptions options)
    {
        long blockSize = GetBlockSize((int)options.BlockSize);
        long nbFullBlocks = srcSize / blockSize;
        long lastBlockSize = srcSize & (blockSize - 1);
        long nbBlocks = nbFullBlocks + (lastBlockSize > 0 ? 1 : 0);
        long blockCrcSize = options.BlockChecksum ? BlockChecksumSize : 0;
        long frameEnd = BlockHeaderSize + (options.ContentChecksum ? BlockChecksumSize : 0);
        return HeaderSizeMax + ((BlockHeaderSize + blockCrcSize) * nbBlocks) + (blockSize * nbFullBlocks) + lastBlockSize + frameEnd;
    }

    /// <summary>LZ4F_optimalBSID()</summary>
    private static int OptimalBlockSizeId(int requestedId, long srcSize)
    {
        int proposedId = 4;
        long maxBlockSize = 64 * 1024;
        while (requestedId > proposedId)
        {
            if (srcSize <= maxBlockSize)
            {
                return proposedId;
            }

            proposedId++;
            maxBlockSize <<= 2;
        }

        return requestedId;
    }

    /// <summary>LZ4F_levelToAcceleration()</summary>
    private static int LevelToAcceleration(int level)
    {
        if (level >= 0)
        {
            return 1;
        }

        if (level < 1 - LZ4Fast.ACCELERATION_MAX)
        {
            return LZ4Fast.ACCELERATION_MAX;
        }

        return -level + 1;
    }

    /// <summary>
    /// LZ4F_compressFrame() : returns the frame size, or 0 if it doesn't fit into <paramref name="dst"/>.
    /// Options are presumed validated, src.Length &lt;= LZ4_MAX_INPUT_SIZE.
    /// </summary>
    [SkipLocalsInit]
    public static int CompressFrame(ReadOnlySpan<byte> src, Span<byte> dst, LZ4FrameOptions options)
    {
        Prefs prefs = Prefs.ForOnePass(options, src.Length);
        if (dst.Length < prefs.HeaderSize)
        {
            return 0;
        }

        int pos = WriteHeader(dst, in prefs);

        // LZ4F_st_update() : all input compressed from src (autoFlush, stableSrc), as consecutive blocks
        if (src.Length > 0)
        {
            ulong* fastTable = stackalloc ulong[LZ4Fast.LZ4_HASHTABLESIZE / sizeof(ulong)];
            BlockEncoder encoder = BlockEncoder.Create(in prefs, fastTable, null);
            ref byte srcStart = ref MemoryMarshal.GetReference(src);
            int blockSize = prefs.BlockSize;
            for (int ip = 0; ip < src.Length; ip += blockSize)
            {
                int written = encoder.CompressBlock(ref srcStart, 0, ip, Math.Min(blockSize, src.Length - ip), dst.Slice(pos));
                if (written < 0)
                {
                    return 0;
                }

                pos += written;
            }
        }

        // LZ4F_compressEnd() : endMark, then optional content checksum
        if (dst.Length - pos < prefs.FooterSize)
        {
            return 0;
        }

        return pos + WriteFooter(dst.Slice(pos), in prefs, prefs.ContentChecksum ? XxHash32.HashToUInt32(src, 0) : 0);
    }

    /// <summary>
    /// <see cref="CompressFrame(ReadOnlySpan{byte}, Span{byte}, LZ4FrameOptions)"/> into a buffer writer, the same frame :
    /// the header, each block and the footer are written into their own span (at most a block bound), so that the writer
    /// doesn't need room for the whole frame. Returns the frame size.
    /// </summary>
    [SkipLocalsInit]
    public static int CompressFrame(ReadOnlySpan<byte> src, IBufferWriter<byte> dst, LZ4FrameOptions options)
    {
        Prefs prefs = Prefs.ForOnePass(options, src.Length);
        int total = WriteHeader(BufferWriterHelper.GetSpan(dst, HeaderSizeMax), in prefs);
        dst.Advance(total);

        if (src.Length > 0)
        {
            ulong* fastTable = stackalloc ulong[LZ4Fast.LZ4_HASHTABLESIZE / sizeof(ulong)];
            BlockEncoder encoder = BlockEncoder.Create(in prefs, fastTable, null);
            ref byte srcStart = ref MemoryMarshal.GetReference(src);
            int blockSize = prefs.BlockSize;
            int blockBound = BlockHeaderSize + blockSize + (prefs.BlockChecksum ? BlockChecksumSize : 0);
            for (int ip = 0; ip < src.Length; ip += blockSize)
            {
                int size = Math.Min(blockSize, src.Length - ip);
                // the bound of this block : stored uncompressed at worst, which always fits
                int written = encoder.CompressBlock(ref srcStart, 0, ip, size,
                    BufferWriterHelper.GetSpan(dst, blockBound - blockSize + size));
                dst.Advance(written);
                total += written;
            }
        }

        int footer = WriteFooter(BufferWriterHelper.GetSpan(dst, prefs.FooterSize), in prefs,
            prefs.ContentChecksum ? XxHash32.HashToUInt32(src, 0) : 0);
        dst.Advance(footer);
        return total + footer;
    }

    /// <summary>Magic number, FLG, BD, optional content size and dictionary ID, header checksum : returns the header size.</summary>
    public static int WriteHeader(Span<byte> dst, in Prefs prefs)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dst, MagicNumber);
        int pos = 4;
        int headerStart = pos;

        // FLG Byte
        dst[pos++] = (byte)((1 << 6)   // Version('01')
            + ((prefs.Independent ? 1 : 0) << 5)
            + ((prefs.BlockChecksum ? 1 : 0) << 4)
            + ((prefs.ContentSize > 0 ? 1 : 0) << 3)
            + ((prefs.ContentChecksum ? 1 : 0) << 2)
            + (prefs.DictId > 0 ? 1 : 0));
        // BD Byte
        dst[pos++] = (byte)((prefs.BlockSizeId & 7) << 4);
        // Optional Frame content size field
        if (prefs.ContentSize != 0)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(dst.Slice(pos), prefs.ContentSize);
            pos += 8;
        }

        // Optional dictionary ID field
        if (prefs.DictId != 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(pos), prefs.DictId);
            pos += 4;
        }

        // Header CRC Byte
        dst[pos] = (byte)(XxHash32.HashToUInt32(dst.Slice(headerStart, pos - headerStart), 0) >> 8);
        return pos + 1;
    }

    /// <summary>endMark, then optional content checksum : returns the footer size.</summary>
    public static int WriteFooter(Span<byte> dst, in Prefs prefs, uint contentChecksum)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dst, 0);
        if (!prefs.ContentChecksum)
        {
            return BlockHeaderSize;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(BlockHeaderSize), contentChecksum);
        return BlockHeaderSize + BlockChecksumSize;
    }

    /// <summary>
    /// The LZ4 state of a frame, and the compression of its blocks (LZ4F_makeBlock()).
    /// Fast levels, linked blocks : a hash table cleared at frame start (LZ4_initStream()), indexed by frame position
    /// (minus the shifts of LZ4_renormDictT()) ; independent blocks reset it per block
    /// (LZ4_compress_fast_extState_fastReset(), equivalent to a fresh state, see LZ4Fast).
    /// HC levels : an extended LZ4_streamHC_t, zeroed at frame start.
    /// </summary>
    internal struct BlockEncoder
    {
        private bool _hc;
        private bool _independent;
        private bool _blockChecksum;
        private int _acceleration;
        private ulong* _fastTable;
        private long _fastShift;   // fast index of frame position p : p - _fastShift
        private LZ4HC.FrameState _hcState;
        private LZ4Dictionary? _dictionary;
        private bool _dictionaryPending;   // linked blocks : the first block, compressed with the dictionary, is still to come

        /// <summary>
        /// <paramref name="fastTable"/> : LZ4_HASHTABLESIZE bytes, for the lifetime of the frame.
        /// <paramref name="workspace"/> : HC tables, or null for the per-thread workspace (frames compressed in one call).
        /// </summary>
        public static BlockEncoder Create(in Prefs prefs, ulong* fastTable, LZ4HC.Workspace? workspace)
        {
            BlockEncoder e = default;
            e._hc = prefs.CompressionLevel >= LZ4HC.CLEVEL_MIN;
            e._independent = prefs.Independent;
            e._blockChecksum = prefs.BlockChecksum;
            e._acceleration = LevelToAcceleration(prefs.CompressionLevel);
            e._fastTable = fastTable;
            e._dictionary = prefs.Dictionary;
            if (e._dictionary != null && e._hc)
            {
                throw new NotSupportedException("Dictionaries are not supported yet at HC levels (2 and more).");
            }

            // linked blocks with a dictionary (of 8 bytes at least : a smaller one is ignored) : see CompressBlock
            e._dictionaryPending = !e._independent && e._dictionary != null && !e._hc && e._dictionary.Fast.Size > 0;
            if (e._hc)
            {
                if (workspace != null)
                {
                    LZ4HC.BeginFrame(ref e._hcState, workspace, prefs.CompressionLevel, prefs.FavorDecSpeed);
                }
                else
                {
                    LZ4HC.BeginFrame(ref e._hcState, prefs.CompressionLevel, prefs.FavorDecSpeed);
                }
            }
            else if (!e._independent)
            {
                new Span<byte>(fastTable, LZ4Fast.LZ4_HASHTABLESIZE).Clear();
            }

            return e;
        }

        /// <summary>
        /// Linked blocks : frame position from which history must remain in the window to compress the next block,
        /// after a block ending at <paramref name="blockEnd"/>.
        /// </summary>
        public long HistoryStart(long blockEnd)
        {
            if (_independent)
            {
                return blockEnd;
            }

            return _hc ? LZ4HC.HistoryStart(ref _hcState, blockEnd) : Math.Max(0, blockEnd - (64 * 1024));
        }

        /// <summary>
        /// LZ4F_makeBlock() : compresses the block at frame position <paramref name="blockPos"/> (<paramref name="blockSize"/> bytes)
        /// of <paramref name="window"/>, which holds the frame from position <paramref name="windowPos"/>
        /// (from <see cref="HistoryStart"/> of the previous block, at most), into its block header and optional checksum.
        /// The block is stored uncompressed when compression doesn't save space.
        /// Returns the number of bytes written into <paramref name="dst"/>, or -1 if it doesn't fit.
        /// </summary>
        public int CompressBlock(ref byte window, long windowPos, long blockPos, int blockSize, Span<byte> dst)
        {
            int crcSize = _blockChecksum ? BlockChecksumSize : 0;
            int overhead = BlockHeaderSize + crcSize;
            if (dst.Length <= overhead)
            {
                return -1;
            }

            int cCapacity = blockSize > 1 ? blockSize - 1 : 1;
            if (dst.Length - overhead < cCapacity)
            {
                cCapacity = dst.Length - overhead;
            }

            ref byte block = ref Unsafe.Add(ref window, (nint)(blockPos - windowPos));
            ref byte cDst = ref dst[BlockHeaderSize];
            int cSize;
            if (_hc)
            {
                cSize = _independent
                    ? LZ4HC.CompressIndependentBlock(ref _hcState, ref block, ref cDst, blockSize, cCapacity)
                    : LZ4HC.CompressLinkedBlock(ref _hcState, ref window, windowPos, blockPos, ref cDst, blockSize, cCapacity);
            }
            else if (_independent)
            {
                cSize = _dictionary is null
                    ? LZ4Fast.Compress(ref block, ref cDst, blockSize, cCapacity, _acceleration)
                    : LZ4Fast.CompressIndependentUsingDict((uint*)_fastTable, ref block, ref cDst, blockSize, cCapacity, _acceleration,
                        _dictionary.Fast, _dictionary.Span);
            }
            else if (_dictionaryPending)
            {
                // first block : the dictionary's table, extDict mode ; the frame starts at index 64 KB
                _dictionaryPending = false;
                _fastShift = blockPos - LZ4Fast.LinkedDictIndex;
                cSize = LZ4Fast.CompressFirstLinkedUsingDict((uint*)_fastTable, ref block, ref cDst, blockSize, cCapacity, _acceleration,
                    _dictionary!.Fast, _dictionary.Span);
            }
            else
            {
                // LZ4_renormDictT() : indexes stay below 2 GB
                _fastShift += LZ4Fast.RenormDictT(_fastTable, (uint)(blockPos - _fastShift), blockSize);
                long basePos = Math.Max(windowPos, _fastShift);
                cSize = LZ4Fast.CompressLinkedBlock(_fastTable, ref Unsafe.Add(ref window, (nint)(basePos - windowPos)),
                    (uint)(basePos - _fastShift), (int)(blockPos - _fastShift), ref cDst, blockSize, cCapacity, _acceleration);
            }

            if (cSize == 0 || cSize >= blockSize)
            {
                if (dst.Length - overhead < blockSize)
                {
                    return -1;
                }

                cSize = blockSize;
                BinaryPrimitives.WriteUInt32LittleEndian(dst, (uint)cSize | BlockUncompressedFlag);
                MemoryMarshal.CreateReadOnlySpan(ref block, blockSize).CopyTo(dst.Slice(BlockHeaderSize));
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(dst, (uint)cSize);
            }

            if (_blockChecksum)
            {
                uint crc32 = XxHash32.HashToUInt32(dst.Slice(BlockHeaderSize, cSize), 0);   // checksum of compressed data
                BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(BlockHeaderSize + cSize), crc32);
            }

            return BlockHeaderSize + cSize + crcSize;
        }
    }
}