using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Serializes the F2FS superblock and writes both copies at blocks 0 and 1.
/// <para>序列化 F2FS 超级块并写入块 0 与 1 的两个副本。</para>
/// </summary>
internal static class F2fsPlannerSuperblockCodec
{
    internal const ushort MajorVersion = 1;

    internal const ushort MinorVersion = 16;

    private const int OffsetMagic = 0;

    private const int OffsetMajorVer = 4;

    private const int OffsetMinorVer = 6;

    private const int OffsetLogSectorsize = 8;

    private const int OffsetLogSectorsPerBlock = 12;

    private const int OffsetLogBlocksize = 16;

    private const int OffsetLogBlocksPerSeg = 20;

    private const int OffsetSegsPerSec = 24;

    private const int OffsetSecsPerZone = 28;

    private const int OffsetChecksumOffset = 32;

    private const int OffsetBlockCount = 36;

    private const int OffsetSectionCount = 44;

    private const int OffsetSegmentCount = 48;

    private const int OffsetSegmentCountCkpt = 52;

    private const int OffsetSegmentCountSit = 56;

    private const int OffsetSegmentCountNat = 60;

    private const int OffsetSegmentCountSsa = 64;

    private const int OffsetSegmentCountMain = 68;

    private const int OffsetSegment0Blkaddr = 72;

    private const int OffsetCpBlkaddr = 76;

    private const int OffsetSitBlkaddr = 80;

    private const int OffsetNatBlkaddr = 84;

    private const int OffsetSsaBlkaddr = 88;

    private const int OffsetMainBlkaddr = 92;

    private const int OffsetRootIno = 96;

    private const int OffsetNodeIno = 100;

    private const int OffsetMetaIno = 104;

    private const int OffsetUuid = 108;

    private const int OffsetVolumeName = 124;

    private const int OffsetExtensionCount = 1148;

    private const int OffsetExtensionList = 1152;

    private const int OffsetCpPayload = 1664;

    private const int OffsetVersion = 1668;

    private const int OffsetInitVersion = 1924;

    private const int OffsetFeature = 2180;

    private const int OffsetEncryptionLevel = 2184;

    private const int OffsetEncryptPasswordSalt = 2185;

    private const int OffsetQuotaInodeNumbers = 2745;

    private const int OffsetHotExtensionCount = 2757;

    private const int OffsetEncoding = 2758;

    private const int OffsetEncodingFlags = 2760;

    private const int OffsetCrc = 3068;

