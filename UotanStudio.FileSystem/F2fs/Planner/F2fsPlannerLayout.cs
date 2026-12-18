namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Curseg allocation types in their numeric order (<c>CURSEG_HOT_DATA</c> through <c>CURSEG_COLD_NODE</c>).
/// <para>按数值顺序排列的 curseg 分配类型（<c>CURSEG_HOT_DATA</c> 到 <c>CURSEG_COLD_NODE</c>）。</para>
/// </summary>
internal enum F2fsPlannerCursegType
{
    HotData = 0,

    WarmData = 1,

    ColdData = 2,

    HotNode = 3,

    WarmNode = 4,

    ColdNode = 5,
}

/// <summary>
/// Resolved F2FS layout: every superblock geometry field, the derived curseg placement, the quota and lost+found inode numbers, the format timestamp and identity bytes.
/// <para>解析后的 F2FS 布局：全部超级块几何字段、推导出的 curseg 位置、quota 与 lost+found inode 号、格式化时间戳与身份字节。</para>
/// </summary>
internal sealed record F2fsPlannerLayout
{
    public required F2fsPlannerConfiguration Configuration { get; init; }

    public required ulong TotalSectors { get; init; }

    public required ulong ImageBytes { get; init; }

    public required ulong BlockCount { get; init; }

    public required long MkfsTime { get; init; }

    public required byte[] Uuid { get; init; }

    public required byte[] VersionBytes { get; init; }

    public required byte[] VolumeNameBytes { get; init; }

    public required F2fsPlannerFeature Features { get; init; }

    public required uint QuotaBits { get; init; }

    public required uint DisabledFeature { get; init; }

    public required uint RootUid { get; init; }

    public required uint RootGid { get; init; }

    public required uint NextFreeNid { get; init; }

    public required uint LpfIno { get; init; }

    public required uint[] QuotaInodeNumbers { get; init; }

    public required uint ChecksumSeed { get; init; }

    public required uint ChecksumOffset { get; init; }

    public required uint Segment0Blkaddr { get; init; }

    public required uint CpBlkaddr { get; init; }

    public required uint SitBlkaddr { get; init; }

    public required uint NatBlkaddr { get; init; }

    public required uint SsaBlkaddr { get; init; }

    public required uint MainBlkaddr { get; init; }

    public required uint SectionCount { get; init; }

    public required uint SegmentCount { get; init; }

    public required uint SegmentCountCkpt { get; init; }

    public required uint SegmentCountSit { get; init; }

    public required uint SegmentCountNat { get; init; }

    public required uint SegmentCountSsa { get; init; }

    public required uint SegmentCountMain { get; init; }

    public required uint CpPayload { get; init; }

    public required uint TotalZones { get; init; }

    public required uint UsableSegments { get; init; }

    public required uint ReservedSegments { get; init; }

    public required double Overprovision { get; init; }

    public required uint[] CurSeg { get; init; }

    public required ushort Encoding { get; init; }

    public required ushort EncodingFlags { get; init; }

    public required bool Trimmed { get; init; }

    public required bool LargeNatBitmap { get; init; }

    public required bool WithAndroid { get; init; }

    public uint FeatureWord => (uint)Features;

    public bool IsReadOnly => (Features & F2fsPlannerFeature.ReadOnly) != 0;

    public uint SitVersionBitmapBytes => ((SegmentCountSit / 2) << F2fsPlannerConstants.BlocksPerSegmentBits) / 8;

    public uint NatVersionBitmapBytes => ((SegmentCountNat / 2) << F2fsPlannerConstants.BlocksPerSegmentBits) / 8;

    public uint QuotaInode(uint quotaType) => QuotaInodeNumbers[quotaType];
}

/// <summary>
/// Computes the complete F2FS layout from a configuration without touching any stream.
/// <para>从配置计算完整 F2FS 布局，不触碰任何流。</para>
/// </summary>
internal static class F2fsPlannerGeometry
{
    private const int AlignmentBytes = F2fsPlannerConstants.SegmentSize;

