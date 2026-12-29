using System.Buffers.Binary;
using UotanStudio.Diagnostics;

namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsInode
{
    internal const int CompactSize = 32;

    internal const int ExtendedSize = 64;

    internal const ushort DataLayoutMask = 0x7 << 1;

    internal const int DataLayoutShift = 1;

    internal const ushort DataLayoutFlat = 0;

    internal const ushort DataLayoutCompressed = 1 << 1;

    internal const ushort DataLayoutInline = 2 << 1;

    internal const ushort DataLayoutCompactIndexes = 3 << 1;

    internal const ushort DataLayoutChunkBased = 4 << 1;

    internal const ushort FlagExtended = 1;

    internal const int DataLayoutBits = 3;

    internal const ushort AdviseBitNlinkOneOrDotOmitted = 1 << 4;

    internal const ushort AdviseAll = (AdviseBitNlinkOneOrDotOmitted << 1) - 1;

    internal const ushort ChunkFormatBlkBitsMask = 0x001F;

    internal const ushort ChunkFormatIndexes = 0x0020;

    internal const ushort ChunkFormat48Bit = 0x0040;

    internal const ushort ChunkFormatAll = (ChunkFormat48Bit << 1) - 1;

    internal const int ChunkIndexEntrySize = 8;

    internal const int BlockMapEntrySize = 4;

    internal const ushort ModeTypeMask = 0xF000;

    internal const ushort ModeDirectory = 0x4000;

    internal const ushort ModeRegularFile = 0x8000;

    internal const ushort ModeSymlink = 0xA000;

    internal const ushort ModeCharacterDevice = 0x2000;

    internal const ushort ModeBlockDevice = 0x6000;

    internal const ushort ModeFifo = 0x1000;

    internal const ushort ModeSocket = 0xC000;

    internal const byte FileTypeUnknown = 0;

    internal const byte FileTypeRegularFile = 1;

    internal const byte FileTypeDirectory = 2;

    internal const byte FileTypeCharacterDevice = 3;

    internal const byte FileTypeBlockDevice = 4;

    internal const byte FileTypeFifo = 5;

    internal const byte FileTypeSocket = 6;

    internal const byte FileTypeSymlink = 7;

    internal ErofsInode? Parent { get; set; }

    internal List<ErofsInode> Children { get; } = [];

    internal List<string> ChildEntryNames { get; } = [];

    internal string Name { get; set; } = string.Empty;

    internal string? SourcePath { get; set; }

    internal uint DeviceId { get; set; }

    internal ErofsInodeLayer Layer { get; init; } = ErofsInodeLayer.Source;

    internal ulong Nid { get; set; }

    internal ushort IFormat { get; set; }

    internal ErofsDataLayout DataLayout { get; set; }

    internal ErofsIdata Idata { get; set; } = new ErofsFlatIdata();

    internal ulong Size { get; set; }

    internal uint Uid { get; set; }

    internal uint Gid { get; set; }

    internal uint Ino { get; set; }

    internal uint Generation { get; set; }

    internal ulong CTime { get; set; }

    internal uint CTimeNsec { get; set; }

    internal ulong Nlink { get; set; } = 1;

    internal ushort Mode { get; set; }

    internal ushort XattrICount { get; set; }

    internal int InodeISize { get; set; }

    internal int XattrISize { get; set; }

    internal int ExtentISize { get; set; }

    internal bool InMetabox { get; set; }

    internal bool DotOmitted { get; set; }

    internal bool AllowNlinkOneBit { get; set; }

    internal ushort ZAdvise { get; set; }

    internal byte ZAlgorithmTypeHead1 { get; set; }

    internal byte ZAlgorithmTypeHead2 { get; set; }

    internal byte ZLclusterBits { get; set; }

    internal byte ZPhysicalClusterBlks { get; set; }

    internal ulong ZExtents { get; set; }

    internal long FragmentOff { get; set; }

    internal bool IsExtended => (IFormat & FlagExtended) != 0;

    internal int OnDiskSize => IsExtended ? ExtendedSize : CompactSize;

    internal int InlineDataOffset => OnDiskSize + XattrISize;

    internal bool IsDirectory
    {
        get => (Mode & ModeTypeMask) == ModeDirectory;
        set => SetTypeNibble(ModeDirectory, value);
    }

    internal bool IsRegularFile => (Mode & ModeTypeMask) == ModeRegularFile;

    internal bool IsSymlink
    {
        get => (Mode & ModeTypeMask) == ModeSymlink;
        set => SetTypeNibble(ModeSymlink, value);
    }

    internal bool IsDevice
    {
        get => (Mode & ModeTypeMask) is ModeCharacterDevice or ModeBlockDevice or ModeFifo or ModeSocket;
        set
        {
            if (value)
            {
                var recorded = (ushort)(DeviceMode & ModeTypeMask);
                Mode = (ushort)((Mode & ~ModeTypeMask) | (recorded != 0 ? recorded : ModeCharacterDevice));
            }
            else if (IsDevice)
            {
                Mode = (ushort)(Mode & ~ModeTypeMask);
            }
        }
    }

    internal bool IsCharacterDevice => (Mode & ModeTypeMask) == ModeCharacterDevice;

    internal bool IsBlockDevice => (Mode & ModeTypeMask) == ModeBlockDevice;

    internal bool IsFifo => (Mode & ModeTypeMask) == ModeFifo;

    internal bool IsSocket => (Mode & ModeTypeMask) == ModeSocket;

    internal byte FileType
    {
        get
        {
            if (IsRegularFile) return FileTypeRegularFile;
            if (IsDirectory) return FileTypeDirectory;
            if (IsSymlink) return FileTypeSymlink;
            if (IsCharacterDevice) return FileTypeCharacterDevice;
            if (IsBlockDevice) return FileTypeBlockDevice;
            if (IsFifo) return FileTypeFifo;
            if (IsSocket) return FileTypeSocket;
            return FileTypeUnknown;
        }
    }

    internal bool IsCompressed => DataLayout is ErofsDataLayout.Compressed or ErofsDataLayout.CompactIndexes;

    internal bool NlinkIsOne => (IFormat & AdviseBitNlinkOneOrDotOmitted) != 0 && !IsDirectory;

    internal ushort ChunkFormat => Idata is ErofsChunkIdata chunk ? chunk.ChunkFormat : (ushort)0;

    internal int ChunkFormatBlkBits => ChunkFormat & ChunkFormatBlkBitsMask;

    internal bool UsesChunkIndexes => (ChunkFormat & ChunkFormatIndexes) != 0;

    internal bool Chunk48Bit => (ChunkFormat & ChunkFormat48Bit) != 0;

    internal ulong OriginalInode { get; set; }

    internal string FullPath { get; set; } = string.Empty;

    internal string SymlinkTarget { get; set; } = string.Empty;

    internal long MetaOffset { get; set; }

    internal byte[] InlineData { get; set; } = [];

    internal long DirBlocks { get; set; }

    internal long DirPayloadSize { get; set; }

    internal bool DirectoryInline { get; set; }

    internal long DirBlockAddr { get; set; } = -1;

    internal long FlatBlockAddr { get; set; } = -1;

    internal long FlatBlocks { get; set; }

    internal ErofsOptions? CompressionOptions { get; set; }

    internal ErofsInode? SourceInode { get; set; }

    internal bool SourceCompressed { get; set; }

    internal ErofsCompressionAlgorithm SourceAlgorithm { get; set; }

    internal ErofsFragmentShape SourceFragmentShape { get; set; }

    internal bool SourceIFormatRecorded { get; set; }

    internal ErofsInodeMetadataCreationType? MetadataCreationType { get; set; }

    internal ErofsCompressionAlgorithm? SecondaryAlgorithm { get; set; }

    internal byte[] XattrIbody { get; set; } = [];

    internal List<(byte BaseIndex, string Infix)>? XattrPrefixes { get; set; }

    internal List<ErofsXattrEntry>? XattrEntries { get; set; }

    internal int SharedXattrId { get; set; } = -1;

    internal ushort DeviceMode { get; set; }

    internal uint DeviceRdev { get; set; }

    internal ushort ModeOverride { get; set; }

    internal bool HasModeOverride { get; set; }

    internal bool RequiresExtendedTime { get; set; }

    internal ErofsInodeFormat InodeFormat { get; set; }

    internal long FragmentOffset { get; set; } = -1;

    internal bool IsFragment { get; set; }

    internal bool TailFragment { get; set; }

    internal byte[]? ContentHash { get; set; }

    internal ErofsInode? DedupSource { get; set; }

    internal bool IsPacked { get; set; }

    internal List<ErofsPackedFragment>? PackedFragments { get; set; }

    internal bool IsMetaboxResident { get; set; }

    internal bool IsMetaboxContainer { get; set; }

    internal long MetaboxSlot { get; set; } = -1;

    internal ErofsPclusterPlan[]? Pclusters
    {
        get => CompressedState?.Pclusters;
        set
        {
            if (value is null && Idata is not ErofsCompressedIdata)
            {
                return;
            }

            EnsureCompressedState().Pclusters = value;
        }
    }

    internal uint CompressedBlocks
    {
        get => CompressedState?.Blocks ?? 0;
        set
        {
            if (value == 0 && Idata is not ErofsCompressedIdata)
            {
                return;
            }

            EnsureCompressedState().Blocks = value;
        }
    }

    internal uint ClusterCount
    {
        get => CompressedState?.ClusterCount ?? 0;
        set
        {
            if (value == 0 && Idata is not ErofsCompressedIdata)
            {
                return;
            }

            EnsureCompressedState().ClusterCount = value;
        }
    }

    internal int LogicalClusterSize
    {
        get => CompressedState?.LogicalClusterSize ?? 0;
        set
        {
            if (value == 0 && Idata is not ErofsCompressedIdata)
            {
                return;
            }

            EnsureCompressedState().LogicalClusterSize = value;
        }
    }

    internal bool CompactedIndexes
    {
        get => CompressedState?.CompactedIndexes ?? false;
        set
        {
            if (value)
            {
                EnsureCompressedState().CompactedIndexes = true;
                DataLayout = ErofsDataLayout.CompactIndexes;
            }
            else if (CompressedState is { } compressed)
            {
                compressed.CompactedIndexes = false;
                DataLayout = ErofsDataLayout.Compressed;
            }
        }
    }

    internal bool InterlacedPlainPclusters
    {
        get => CompressedState?.InterlacedPlainPclusters ?? false;
        set
        {
            if (value)
            {
                EnsureCompressedState().InterlacedPlainPclusters = true;
            }
            else if (CompressedState is { } compressed)
            {
                compressed.InterlacedPlainPclusters = false;
            }
        }
    }

    internal bool BigPcluster
    {
        get => CompressedState?.BigPcluster ?? false;
        set
        {
            if (value)
            {
                EnsureCompressedState().BigPcluster = true;
            }
            else if (CompressedState is { } compressed)
            {
                compressed.BigPcluster = false;
            }
        }
    }

    internal bool InlineCompressedTail
    {
        get => CompressedState?.InlineCompressedTail ?? false;
        set
        {
            if (value)
            {
                EnsureCompressedState().InlineCompressedTail = true;
            }
            else if (CompressedState is { } compressed)
            {
                compressed.InlineCompressedTail = false;
            }
        }
    }

    internal bool Compacted2B
    {
        get => CompressedState?.Compiled2B ?? false;
        set
        {
            if (value)
            {
                EnsureCompressedState().Compiled2B = true;
            }
            else if (CompressedState is { } compressed)
            {
                compressed.Compiled2B = false;
            }
        }
    }

    internal ulong[]? ChunkIndex
    {
        get => ChunkState?.ChunkIndex;
        set
        {
            if (value is null && Idata is not ErofsChunkIdata)
            {
                return;
            }

            EnsureChunkState().ChunkIndex = value;
        }
    }

    private ErofsCompressedIdata? CompressedState => Idata.Value as ErofsCompressedIdata;

    private ErofsChunkIdata? ChunkState => Idata.Value as ErofsChunkIdata;

    private ErofsCompressedIdata EnsureCompressedState()
    {
        if (Idata is ErofsCompressedIdata compressed)
        {
            return compressed;
        }

        var created = new ErofsCompressedIdata
        {
            CompactedIndexes = DataLayout == ErofsDataLayout.CompactIndexes,
        };
        Idata = created;
        DataLayout = created.CompactedIndexes ? ErofsDataLayout.CompactIndexes : ErofsDataLayout.Compressed;
        return created;
    }

    private ErofsChunkIdata EnsureChunkState()
    {
        if (Idata is ErofsChunkIdata chunk)
        {
            return chunk;
        }

        var created = new ErofsChunkIdata();
        Idata = created;
        DataLayout = ErofsDataLayout.ChunkBased;
        return created;
    }

    internal bool HasConsistentDatalayout => Idata switch
    {
        ErofsFlatIdata => DataLayout is ErofsDataLayout.Flat or ErofsDataLayout.Inline,
        ErofsCompressedIdata compressed => DataLayout is ErofsDataLayout.Compressed or ErofsDataLayout.CompactIndexes
            && compressed.CompactedIndexes == (DataLayout == ErofsDataLayout.CompactIndexes),
        ErofsChunkIdata => DataLayout == ErofsDataLayout.ChunkBased,
        _ => false,
    };

    private ushort ComposeFormat()
        => (ushort)((IFormat & ~DataLayoutMask) | (ushort)((byte)DataLayout << DataLayoutShift));
    private void SetTypeNibble(ushort type, bool value)
    {
        if (value)
        {
            Mode = (ushort)((Mode & ~ModeTypeMask) | type);
        }
        else if ((Mode & ModeTypeMask) == type)
        {
            Mode = (ushort)(Mode & ~ModeTypeMask);
        }
    }

    /// <summary>
    /// Decodes one inode record into the unified model, deriving the addressing state from the decoded
    /// data layout. The block size shift is needed for the flat block span and for the absolute logical
    /// cluster size the map header stores relative to the block size.
    /// <para>把一条 inode 记录解码为统一模型，并从解码出的数据布局导出寻址状态。块大小位移用于平坦块跨度，
    /// 以及映射头相对块大小存储的绝对逻辑簇大小。</para>
    /// </summary>
    /// <param name="data">Inode bytes beginning with the two-byte little-endian <c>i_format</c> word; the
    /// extended layout needs <see cref="ExtendedSize"/> bytes and the compact layout
    /// <see cref="CompactSize"/>. <para>起始于 2 字节小端 <c>i_format</c> 字的 inode 字节；扩展布局需要
    /// <see cref="ExtendedSize"/> 字节，紧凑布局需要 <see cref="CompactSize"/> 字节。</para></param>
    /// <param name="nid">Inode number of the record, which the record itself does not store.
    /// <para>该记录的 inode 编号，记录本身不存储它。</para></param>
    /// <param name="blockSizeBits">Log2 of the filesystem block size.
    /// <para>文件系统块大小的 log2。</para></param>
    /// <param name="inMetabox">Whether the caller located the record in the METABOX area.
    /// <para>调用方是否在 METABOX 区定位到该记录。</para></param>
    /// <returns>The decoded inode with its flat, compressed or chunk-based addressing state.
    /// <para>解码得到的 inode，携带平坦、压缩或 chunk-based 寻址状态。</para></returns>
    /// <remarks>A flat-inline inode carries no data block address, and a 48bit source leaves the null-address
    /// high half (<c>0xFFFF</c>) in <c>i_nb</c>; that field is unused by the layout, so a nonzero value is only
    /// rejected for layouts that really address data blocks. <para>flat-inline inode 不携带数据块地址，48bit 源会在
    /// <c>i_nb</c> 中留下空地址的高半部（<c>0xFFFF</c>）；该字段在此布局中不使用，因此只有真正以块地址寻址数据的布局
    /// 才会拒绝非零值。</para></remarks>
    /// <exception cref="FormatException">The region is too short, raises undefined <c>i_format</c> bits, or
    /// carries a nonzero <c>i_nb</c> upper address half outside the 32-bit block window this reader models
    /// on a layout that uses block addresses.
    /// <para>区域过短、置有未定义的 <c>i_format</c> 位，或在使用块地址的布局上携带非零的 <c>i_nb</c> 地址高半部、
    /// 超出本读取器所建模的 32 位块窗口。</para></exception>
    internal static ErofsInode FromBytes(ReadOnlySpan<byte> data, ulong nid, int blockSizeBits, bool inMetabox = false)
    {
        if (data.Length < 2)
        {
            throw ErrorCodeTag.Tag(new FormatException("Inode region too short."), FirmwareErrorCodes.FileSystemCorrupted);
        }

        uint rawAddressField;

        var format = BinaryPrimitives.ReadUInt16LittleEndian(data);
        if ((format & ~AdviseAll) != 0)
        {
            throw new FormatException($"EROFS inode uses undefined i_format bits 0x{format & ~AdviseAll:X4}.");
        }

        var mode = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        var isDirectory = (mode & ModeTypeMask) == ModeDirectory;
        var datalayout = (ErofsDataLayout)((format & DataLayoutMask) >> DataLayoutShift);
        var storesWideAddress = (format & FlagExtended) != 0
            || (format & AdviseBitNlinkOneOrDotOmitted) != 0 && !isDirectory;
        var wideAddressHighHalf = storesWideAddress && data.Length >= 8
            ? BinaryPrimitives.ReadUInt16LittleEndian(data[6..])
            : (ushort)0;

        if (wideAddressHighHalf != 0 && datalayout != ErofsDataLayout.Inline)
        {
            throw new FormatException(
                $"EROFS inode i_nb 0x{wideAddressHighHalf:X4} extends the address past the 32-bit block window this reader models.");
        }

        var inode = new ErofsInode
        {
            Nid = nid,
            IFormat = format,
            DataLayout = datalayout,
            XattrICount = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]),
            Mode = mode,
            InMetabox = inMetabox,
        };

        if ((format & FlagExtended) != 0)
        {
            if (data.Length < ExtendedSize)
            {
                throw new FormatException($"Extended inode region too short: {data.Length} bytes.");
            }

            inode.InodeISize = ExtendedSize;
            inode.Size = BinaryPrimitives.ReadUInt64LittleEndian(data[8..]);
            rawAddressField = ReadAddressField(data);
            inode.Ino = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
            inode.Uid = BinaryPrimitives.ReadUInt32LittleEndian(data[24..]);
            inode.Gid = BinaryPrimitives.ReadUInt32LittleEndian(data[28..]);
            inode.CTime = BinaryPrimitives.ReadUInt64LittleEndian(data[32..]);
            inode.CTimeNsec = BinaryPrimitives.ReadUInt32LittleEndian(data[40..]);
            inode.Nlink = BinaryPrimitives.ReadUInt32LittleEndian(data[44..]);
        }
        else
        {
            if (data.Length < CompactSize)
            {
                throw new FormatException($"Compact inode region too short: {data.Length} bytes.");
            }

            inode.InodeISize = CompactSize;
            var narrowLinkCount = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
            var nlinkIsOne = (format & AdviseBitNlinkOneOrDotOmitted) != 0 && !isDirectory;
            inode.Nlink = nlinkIsOne ? 1u : narrowLinkCount;
            inode.Size = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
            inode.Generation = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
            rawAddressField = ReadAddressField(data);
            inode.Ino = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
            inode.Uid = BinaryPrimitives.ReadUInt16LittleEndian(data[24..]);
            inode.Gid = BinaryPrimitives.ReadUInt16LittleEndian(data[26..]);
        }

        inode.XattrISize = inode.XattrICount == 0 ? 0 : 12 + 4 * (inode.XattrICount - 1);
        inode.SourceIFormatRecorded = true;
        inode.DotOmitted = (inode.Mode & ModeTypeMask) == ModeDirectory
            && (format & AdviseBitNlinkOneOrDotOmitted) != 0;
        inode.Idata = CreateIdataForLayout(inode.DataLayout, rawAddressField, inode.Size, blockSizeBits);
        return inode;
    }

    /// <summary>
    /// Creates the addressing state an inode with the given data layout carries, so callers that decode
    /// or convert records share one mapping from layout to the <c>u</c> interpretation.
    /// <para>创建给定数据布局的 inode 所携带的寻址状态，使解码或转换记录的调用方共用同一份
    /// 由布局到 <c>u</c> 解释的映射。</para>
    /// </summary>
    /// <param name="layout">Decoded data layout. <para>解码后的数据布局。</para></param>
    /// <param name="addressField">Raw value stored in the four-byte <c>u</c> field.
    /// <para><c>u</c> 四字节字段中存放的原始值。</para></param>
    /// <param name="size">File size in bytes, used to derive the flat block span.
    /// <para>文件字节大小，用于导出平坦块跨度。</para></param>
    /// <param name="blockSizeBits">Log2 of the filesystem block size.
    /// <para>文件系统块大小的 log2。</para></param>
    /// <returns>The flat, compressed or chunk-based addressing state.
    /// <para>平坦、压缩或 chunk-based 寻址状态。</para></returns>
    internal static ErofsIdata CreateIdataForLayout(ErofsDataLayout layout, uint addressField, ulong size, int blockSizeBits)
    {
        switch (layout)
        {
            case ErofsDataLayout.Compressed:
            case ErofsDataLayout.CompactIndexes:
                return new ErofsCompressedIdata { Blocks = addressField };
            case ErofsDataLayout.ChunkBased:
                return new ErofsChunkIdata { ChunkFormat = (ushort)addressField };
            default:
                var blockSize = 1UL << blockSizeBits;
                var blocks = layout == ErofsDataLayout.Inline
                    ? size / blockSize
                    : (size + blockSize - 1) / blockSize;
                return new ErofsFlatIdata
                {
                    BlockAddress = addressField,
                    Blocks = (uint)Math.Min(blocks, uint.MaxValue),
                };
        }
    }

    /// <summary>
    /// Returns the value the addressing state stores back into the four-byte <c>u</c> field.
    /// <para>返回寻址状态写回 <c>u</c> 四字节字段的值。</para>
    /// </summary>
    /// <returns>The block address, compressed block count or chunk format word.
    /// <para>块地址、压缩块数量或 chunk 格式字。</para></returns>
    internal uint AddressField() => Idata switch
    {
        ErofsFlatIdata flat => flat.BlockAddress,
        ErofsCompressedIdata compressed => compressed.Blocks,
        ErofsChunkIdata chunk => chunk.ChunkFormat,
        _ => 0,
    };

    /// <summary>
    /// Writes the on-disk fields into a buffer of at least <see cref="OnDiskSize"/> bytes, selecting the
    /// compact or extended record from <see cref="IFormat"/> exactly as the reader selected it.
    /// <para>把磁盘字段写入至少 <see cref="OnDiskSize"/> 字节的缓冲区，按读取方选择的同一依据从
    /// <see cref="IFormat"/> 选定紧凑或扩展记录。</para>
    /// </summary>
    /// <param name="destination">Destination span of at least <see cref="OnDiskSize"/> bytes; the span is
    /// cleared before the record is written little-endian.
    /// <para>至少 <see cref="OnDiskSize"/> 字节的目标区间；写入小端记录前先整体清零。</para></param>
    /// <exception cref="ArgumentException">The destination is smaller than the record.
    /// <para>目标区间小于记录大小。</para></exception>
    internal void WriteTo(Span<byte> destination)
    {
        if (destination.Length < OnDiskSize)
        {
            throw new ArgumentException("Inode destination buffer is too small.", nameof(destination));
        }

        destination.Clear();
        if (IsExtended)
        {
            WriteExtended(destination);
            return;
        }

        WriteCompact(destination);
    }

    /// <summary>
    /// Decodes the <c>z_erofs_map_header</c> that follows the inode record and stores it in the
    /// <c>Z*</c> fields, expanding a compressed inode's addressing state with the index-form flags.
    /// <para>解码 inode 记录之后的 <c>z_erofs_map_header</c> 并存入 <c>Z*</c> 字段，同时用索引形态标志
    /// 扩充压缩 inode 的寻址状态。</para>
    /// </summary>
    /// <param name="headerBytes">Raw map-header bytes, at least eight bytes.
    /// <para>原始映射头字节，至少 8 字节。</para></param>
    /// <param name="blockSizeBits">Log2 of the filesystem block size, needed to make the stored logical
    /// cluster nibble absolute. <para>文件系统块大小的 log2，用于把存储的逻辑簇半字节还原为绝对值。</para></param>
    /// <exception cref="FormatException">The header region is too short.
    /// <para>映射头区域过短。</para></exception>
    internal void AttachMapHeader(ReadOnlySpan<byte> headerBytes, int blockSizeBits)
    {
        var header = ZErofsMapHeader.FromBytes(headerBytes);
        ZAdvise = header.Advise;
        ZLclusterBits = (byte)(blockSizeBits + (header.ClusterBits & ZErofsMapHeader.LclusterBitsMask));

        if (header.IsFragmentInode)
        {
            ZAdvise = ZErofsMapHeader.AdviseFragmentPcluster;
            FragmentOff = (long)(BinaryPrimitives.ReadUInt64LittleEndian(headerBytes) & ~(1UL << 63));
            return;
        }

        if (DataLayout == ErofsDataLayout.Compressed && header.HasExtents)
        {
            ZExtents = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes)
                | ((ulong)header.ExtentsHi << 32);
            if (Idata is ErofsCompressedIdata extents)
            {
                extents.HasExtents = true;
                extents.ExtentRecordSize = 4 << ((header.Advise >> ZErofsMapHeader.ExtRecSizeBit)
                    & ZErofsMapHeader.ExtRecSizeMask);
                extents.ExtentCount = ZExtents;
            }

            return;
        }

        ZAlgorithmTypeHead1 = (byte)(header.AlgorithmType & ZErofsMapHeader.AlgorithmTypeMask);
        ZAlgorithmTypeHead2 = (byte)((header.AlgorithmType >> 4) & ZErofsMapHeader.AlgorithmTypeMask);
        if (header.HasFragmentPcluster)
        {
            FragmentOff = header.FragmentOff;
        }

        if (Idata is ErofsCompressedIdata compressed)
        {
            compressed.CompactedIndexes = DataLayout == ErofsDataLayout.CompactIndexes;
            compressed.Compiled2B = compressed.CompactedIndexes && header.HasCompacted2B;
            if (compressed.CompactedIndexes && header.HasBigPcluster1 != header.HasBigPcluster2)
            {
                throw new FileSystemCorruptedException(
                    $"EROFS compact-index inode declares inconsistent big-pcluster heads at nid {Nid}.");
            }

            compressed.BigPcluster = header.HasBigPcluster1 || header.HasBigPcluster2;
            compressed.InlineCompressedTail = header.HasInlinePcluster;
        }
    }

    /// <summary>
    /// Decodes a chunk index table into <see cref="ErofsChunkIdata.ChunkIndex"/>; the entry width is
    /// taken from the chunk format word, so the caller only supplies the bytes that follow the aligned
    /// index start. <para>把 chunk 索引表解码进 <see cref="ErofsChunkIdata.ChunkIndex"/>；表项宽度取自
    /// chunk 格式字，因此调用方只需提供对齐索引起点之后的字节。</para>
    /// </summary>
    /// <param name="indexTable">Index table bytes; a trailing partial entry is ignored.
    /// <para>索引表字节；末尾不完整的表项被忽略。</para></param>
    /// <exception cref="InvalidOperationException">The inode does not carry chunk-based addressing.
    /// <para>该 inode 不携带 chunk-based 寻址。</para></exception>
    internal void AttachChunkIndex(ReadOnlySpan<byte> indexTable)
    {
        if (Idata is not ErofsChunkIdata chunk)
        {
            throw new InvalidOperationException("Chunk index table attached to a non-chunk inode.");
        }

        var wide = UsesChunkIndexes;
        var entrySize = wide ? ChunkIndexEntrySize : BlockMapEntrySize;
        var count = indexTable.Length / entrySize;
        var entries = new ulong[count];
        for (var i = 0; i < count; i++)
        {
            var slot = indexTable.Slice(i * entrySize, entrySize);
            var start = wide
                ? (ulong)BinaryPrimitives.ReadUInt32LittleEndian(slot[4..])
                    | ((ulong)BinaryPrimitives.ReadUInt16LittleEndian(slot) << 32)
                : BinaryPrimitives.ReadUInt32LittleEndian(slot);
            entries[i] = start;
        }

        chunk.ChunkIndex = entries;
    }

    /// <summary>
    /// Returns a shallow copy of this node, used where an edit plan overlays a different timestamp on a
    /// source strategy that is shared with other nodes: the overlay must not rewrite the shared instance
    /// the source dictionaries still hand out.
    /// <para>返回该节点的浅拷贝，用于编辑计划在与其他节点共享的源策略上覆盖不同时间戳的场合：覆盖不得改写
    /// 源字典仍会分发的共享实例。</para>
    /// </summary>
    /// <returns>A copy carrying the same field values and the same child list reference.
    /// <para>携带相同字段值与相同子列表引用的副本。</para></returns>
    internal ErofsInode Clone() => (ErofsInode)MemberwiseClone();

    private static uint ReadAddressField(ReadOnlySpan<byte> data)
        => BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);

    private void WriteCompact(Span<byte> destination)
    {
        var nlinkOneBit = AllowNlinkOneBit && !IsDirectory && Nlink == 1;
        if (nlinkOneBit)
        {
            IFormat |= AdviseBitNlinkOneOrDotOmitted;
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination, ComposeFormat());
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], XattrICount);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], Mode);

        var narrowLinkCount = nlinkOneBit ? (ushort)0 : (ushort)Math.Min(Nlink, ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..], narrowLinkCount);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], (uint)Math.Min(Size, uint.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(destination[12..], Generation);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..], AddressField());
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..], Ino);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[24..], (ushort)Math.Min(Uid, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16LittleEndian(destination[26..], (ushort)Math.Min(Gid, ushort.MaxValue));
    }

    private void WriteExtended(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination, ComposeFormat());
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], XattrICount);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], Mode);

        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], Size);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..], AddressField());
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..], Ino);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[24..], Uid);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[28..], Gid);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[32..], CTime);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[40..], CTimeNsec);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[44..], (uint)Math.Min(Nlink, uint.MaxValue));
    }

    private uint RawAddressField() => Idata switch
    {
        ErofsFlatIdata flat => flat.BlockAddress,
        ErofsCompressedIdata compressed => compressed.Blocks,
        ErofsChunkIdata chunk => chunk.ChunkFormat,
        _ => 0,
    };
}