    /// <summary>
    /// Builds the 3072-byte superblock, including the default extension lists, memoized identity, feature word and optional superblock CRC.
    /// <para>构造 3072 字节超级块，包含默认扩展名列表、卷身份、特性字与可选超级块 CRC。</para>
    /// </summary>
    /// <param name="layout">Resolved layout. <para>解析后的布局。</para></param>
    /// <returns>The packed superblock bytes. <para>打包后的超级块字节。</para></returns>
    internal static byte[] BuildSuperblock(F2fsPlannerLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var sb = new byte[F2fsPlannerConstants.SuperblockSize];
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetMagic), F2fsPlannerConstants.SuperblockMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(sb.AsSpan(OffsetMajorVer), MajorVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(sb.AsSpan(OffsetMinorVer), MinorVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetLogSectorsize), 9);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetLogSectorsPerBlock), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetLogBlocksize), 12);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetLogBlocksPerSeg), 9);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegsPerSec), F2fsPlannerConstants.SegmentsPerSection);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSecsPerZone), F2fsPlannerConstants.SectionsPerZone);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetChecksumOffset), layout.ChecksumOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(sb.AsSpan(OffsetBlockCount), layout.BlockCount);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSectionCount), layout.SectionCount);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCount), layout.SegmentCount);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCountCkpt), layout.SegmentCountCkpt);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCountSit), layout.SegmentCountSit);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCountNat), layout.SegmentCountNat);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCountSsa), layout.SegmentCountSsa);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegmentCountMain), layout.SegmentCountMain);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSegment0Blkaddr), layout.Segment0Blkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetCpBlkaddr), layout.CpBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSitBlkaddr), layout.SitBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetNatBlkaddr), layout.NatBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetSsaBlkaddr), layout.SsaBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetMainBlkaddr), layout.MainBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetRootIno), F2fsPlannerConstants.RootIno);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetNodeIno), F2fsPlannerConstants.NodeIno);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetMetaIno), F2fsPlannerConstants.MetaIno);
        layout.Uuid.AsSpan(0, 16).CopyTo(sb.AsSpan(OffsetUuid));
        layout.VolumeNameBytes.AsSpan(0, F2fsPlannerConstants.VolumeNameChars * 2).CopyTo(sb.AsSpan(OffsetVolumeName));
        WriteExtensionLists(sb, layout);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetCpPayload), layout.CpPayload);
        layout.VersionBytes.CopyTo(sb, OffsetVersion);
        layout.VersionBytes.CopyTo(sb, OffsetInitVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetFeature), layout.FeatureWord);
        sb[OffsetEncryptionLevel] = 0;
        sb.AsSpan(OffsetEncryptPasswordSalt, 16).Clear();
        for (var i = 0; i < F2fsPlannerConstants.MaxQuotas; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetQuotaInodeNumbers + i * 4), layout.QuotaInodeNumbers[i]);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(sb.AsSpan(OffsetEncoding), layout.Encoding);
        BinaryPrimitives.WriteUInt16LittleEndian(sb.AsSpan(OffsetEncodingFlags), layout.EncodingFlags);
        if ((layout.Features & F2fsPlannerFeature.SuperblockChecksum) != 0)
        {
            var crc = F2fsPlannerChecksum.Crc32(F2fsPlannerConstants.SuperblockMagic, sb.AsSpan(0, F2fsPlannerConstants.SuperblockChecksumOffset));
            BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(OffsetCrc), crc);
        }

        return sb;
    }

    /// <summary>
    /// Builds the 4096-byte block holding the superblock at byte offset 1024.
    /// <para>构造 4096 字节块，超级块位于块内偏移 1024。</para>
    /// </summary>
    /// <param name="layout">Resolved layout. <para>解析后的布局。</para></param>
    /// <returns>Zero-filled block with the superblock bytes. <para>含超级块字节的零填充块。</para></returns>
    internal static byte[] BuildBlock(F2fsPlannerLayout layout)
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        BuildSuperblock(layout).CopyTo(block, F2fsPlannerConstants.SuperblockOffset);
        return block;
    }

    /// <summary>Writes the superblock block to both block 0 and block 1. <para>把超级块块写入块 0 与块 1。</para></summary>
    /// <param name="device">Target image device. <para>目标镜像设备。</para></param>
    /// <param name="layout">Resolved layout. <para>解析后的布局。</para></param>
    internal static void WriteCopies(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout)
    {
        ArgumentNullException.ThrowIfNull(device);
        var block = BuildBlock(layout);
        device.WriteBlock(0, block);
        device.WriteBlock(1, block);
    }

    private static void WriteExtensionLists(Span<byte> sb, F2fsPlannerLayout layout)
    {
        var hotDefaults = layout.WithAndroid
            ? F2fsPlannerConstants.DefaultAndroidHotExtensions
            : F2fsPlannerConstants.DefaultHotExtensions;
        var extensions = new List<string>(F2fsPlannerConstants.MaxExtensions);
        AppendExtensions(extensions, F2fsPlannerConstants.DefaultMediaExtensions);
        AppendExtensions(extensions, layout.Configuration.ColdExtensions);
        var coldCount = extensions.Count;
        AppendExtensions(extensions, hotDefaults);
        AppendExtensions(extensions, layout.Configuration.HotExtensions);
        if (extensions.Count > F2fsPlannerConstants.MaxExtensions)
        {
            throw new ArgumentException("F2FS extension lists hold at most 64 entries.", nameof(layout));
        }

        for (var index = 0; index < extensions.Count; index++)
        {
            WriteExtension(sb, index, extensions[index]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(sb.Slice(OffsetExtensionCount), (uint)coldCount);
        sb[OffsetHotExtensionCount] = (byte)(extensions.Count - coldCount);
    }

    private static void AppendExtensions(List<string> extensions, IReadOnlyList<string>? additions)
    {
        if (additions is null)
        {
            return;
        }

        foreach (var extension in additions)
        {
            ValidateExtension(extension);
            if (!extensions.Contains(extension, StringComparer.Ordinal))
            {
                extensions.Add(extension);
            }
        }
    }

    private static void ValidateExtension(string extension)
    {
        if (string.IsNullOrEmpty(extension) || extension.IndexOf('\0') >= 0)
        {
            throw new ArgumentException("F2FS extension names must be non-empty and contain no NUL.", nameof(extension));
        }

        if (Encoding.UTF8.GetByteCount(extension) >= F2fsPlannerConstants.ExtensionLength)
        {
            throw new ArgumentException("F2FS extension names must be shorter than 8 UTF-8 bytes.", nameof(extension));
        }
    }

    private static void WriteExtension(Span<byte> sb, int index, string extension)
    {
        var name = Encoding.ASCII.GetBytes(extension);
        if (name.Length > F2fsPlannerConstants.ExtensionLength)
        {
            throw new InvalidOperationException($"Default F2FS extension '{extension}' exceeds {F2fsPlannerConstants.ExtensionLength} bytes.");
        }

        var destination = sb.Slice(OffsetExtensionList + index * F2fsPlannerConstants.ExtensionLength, F2fsPlannerConstants.ExtensionLength);
        destination.Clear();
        name.CopyTo(destination);
    }
}