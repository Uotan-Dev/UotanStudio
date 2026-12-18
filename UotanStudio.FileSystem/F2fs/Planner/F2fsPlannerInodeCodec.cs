using System.Buffers.Binary;
namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Builds and writes F2FS inode node pages, including extra attribute sizing and checksum fields.
/// <para>构造并写入 F2FS inode 节点页，含扩展属性尺寸与校验和字段。</para>
/// </summary>
internal static class F2fsPlannerInodeCodec
{
    /// <summary>
    /// Computes the extra inode attribute size: 4 bytes for flexible inline xattrs alone, 8 with project quota, 12 with inode checksum, 24 with crtime and 36 with compression.
    /// <para>计算 inode 扩展属性尺寸：仅弹性内联 xattr 为 4 字节，带 project quota 为 8，带 inode checksum 为 12，带 crtime 为 24，带压缩为 36。</para>
    /// </summary>
    internal static ushort CalcExtraIsize(F2fsPlannerFeature features)
    {
        var size = F2fsPlannerConstants.InodeProjIdOffset;
        if ((features & F2fsPlannerFeature.FlexibleInlineXattr) != 0)
        {
            size = F2fsPlannerConstants.InodeProjIdOffset;
        }

        if ((features & F2fsPlannerFeature.ProjectQuota) != 0)
        {
            size = F2fsPlannerConstants.InodeChecksumOffset;
        }

        if ((features & F2fsPlannerFeature.InodeChecksum) != 0)
        {
            size = F2fsPlannerConstants.InodeCrtimeOffset;
        }

        if ((features & F2fsPlannerFeature.InodeCrtime) != 0)
        {
            size = F2fsPlannerConstants.InodeComprBlocksOffset;
        }

        if ((features & F2fsPlannerFeature.Compression) != 0)
        {
            size = F2fsPlannerConstants.InodeExtraEndOffset;
        }

        return (ushort)(size - F2fsPlannerConstants.ExtraIsizeOffset);
    }

    /// <summary>Reads the extra-isize field in bytes, or zero when the inline flag omits it. <para>读取以字节计的 extra-isize 字段；内联标志未置位时为 0。</para></summary>
    internal static ushort GetExtraIsize(ReadOnlySpan<byte> node)
        => (node[3] & F2fsPlannerConstants.InlineExtraAttr) != 0 ? BinaryPrimitives.ReadUInt16LittleEndian(node[F2fsPlannerConstants.ExtraIsizeOffset..]) : (ushort)0;

    /// <summary>Byte offset of the first file block address (<c>i_addr[get_extra_isize(node)]</c>). <para>首个文件块地址的字节偏移（<c>i_addr[get_extra_isize(node)]</c>）。</para></summary>
    internal static int FirstAddressOffset(ReadOnlySpan<byte> node)
        => F2fsPlannerConstants.InodeAddrOffset + GetExtraIsize(node);