    /// <summary>
    /// Resolves the effective feature word, quota bits, disabled features and root owner.
    /// <para>解析生效的特性字、quota 位、禁用特性和属主。</para>
    /// </summary>
    /// <param name="configuration">Requested configuration. <para>请求的配置。</para></param>
    /// <returns>Resolved option values. <para>解析后的选项值。</para></returns>
    /// <exception cref="InvalidOperationException">A feature requires <c>extra_attr</c>, which is not enabled.
    /// <para>某特性需要 <c>extra_attr</c> 但未启用。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">A requested feature bit is outside the supported surface.
    /// <para>请求了受支持范围之外的特性位。</para></exception>
    internal static (F2fsPlannerFeature Features, uint QuotaBits, uint DisabledFeature, uint RootUid, uint RootGid, ushort Encoding, ushort EncodingFlags) ResolveOptions(
        F2fsPlannerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var features = configuration.Features;
        var quotaBits = 0u;
        var disabledFeature = 0u;
        var rootUid = configuration.RootUid;
        var rootGid = configuration.RootGid;
        var encoding = configuration.Encoding;
        var encodingFlags = configuration.EncodingFlags;
        var androidEarlyReturn = false;
        if (configuration.AndroidDefaults)
        {
            rootUid = 0;
            rootGid = 0;
            disabledFeature |= 1u;
            if ((features & F2fsPlannerFeature.ReadOnly) != 0)
            {
                androidEarlyReturn = true;
            }
            else
            {
                features |= F2fsPlannerFeature.Encrypt | F2fsPlannerFeature.QuotaInode | F2fsPlannerFeature.ProjectQuota
                    | F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Verity;
            }
        }

        if (!androidEarlyReturn)
        {
            if (configuration.CasefoldDefaults)
            {
                encoding = F2fsPlannerConstants.EncodingUtf8;
                features |= F2fsPlannerFeature.Casefold;
            }

            if (configuration.ProjectIdDefaults)
            {
                features |= F2fsPlannerFeature.QuotaInode | F2fsPlannerFeature.ProjectQuota | F2fsPlannerFeature.ExtraAttr;
            }

            if ((features & F2fsPlannerFeature.QuotaInode) != 0)
            {
                quotaBits = F2fsPlannerConstants.QuotaUsrBit | F2fsPlannerConstants.QuotaGrpBit;
            }

            if ((features & F2fsPlannerFeature.ProjectQuota) != 0)
            {
                features |= F2fsPlannerFeature.QuotaInode;
                quotaBits |= F2fsPlannerConstants.QuotaPrjBit;
            }
        }

        var requiresExtraAttr = features & (F2fsPlannerFeature.ProjectQuota | F2fsPlannerFeature.InodeChecksum
            | F2fsPlannerFeature.FlexibleInlineXattr | F2fsPlannerFeature.InodeCrtime | F2fsPlannerFeature.Compression);
        if ((features & F2fsPlannerFeature.ExtraAttr) == 0 && requiresExtraAttr != 0)
        {
            throw new InvalidOperationException(
                "F2FS features project_quota, inode_checksum, flexible_inline_xattr, inode_crtime and compression require the extra_attr feature.");
        }

        var unsupported = (uint)features & (F2fsPlannerFeatures.UnsupportedMask
            | ~(F2fsPlannerFeatures.SupportedMask | F2fsPlannerFeatures.UnsupportedMask));
        if (unsupported != 0)
        {
            throw new FileSystemUnsupportedFeatureException($"F2FS feature bits 0x{unsupported:X8} are not supported by the planner.");
        }

        return (features, quotaBits, disabledFeature, rootUid, rootGid, encoding, encodingFlags);
    }

    /// <summary>
    /// Validates the configuration and computes the complete layout without touching any stream.
    /// <para>校验配置并计算完整布局，不触碰任何流。</para>
    /// </summary>
    /// <param name="configuration">Requested configuration. <para>请求的配置。</para></param>
    /// <returns>The resolved layout. <para>解析后的布局。</para></returns>
    /// <exception cref="ArgumentException">The label or version is invalid. <para>卷标或版本非法。</para></exception>
    /// <exception cref="InvalidOperationException">The device is too small for an F2FS volume. <para>设备过小，无法容纳 F2FS 卷。</para></exception>
    internal static F2fsPlannerLayout Prepare(F2fsPlannerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var (features, quotaBits, disabledFeature, rootUid, rootGid, resolvedEncoding, resolvedEncodingFlags) = ResolveOptions(configuration);
        var readOnly = (features & F2fsPlannerFeature.ReadOnly) != 0;
        if (double.IsNaN(configuration.OverprovisionPercent) || double.IsInfinity(configuration.OverprovisionPercent) || configuration.OverprovisionPercent < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(configuration), "F2FS overprovision percentage must be a finite non-negative number.");
        }

        var volumeNameBytes = F2fsPlannerLabel.EncodeVolumeName(configuration.VolumeLabel);
        var versionValue = System.Text.Encoding.UTF8.GetBytes(configuration.Version);
        if (versionValue.Length > F2fsPlannerConstants.VersionLength)
        {
            throw new ArgumentException("F2FS version string must be at most 256 UTF-8 bytes.", nameof(configuration));
        }

        var versionBytes = new byte[F2fsPlannerConstants.VersionLength];
        versionValue.CopyTo(versionBytes, 0);
        if (configuration.DeviceSizeBytes == 0)
        {
            throw TooSmall();
        }

        var totalSectors = configuration.DeviceSizeBytes / F2fsPlannerConstants.SectorSize;
        if (configuration.WantedTotalSectors is { } wanted && wanted < totalSectors)
        {
            totalSectors = wanted;
        }

        if (totalSectors == 0)
        {
            throw TooSmall();
        }