    /// <summary>
    /// Initializes a node page as an inode: owner from the layout, format time, mode, directory depth/links, 4096-byte size, two blocks, extra attributes and optional crtime/compression fields.
    /// <para>把节点页初始化为 inode：布局属主、格式化时间、模式、目录深度/链接数、4096 字节大小、两个块、扩展属性及可选 crtime/压缩字段。</para>
    /// </summary>
    internal static void InitializeInode(Span<byte> node, F2fsPlannerLayout layout, uint ino, long mtime, ushort mode)
    {
        if (node.Length < F2fsPlannerConstants.NodeSize)
        {
            throw new ArgumentException("Inode node destination is too small.", nameof(node));
        }

        var page = node[..F2fsPlannerConstants.NodeSize];
        page.Clear();
        var time32 = unchecked((uint)mtime);
        var isDirectory = (mode & 0xF000) == 0x4000;
        BinaryPrimitives.WriteUInt32LittleEndian(page[F2fsPlannerConstants.FooterNidOffset..], ino);
        BinaryPrimitives.WriteUInt32LittleEndian(page[F2fsPlannerConstants.FooterInoOffset..], ino);
        BinaryPrimitives.WriteUInt64LittleEndian(page[F2fsPlannerConstants.FooterCpVersionOffset..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(page[4..], layout.RootUid);
        BinaryPrimitives.WriteUInt32LittleEndian(page[8..], layout.RootGid);
        BinaryPrimitives.WriteUInt64LittleEndian(page[32..], time32);
        BinaryPrimitives.WriteUInt64LittleEndian(page[40..], time32);
        BinaryPrimitives.WriteUInt64LittleEndian(page[48..], time32);
        BinaryPrimitives.WriteUInt32LittleEndian(page[72..], isDirectory ? 1u : 0u);
        BinaryPrimitives.WriteUInt16LittleEndian(page, mode);
        BinaryPrimitives.WriteUInt32LittleEndian(page[12..], isDirectory ? 2u : 1u);
        BinaryPrimitives.WriteUInt64LittleEndian(page[16..], F2fsPlannerConstants.BlockSize);
        BinaryPrimitives.WriteUInt64LittleEndian(page[24..], 2);
        if ((layout.Features & F2fsPlannerFeature.ExtraAttr) != 0)
        {
            page[3] = F2fsPlannerConstants.InlineExtraAttr;
            BinaryPrimitives.WriteUInt16LittleEndian(page[F2fsPlannerConstants.ExtraIsizeOffset..], CalcExtraIsize(layout.Features));
        }

        if ((layout.Features & F2fsPlannerFeature.ProjectQuota) != 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(page[F2fsPlannerConstants.InodeProjIdOffset..], 0);
        }

        if ((layout.Features & F2fsPlannerFeature.InodeCrtime) != 0)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(page[F2fsPlannerConstants.InodeCrtimeOffset..], time32);
            BinaryPrimitives.WriteUInt32LittleEndian(page[380..], 0);
        }

        if ((layout.Features & F2fsPlannerFeature.Compression) != 0)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(page[F2fsPlannerConstants.InodeComprBlocksOffset..], 0);
            page[392] = 0;
            page[393] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(page[394..], 0);
        }
    }

    /// <summary>Writes the footer <c>next_blkaddr</c> field. <para>写入页脚 <c>next_blkaddr</c> 字段。</para></summary>
    internal static void SetNextBlockAddress(Span<byte> node, uint nextBlockAddress)
        => BinaryPrimitives.WriteUInt32LittleEndian(node[F2fsPlannerConstants.FooterNextBlkaddrOffset..], nextBlockAddress);

    /// <summary>Writes the footer tnid and ino fields for a non-inode node. <para>为非 inode 节点写入页脚 nid 与 ino 字段。</para></summary>
    internal static void SetFooterIdentity(Span<byte> node, uint nid, uint ino)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(node[F2fsPlannerConstants.FooterNidOffset..], nid);
        BinaryPrimitives.WriteUInt32LittleEndian(node[F2fsPlannerConstants.FooterInoOffset..], ino);
    }

    /// <summary>
    /// Writes an inode node page, computing and storing the inode checksum when <see cref="F2fsPlannerFeature.InodeChecksum"/> is enabled.
    /// <para>写入 inode 节点页，启用 <see cref="F2fsPlannerFeature.InodeChecksum"/> 时计算并存入 inode 校验和。</para>
    /// </summary>
    internal static void WriteInode(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout, uint blockAddress, Span<byte> node)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(layout);
        if (node.Length < F2fsPlannerConstants.NodeSize)
        {
            throw new ArgumentException("Inode node page is too small.", nameof(node));
        }

        var page = node[..F2fsPlannerConstants.NodeSize];
        if ((layout.Features & F2fsPlannerFeature.InodeChecksum) != 0)
        {
            var checksum = F2fsPlannerChecksum.InodeChecksum(layout.ChecksumSeed, page);
            BinaryPrimitives.WriteUInt32LittleEndian(page[F2fsPlannerConstants.InodeChecksumOffset..], checksum);
        }

        device.WriteBlock(blockAddress, page);
    }
}