        var totalBytes = totalSectors * F2fsPlannerConstants.SectorSize;
        if (totalBytes > (ulong)F2fsPlannerConstants.MaximumDeviceBytes)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS can support at most 16 TiB.");
        }

        var zoneAlignStartOffset = readOnly
            ? F2fsPlannerConstants.ReadOnlyZoneAlignStartOffset
            : ((2UL * F2fsPlannerConstants.BlockSize) + AlignmentBytes - 1) / AlignmentBytes * AlignmentBytes;
        if (totalBytes < zoneAlignStartOffset)
        {
            throw TooSmall();
        }

        var segment0Blkaddr = (uint)(zoneAlignStartOffset / F2fsPlannerConstants.BlockSize);
        var segmentCount = (uint)(((totalBytes - zoneAlignStartOffset) / F2fsPlannerConstants.SegmentSize) / 1 * 1);
        if (segmentCount < F2fsPlannerConstants.F2fsMinSegments)
        {
            throw TooSmall();
        }

        const uint segmentCountCkpt = 2;
        var sitBlkaddr = segment0Blkaddr + segmentCountCkpt * F2fsPlannerConstants.BlocksPerSegment;
        var blocksForSit = SizeAlign(segmentCount, F2fsPlannerConstants.SitEntryPerBlock);
        var sitSegments = SegAlign(blocksForSit);
        var segmentCountSit = sitSegments * 2;
        var natBlkaddr = sitBlkaddr + segmentCountSit * F2fsPlannerConstants.BlocksPerSegment;
        var totalValidBlksAvailable = unchecked((segmentCount - (segmentCountCkpt + segmentCountSit)) * F2fsPlannerConstants.BlocksPerSegment);
        var blocksForNat = SizeAlign(totalValidBlksAvailable, F2fsPlannerConstants.NatEntryPerBlock);
        uint segmentCountNat;
        uint maxNatBitmapSize;
        if (configuration.LargeNatBitmap)
        {
            var natSegments = SegAlign(blocksForNat) * F2fsPlannerConstants.DefaultNatEntryRatio / 100;
            segmentCountNat = natSegments != 0 ? natSegments : 1;
            maxNatBitmapSize = (segmentCountNat << F2fsPlannerConstants.BlocksPerSegmentBits) / 8;
            segmentCountNat *= 2;
        }
        else
        {
            segmentCountNat = SegAlign(blocksForNat);
            maxNatBitmapSize = 0;
        }

        var sitBitmapSize = ((segmentCountSit / 2) << F2fsPlannerConstants.BlocksPerSegmentBits) / 8;
        var maxSitBitmapSize = Math.Min(sitBitmapSize, (uint)F2fsPlannerConstants.MaximumSitBitmapSize);
        uint cpPayload;
        if (configuration.LargeNatBitmap)
        {
            if (maxSitBitmapSize + maxNatBitmapSize > F2fsPlannerConstants.MaximumBitmapSizeInCheckpoint)
            {
                var diff = maxSitBitmapSize + maxNatBitmapSize - F2fsPlannerConstants.MaximumBitmapSizeInCheckpoint;
                cpPayload = (diff + F2fsPlannerConstants.BlockSize - 1) / F2fsPlannerConstants.BlockSize;
            }
            else
            {
                cpPayload = 0;
            }
        }
        else
        {
            if (maxSitBitmapSize > F2fsPlannerConstants.MaximumSitBitmapSizeInCheckpoint)
            {
                maxNatBitmapSize = F2fsPlannerConstants.MaximumBitmapSizeInCheckpoint;
                cpPayload = (maxSitBitmapSize + F2fsPlannerConstants.BlockSize - 1) / F2fsPlannerConstants.BlockSize;
            }
            else
            {
                maxNatBitmapSize = F2fsPlannerConstants.MaximumBitmapSizeInCheckpoint - maxSitBitmapSize;
                cpPayload = 0;
            }

            var maxNatSegments = (maxNatBitmapSize * 8) >> F2fsPlannerConstants.BlocksPerSegmentBits;
            if (segmentCountNat > maxNatSegments)
            {
                segmentCountNat = maxNatSegments;
            }

            segmentCountNat *= 2;
        }

        var ssaBlkaddr = natBlkaddr + segmentCountNat * F2fsPlannerConstants.BlocksPerSegment;
        totalValidBlksAvailable = unchecked((segmentCount - (segmentCountCkpt + segmentCountSit + segmentCountNat)) * F2fsPlannerConstants.BlocksPerSegment);
        var blocksForSsa = readOnly ? 0u : totalValidBlksAvailable / F2fsPlannerConstants.BlocksPerSegment + 1;
        var segmentCountSsa = SegAlign(blocksForSsa);
        var totalMetaSegments = segmentCountCkpt + segmentCountSit + segmentCountNat + segmentCountSsa;
        var zoneRemainder = totalMetaSegments % 1;
        if (zoneRemainder != 0)
        {
            segmentCountSsa += 1 - zoneRemainder;
        }

        var totalMetaZones = ZoneAlign(totalMetaSegments * F2fsPlannerConstants.BlocksPerSegment);
        var mainBlkaddr = segment0Blkaddr + totalMetaZones * 1 * F2fsPlannerConstants.BlocksPerSegment;
        var totalZones = segmentCount / 1 - totalMetaZones;
        if (totalZones == 0)
        {
            throw TooSmall();
        }

        var sectionCount = totalZones * 1;
        var segmentCountMain = sectionCount * 1;
        var usableSegments = segmentCountMain;
        var overprovision = configuration.OverprovisionPercent;
        if (overprovision == 0)
        {
            overprovision = GetBestOverprovision(segmentCountMain, sectionCount);
        }

        var reservedSegments = GetReserved(segmentCountMain, sectionCount, overprovision);
        if (readOnly)
        {
            overprovision = 0;
            reservedSegments = 0;
        }

        if ((!readOnly && overprovision == 0) || segmentCount < F2fsPlannerConstants.F2fsMinSegments || totalBytes < zoneAlignStartOffset
            || unchecked(segmentCountMain - F2fsPlannerConstants.NrCursegTypes) < reservedSegments)
        {
            throw TooSmall();
        }

        var uuid = configuration.Uuid is { } supplied
            ? supplied.ToByteArray(bigEndian: true)
            : Guid.NewGuid().ToByteArray(bigEndian: true);
        var checksumSeed = (features & F2fsPlannerFeature.InodeChecksum) != 0
            ? F2fsPlannerChecksum.Crc32(F2fsPlannerConstants.UintAllOnesCrcSeed, uuid)
            : 0u;
        var nextFreeNid = (uint)F2fsPlannerConstants.FirstFreeNid;
        var quotaInodeNumbers = new uint[F2fsPlannerConstants.MaxQuotas];
        for (var qtype = 0; qtype < F2fsPlannerConstants.MaxQuotas; qtype++)
        {
            if (((1u << qtype) & quotaBits) == 0)
            {
                continue;
            }

            quotaInodeNumbers[qtype] = nextFreeNid++;
        }

        var lpfIno = 0u;
        if ((features & F2fsPlannerFeature.LostFound) != 0)
        {
            lpfIno = nextFreeNid++;
        }

        var availableZones = readOnly ? 2u : 6u;
        if (totalZones <= availableZones)
        {
            throw new InvalidOperationException($"F2FS needs more zones; only {totalZones} zones are available.");
        }

        uint[] curSeg;
        if (readOnly)
        {
            curSeg = new uint[F2fsPlannerConstants.NrCursegTypes];
            curSeg[(int)F2fsPlannerCursegType.HotNode] = unchecked(totalZones - 1);
        }
        else
        {
            curSeg = ComputeCurseg(totalZones);
            VerifyCurseg(curSeg);
        }

        var mkfsTime = configuration.FixedTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var encoding = (features & F2fsPlannerFeature.Casefold) != 0 ? resolvedEncoding : (ushort)0;
        var encodingFlags = (features & F2fsPlannerFeature.Casefold) != 0 ? resolvedEncodingFlags : (ushort)0;
        var checksumOffset = (features & F2fsPlannerFeature.SuperblockChecksum) != 0 ? F2fsPlannerConstants.SuperblockChecksumOffset : 0u;

        return new F2fsPlannerLayout
        {
            Configuration = configuration,
            TotalSectors = totalSectors,
            ImageBytes = totalBytes,
            BlockCount = totalSectors >> 3,
            MkfsTime = mkfsTime,
            Uuid = uuid,
            VersionBytes = versionBytes,
            VolumeNameBytes = volumeNameBytes,
            Features = features,
            QuotaBits = quotaBits,
            DisabledFeature = disabledFeature,
            RootUid = rootUid,
            RootGid = rootGid,
            NextFreeNid = nextFreeNid,
            LpfIno = lpfIno,
            QuotaInodeNumbers = quotaInodeNumbers,
            ChecksumSeed = checksumSeed,
            ChecksumOffset = checksumOffset,
            Segment0Blkaddr = segment0Blkaddr,
            CpBlkaddr = segment0Blkaddr,
            SitBlkaddr = sitBlkaddr,
            NatBlkaddr = natBlkaddr,
            SsaBlkaddr = ssaBlkaddr,
            MainBlkaddr = mainBlkaddr,
            SectionCount = sectionCount,
            SegmentCount = segmentCount,
            SegmentCountCkpt = segmentCountCkpt,
            SegmentCountSit = segmentCountSit,
            SegmentCountNat = segmentCountNat,
            SegmentCountSsa = segmentCountSsa,
            SegmentCountMain = segmentCountMain,
            CpPayload = cpPayload,
            TotalZones = totalZones,
            UsableSegments = usableSegments,
            ReservedSegments = reservedSegments,
            Overprovision = overprovision,
            CurSeg = curSeg,
            Encoding = encoding,
            EncodingFlags = encodingFlags,
            Trimmed = configuration.Trimmed,
            LargeNatBitmap = configuration.LargeNatBitmap,
            WithAndroid = configuration.WithAndroid,
        };
    }

    internal static uint GetReserved(uint usableMainSegs, uint sectionCount, double overprovision)
    {
        var segsPerSec = RoundUpDiv(usableMainSegs, sectionCount);
        var reserved = (uint)((100.0 / overprovision + 1 + F2fsPlannerConstants.NrCursegTypes) * segsPerSec);
        return RoundUpDiv(reserved, segsPerSec) * segsPerSec;
    }

    internal static double GetBestOverprovision(uint segmentCountMain, uint sectionCount)
    {
        double candidate;
        double end;
        double diff;
        if (segmentCountMain < 256)
        {
            candidate = 10;
            end = 95;
            diff = 5;
        }
        else
        {
            candidate = 0.01;
            end = 10;
            diff = 0.01;
        }

        var maxOvp = 0.0;
        var maxSpace = 0.0;
        for (; candidate <= end; candidate += diff)
        {
            var reserved = GetReserved(segmentCountMain, sectionCount, candidate);
            var ovp = unchecked(segmentCountMain - reserved) * candidate / 100;
            if (ovp < 0)
            {
                continue;
            }

            var space = segmentCountMain - Math.Max(reserved, ovp) - 6 * 1;
            if (maxSpace < space)
            {
                maxSpace = space;
                maxOvp = candidate;
            }
        }

        return maxOvp;
    }

    private static uint[] ComputeCurseg(uint totalZones)
    {
        var curSeg = new uint[F2fsPlannerConstants.NrCursegTypes];
        curSeg[(int)F2fsPlannerCursegType.HotNode] = 0;
        curSeg[(int)F2fsPlannerCursegType.WarmNode] = NextZone(curSeg[(int)F2fsPlannerCursegType.HotNode]);
        curSeg[(int)F2fsPlannerCursegType.ColdNode] = NextZone(curSeg[(int)F2fsPlannerCursegType.WarmNode]);
        curSeg[(int)F2fsPlannerCursegType.HotData] = NextZone(curSeg[(int)F2fsPlannerCursegType.ColdNode]);
        curSeg[(int)F2fsPlannerCursegType.ColdData] = Math.Max(LastZone(totalZones >> 2), NextZone(curSeg[(int)F2fsPlannerCursegType.HotData]));
        curSeg[(int)F2fsPlannerCursegType.WarmData] = Math.Max(LastZone(totalZones >> 1), NextZone(curSeg[(int)F2fsPlannerCursegType.ColdData]));
        return curSeg;
    }

    private static void VerifyCurseg(uint[] curSeg)
    {
        var reorder = false;
        for (var i = 0; i < curSeg.Length && !reorder; i++)
        {
            for (var j = i + 1; j < curSeg.Length; j++)
            {
                if (curSeg[i] == curSeg[j])
                {
                    reorder = true;
                    break;
                }
            }
        }

        if (!reorder)
        {
            return;
        }

        curSeg[0] = 0;
        for (var i = 1; i < curSeg.Length; i++)
        {
            curSeg[i] = NextZone(curSeg[i - 1]);
        }
    }

    private static uint NextZone(uint curSeg) => unchecked(curSeg + 1);

    private static uint LastZone(uint totalZone) => unchecked((totalZone - 1) * 1);

    private static uint SizeAlign(uint value, uint size) => unchecked((value + size - 1) / size);

    private static uint SegAlign(uint blocks) => SizeAlign(blocks, F2fsPlannerConstants.BlocksPerSegment);

    private static uint ZoneAlign(uint blocks) => SizeAlign(blocks, F2fsPlannerConstants.BlocksPerSegment * F2fsPlannerConstants.SegmentsPerSection * F2fsPlannerConstants.SectionsPerZone);

    private static uint RoundUpDiv(uint value, uint divisor) => unchecked((value + divisor - 1) / divisor);

    private static InvalidOperationException TooSmall() => new("Device size is not sufficient for an F2FS volume.");
}