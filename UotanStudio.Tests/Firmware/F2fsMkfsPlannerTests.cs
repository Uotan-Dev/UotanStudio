using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsMkfsPlannerTests
{
    private const ulong BuildTime = 1_700_000_000UL;

    private const ulong MiB = 1024UL * 1024;

    private const string OracleKernelVersion = "Linux version 6.18.58.1-microsoft-standard-WSL2 (root@6869314ecc53) (gcc (GCC) 13.2.0, GNU ld (GNU Binutils) 2.41) #1 SMP PREEMPT_DYNAMIC Tue Oct 27 00:24:11 UTC 2026";

    private const string Default96MiBHash = "D9297A36C7404568B654D325DE0ED5C6EF33A64EC0C70FCB55EA818576529398";

    private const string Label96MiBHash = "916A4E18941BC4C3F17D5DB9E19935692B78FF6F3EE8489F7B6CEF162D285128";

    private const string Features96MiBHash = "3939FF58EB9BA884A37E5A0BB1D3F174FB838C9707BAB254FFE37C9A9BAF94A6";

    private const string InodeBitmap96MiBHash = "24CE5705393990AE1D2D3E23873B9B2B5A3E4942805CEDB153C235D592588015";

    private const string RootOwner96MiBHash = "FFF9E23C8BCB42042FC57134C4715842FCBD7479BA9DD3D403D7374988EF3ECD";

    private const string NoTrim96MiBHash = "462C4DDB4028F94663991A1E7CB49013ABC5C158726411A832E6AAE647BB516C";

    private const string Capacity64MiBHash = "AC36A7864A1A94D663DC4EDC273E9069089D27DA2B874DC16C5DAB6F7D1A759A";

    private const string Capacity128MiBHash = "EEE32F2984D71059A848F351DA6953C67899FF7C83644D6D27ABC86EFE479FF2";

    private const string Capacity640MiBHash = "6F2BCC48A946E9A2104F62A326A93D768D81887CC6656512959147159CBDBAF0";

    private const string NoTrim64MiBHash = "A0E2FFDF6E42B92EFD46167AB663BBFC021B64D1839C666D1CDD7A6A9B4BCB46";

    private const string Overprovision10Hash = "EF48A44EA58F2DE4E21B74A3EF2B5B479B34838325C1676E98A746AB4F90C510";

    private const string Overprovision25Hash = "18E6ECA648195F3D64FB02900484B19543D3926BAFF83C3E93507561E9AED813";

    private const string AndroidDefaults96MiBHash = "450D6169A725F05AFDAEFFC9577D324F5635CF6FD70B0F12985CBFC4C6F60A59";

    private const string LostFound96MiBHash = "AF7EE5DCEB02A357B73B80DDCD80C0B11C16309B924D9114BCF421DA37021E4C";

    private const string Casefold96MiBHash = "1AEF4F1A97E37F6E242C75905028762FD3E36D654BD0F91D1C9E591DDEE00C46";

    private const string Compression96MiBHash = "3634E10A0F5EDB2D62ADC51AF5047FAF633B89DD6E136138F09C51860CD3B477";

    private const string InodeChecksum96MiBHash = "81B883EE2329D8A5257A37B0F9B177D5A47811F9806FE33E1EBE3BB7E759B0B7";

    private const string ExtraAttr96MiBHash = "02FF50D97AF0CADA2BDF611262DA6D085062F62B87E73CC364FDC1C10AAD49D2";

    private const string SuperblockChecksum96MiBHash = "0C52B1E58545BBD5117040DDA5AB97B8362388828B0FCF72F1463B057927C783";

    private const string ComplexFeatures96MiBHash = "D94C85B9F84A7ED3E5120D2E12C8C00FAE5001176DDF1EFD3FE6C6701190AC28";

    private const string CjkLabel96MiBHash = "BBFB17CE775A481723338F082CB4407DE884E05D0D06C999020E741CAC159347";

    private const string AndroidKernelVersion = "6.18.58.1-microsoft-standard-WSL2";

    private const string AndroidEmpty96MiBHash = "4B5046762C36FE902014186E3CE1D884113DB9637C3E93E29DBEE25647939C44";

    private const string AndroidEmptyLabel96MiBHash = "D1D676321B67632B017213A8EBBC31F3F60CB7A409B6475AFD9DA03FE41AD412";

    private const string AndroidSystemEmpty96MiBHash = "2EA0427B8AAE3FA8F13BA251E9F6F744624FF60C5E67A689D08B5C064BD921BA";

    private const string AndroidSystemCompression96MiBHash = "BF7ED71C4E2B0EEA5A47C7A8A39AAFC87183E294D16B2864F0EE9244F0556FEE";

    private const string AndroidNoDefaults96MiBHash = "1A894A2219BFC0944CBBA9C716F646AAD599444C6529A934B511B5A8CE639F01";

    private const string ReadOnlyWithQuota96MiBHash = "94F778379C753CF846FF491A190F2F9DED87899ED2F6B4C7147A3B1C0562057D";

    private const string CasefoldStrict96MiBHash = "05D351465BA92AC96AB2FFB088A34412B4F4BE100992C38E84ACAE2C0B52F805";

    private const string AndroidCasefoldEmpty96MiBHash = "117A79E4B6A928E83C902A6FF27C507DC40958CFD25C6A8D6CC2478194F3F301";

    private const string AndroidCasefoldVariant96MiBHash = "3A70BE52B2260489D65C290FF2DB5BDEA4ABA955FE68DF9C2917E126D835985D";


    [Fact]
    public void Format_DefaultProbe96MiB_MatchesOfficialMkfsBaseline()
    {
        Assert.Equal(166, Encoding.UTF8.GetByteCount(OracleKernelVersion));
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB), Default96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(F2fsSuperblock.Magic, sb.MagicValue);
            Assert.Equal((ushort)1, sb.MajorVersion);
            Assert.Equal((ushort)16, sb.MinorVersion);
            Assert.Equal(0x6000UL, sb.BlockCount);
            Assert.Equal(40u, sb.SectionCount);
            Assert.Equal(47u, sb.SegmentCount);
            Assert.Equal(2u, sb.SegmentCountCkpt);
            Assert.Equal(2u, sb.SegmentCountSit);
            Assert.Equal(2u, sb.SegmentCountNat);
            Assert.Equal(1u, sb.SegmentCountSsa);
            Assert.Equal(40u, sb.SegmentCountMain);
            Assert.Equal(512u, sb.Segment0Blkaddr);
            Assert.Equal(1536u, sb.SitBlkaddr);
            Assert.Equal(2560u, sb.NatBlkaddr);
            Assert.Equal(3584u, sb.SsaBlkaddr);
            Assert.Equal(4096u, sb.MainBlkaddr);
            Assert.Equal(3u, sb.RootIno);
            Assert.Equal(1u, sb.NodeIno);
            Assert.Equal(2u, sb.MetaIno);
            Assert.Equal(Guid.Empty.ToByteArray(true), sb.Uuid);
            Assert.Equal("probe", sb.VolumeName);
            Assert.Equal(0u, sb.CpPayload);
            Assert.Equal(0u, sb.Feature);
            Assert.Equal(0u, sb.ChecksumOffset);
            Assert.Equal(4, sb.HotExtensionCount);
            Assert.Equal(Encoding.UTF8.GetBytes(OracleKernelVersion), sb.Version[..166]);
            Assert.All(sb.Version[166..], static value => Assert.Equal(0, value));
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x7A21C57FUL, cp.CheckpointVer);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(12288UL, cp.UserBlockCount);
            Assert.Equal(2UL, cp.ValidBlockCount);
            Assert.Equal(10u, cp.RsvdSegmentCount);
            Assert.Equal(16u, cp.OverprovSegmentCount);
            Assert.Equal(34u, cp.FreeSegmentCount);
            Assert.Equal([0u, 1u, 2u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurNodeSegno);
            Assert.Equal([3u, 19u, 9u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurDataSegno);
            Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            Assert.Equal(6u, cp.CpPackTotalBlockCount);
            Assert.Equal(1u, cp.CpPackStartSum);
            Assert.Equal(1u, cp.ValidNodeCount);
            Assert.Equal(1u, cp.ValidInodeCount);
            Assert.Equal(4u, cp.NextFreeNid);
            Assert.Equal(64u, cp.SitVerBitmapBytesize);
            Assert.Equal(64u, cp.NatVerBitmapBytesize);
            Assert.Equal(4092u, cp.ChecksumOffset);
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal((ushort)0x41ED, root.Mode);
            Assert.Equal(2u, root.Links);
            Assert.Equal(4096UL, root.Size);
            Assert.Equal(2UL, root.Blocks);
            Assert.Equal((ulong)BuildTime, root.Mtime);
            Assert.Equal(0u, root.Uid);
            Assert.Equal(0u, root.Gid);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[0]);
            var dentries = F2fsDirectoryEntry.ParseBlock(ReadBlock(path, root.Addr[0]));
            Assert.Equal([".", ".."], dentries.Select(static entry => entry.Name));
            Assert.All(dentries, static entry => Assert.Equal(3u, entry.Ino));
            Assert.All(dentries, static entry => Assert.Equal(0u, entry.HashCode));
        });
    }

    [Fact]
    public void Format_Label96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { VolumeLabel = "f2fs-parity" }, Label96MiBHash,
            (path, _) => Assert.Equal("f2fs-parity", ReadSuperblock(path).VolumeName));
    }

    [Fact]
    public void Format_CjkLabel96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { VolumeLabel = "测试卷" }, CjkLabel96MiBHash,
            (path, _) => Assert.Equal("测试卷", ReadSuperblock(path).VolumeName));
    }

    [Fact]
    public void Format_Features96MiB_MatchesOfficialMkfsBaseline()
    {
        var configuration = CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeatures.Parse("extra_attr,project_quota,quota,verity,encrypt"),
        };
        FormatAndAssert(configuration, Features96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x499u, sb.Feature);
            Assert.Equal([4u, 5u, 6u], sb.QuotaInodeNumbers);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(11UL, cp.ValidBlockCount);
            Assert.Equal(4u, cp.ValidNodeCount);
            Assert.Equal(7u, cp.NextFreeNid);
            Assert.Equal([4, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([7, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal((ushort)8, root.ExtraIsize);
            Assert.Equal(F2fsInode.ExtraAttrFlag, (byte)(root.Inline & F2fsInode.ExtraAttrFlag));
            Assert.Equal(2u, root.Links);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[2]);
            var firstQuota = ReadInode(path, layout.MainBlkaddr + 1);
            Assert.Equal((ushort)0x8180, firstQuota.Mode);
            Assert.Equal(6144UL, firstQuota.Size);
            Assert.Equal(3UL, firstQuota.Blocks);
            Assert.Equal(0x90u, firstQuota.Flags);
            Assert.Equal(layout.MainBlkaddr + 3 * 512 + 1, firstQuota.Addr[2]);
            var quotaBlock = ReadBlock(path, firstQuota.Addr[2]);
            Assert.Equal(0xD9C01F11u, BinaryPrimitives.ReadUInt32LittleEndian(quotaBlock));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(quotaBlock.AsSpan(4)));
            var quotaSecondBlock = ReadBlock(path, firstQuota.Addr[2] + 1);
            Assert.Equal(5, quotaSecondBlock[0]);
            Assert.Equal(1, quotaSecondBlock[5120 + 8 - 4096]);
        });
    }

    [Fact]
    public void Format_InodeBitmap96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { LargeNatBitmap = true }, InodeBitmap96MiBHash, (path, layout) =>
        {
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x585u, cp.CkptFlags);
            Assert.Equal(192u, cp.ChecksumOffset);
            Assert.Equal(6u, cp.CpPackTotalBlockCount);
        });
    }

    [Fact]
    public void Format_RootOwner96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { RootUid = 1000, RootGid = 1000 }, RootOwner96MiBHash, (path, layout) =>
        {
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal(1000u, root.Uid);
            Assert.Equal(1000u, root.Gid);
        });
    }

    [Fact]
    public void Format_NoTrim96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { Trimmed = false }, NoTrim96MiBHash, (path, layout) =>
        {
            Assert.Equal(0x85u, ReadCheckpoint(path, layout).CkptFlags);
        });
    }

    [Fact]
    public void Format_Capacity64MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(64 * MiB), Capacity64MiBHash);
    }

    [Fact]
    public void Format_Capacity128MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(128 * MiB), Capacity128MiBHash);
    }

    [Fact]
    public void Format_Capacity640MiB_MatchesOfficialMkfsBaselineAndAutoOverprovisionBranch()
    {
        FormatAndAssert(CreateBaselineConfiguration(640 * MiB), Capacity640MiBHash, (path, layout) =>
        {
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(312u, layout.SegmentCountMain);
            Assert.Equal(20u, cp.RsvdSegmentCount);
            Assert.Equal(26u, cp.OverprovSegmentCount);
            Assert.Equal(146432UL, cp.UserBlockCount);
            Assert.Equal(306u, cp.FreeSegmentCount);
            Assert.Equal([3u, 155u, 77u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurDataSegno);
        });
    }

    [Fact]
    public void Format_Capacity64MiBNoTrim_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(64 * MiB) with { Trimmed = false }, NoTrim64MiBHash);
    }

    [Fact]
    public void Format_Overprovision10_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { OverprovisionPercent = 10 }, Overprovision10Hash, (path, layout) =>
        {
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(17u, cp.RsvdSegmentCount);
            Assert.Equal(23u, cp.OverprovSegmentCount);
            Assert.Equal(8704UL, cp.UserBlockCount);
            Assert.Equal(34u, cp.FreeSegmentCount);
        });
    }

    [Fact]
    public void Format_Overprovision25_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { OverprovisionPercent = 25 }, Overprovision25Hash);
    }

    [Fact]
    public void Format_AndroidDefaults96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { AndroidDefaults = true }, AndroidDefaults96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x499u, sb.Feature);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x105u, cp.CkptFlags);
        });
    }

    [Fact]
    public void Format_LostFound96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.LostFound }, LostFound96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x200u, sb.Feature);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(4UL, cp.ValidBlockCount);
            Assert.Equal(2u, cp.ValidNodeCount);
            Assert.Equal(5u, cp.NextFreeNid);
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal(3u, root.Links);
            var dentries = F2fsDirectoryEntry.ParseBlock(ReadBlock(path, root.Addr[0]));
            Assert.Equal([".", "..", "lost+found"], dentries.Select(static entry => entry.Name));
            Assert.Equal([3u, 3u, 4u], dentries.Select(static entry => entry.Ino));
            Assert.NotEqual(0u, dentries[2].HashCode);
            var lostFound = ReadInode(path, layout.MainBlkaddr + 1);
            Assert.Equal((ushort)0x41C0, lostFound.Mode);
            Assert.Equal(3u, lostFound.Pino);
            Assert.Equal("lost+found", Encoding.UTF8.GetString(lostFound.Name));
            Assert.Equal(layout.MainBlkaddr + 3 * 512 + 1, lostFound.Addr[0]);
            var lpfDentries = F2fsDirectoryEntry.ParseBlock(ReadBlock(path, lostFound.Addr[0]));
            Assert.Equal([".", ".."], lpfDentries.Select(static entry => entry.Name));
            Assert.All(lpfDentries, static entry => Assert.Equal(4u, entry.Ino));
        });
    }

    [Fact]
    public void Format_Casefold96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeature.Casefold,
            Encoding = 1,
            EncodingFlags = 0,
        }, Casefold96MiBHash, (path, _) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x1000u, sb.Feature);
            Assert.Equal((ushort)1, sb.Encoding);
            Assert.Equal((ushort)0, sb.EncodingFlags);
        });
    }

    [Fact]
    public void Format_Compression96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression,
        }, Compression96MiBHash, (path, layout) =>
        {
            Assert.Equal(0x2008u, ReadSuperblock(path).Feature);
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal((ushort)36, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[9]);
        });
    }

    [Fact]
    public void Format_InodeChecksum96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.InodeChecksum,
        }, InodeChecksum96MiBHash, (path, layout) =>
        {
            var rootBlock = ReadBlock(path, layout.MainBlkaddr);
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(rootBlock.AsSpan(368));
            Assert.NotEqual(0u, stored);
            Assert.Equal(stored, F2fsPlannerChecksum.InodeChecksum(layout.ChecksumSeed, rootBlock));
        });
    }

    [Fact]
    public void Format_ExtraAttr96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.ExtraAttr }, ExtraAttr96MiBHash, (path, layout) =>
        {
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal((ushort)4, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[1]);
        });
    }

    [Fact]
    public void Format_SuperblockChecksum96MiB_MatchesOfficialMkfsBaseline()
    {
        FormatAndAssert(CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.SuperblockChecksum }, SuperblockChecksum96MiBHash, (path, _) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x800u, sb.Feature);
            Assert.Equal(3068u, sb.ChecksumOffset);
            var raw = ReadSuperblockBytes(path);
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(3068));
            Assert.NotEqual(0u, stored);
            Assert.Equal(stored, F2fsPlannerChecksum.Crc32(F2fsSuperblock.Magic, raw.AsSpan(0, 3068)));
        });
    }

    [Fact]
    public void Format_ComplexFeatures96MiB_MatchesOfficialMkfsBaseline()
    {
        var configuration = CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeatures.Parse("extra_attr,project_quota,quota,verity,encrypt,lost_found,inode_checksum,inode_crtime,flexible_inline_xattr,sb_checksum"),
        };
        FormatAndAssert(configuration, ComplexFeatures96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0xFF9u, sb.Feature);
            Assert.Equal(3068u, sb.ChecksumOffset);
            Assert.Equal([4u, 5u, 6u], sb.QuotaInodeNumbers);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(13UL, cp.ValidBlockCount);
            Assert.Equal(5u, cp.ValidNodeCount);
            Assert.Equal(8u, cp.NextFreeNid);
            Assert.Equal([5, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([8, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            var rootBlock = ReadBlock(path, layout.MainBlkaddr);
            var root = F2fsInode.FromBytes(rootBlock);
            Assert.Equal(3u, root.Links);
            Assert.Equal((ushort)24, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[6]);
            Assert.Equal((long)BuildTime, root.BirthTime?.Seconds ?? -1);
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(rootBlock.AsSpan(368));
            Assert.NotEqual(0u, stored);
            Assert.Equal(stored, F2fsPlannerChecksum.InodeChecksum(layout.ChecksumSeed, rootBlock));
            var lostFound = ReadInode(path, layout.MainBlkaddr + 4);
            Assert.Equal((ushort)0x41C0, lostFound.Mode);
            Assert.Equal(3u, lostFound.Pino);
            Assert.Equal("lost+found", Encoding.UTF8.GetString(lostFound.Name));
        });
    }

    [Fact]
    public void Format_StreamAtOffset_PreservesPrefixAndMatchesFileBaseline()
    {
        const int prefixLength = 12345;
        var prefix = new byte[prefixLength];
        for (var i = 0; i < prefix.Length; i++)
        {
            prefix[i] = (byte)(i * 31 + 7);
        }

        using var stream = new MemoryStream();
        stream.Write(prefix);
        var configuration = CreateBaselineConfiguration(64 * MiB);
        var layout = F2fsMkfsPlanner.Format(stream, configuration, out var device);

        Assert.Equal(prefixLength, stream.Position);
        Assert.Equal(prefixLength + (long)layout.ImageBytes, stream.Length);
        Assert.Equal((ulong)(64 * MiB), device.TotalBytes);
        var buffer = stream.GetBuffer();
        Assert.Equal(prefix, buffer.AsSpan(0, prefixLength).ToArray());
        var imageHash = Convert.ToHexString(SHA256.HashData(buffer.AsSpan(prefixLength, (int)layout.ImageBytes)));
        Assert.Equal(Capacity64MiBHash, imageHash);
        var superblockBlock = new byte[4096];
        device.ReadBlock(0, superblockBlock);
        Assert.True(F2fsSuperblock.HasMagic(superblockBlock));
    }

    [Fact]
    public void Format_UnsupportedOrInvalidConfiguration_RejectsWithoutCreatingImage()
    {
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "rejected.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsPlannerFeatures.Parse("blkzoned"));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsPlannerFeatures.Parse("bogus"));
        Assert.Equal(F2fsPlannerFeature.ReadOnly, F2fsPlannerFeatures.Parse("ro"));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsMkfsPlanner.Format(
            imagePath, CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.BlkZoned }));
        Assert.Throws<InvalidOperationException>(() => F2fsMkfsPlanner.Format(
            imagePath, CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.ProjectQuota }));
        Assert.Throws<InvalidOperationException>(() => F2fsMkfsPlanner.Format(
            imagePath, CreateBaselineConfiguration(96 * MiB) with { Features = F2fsPlannerFeature.Compression }));
        Assert.Throws<InvalidOperationException>(() => F2fsMkfsPlanner.Format(
            imagePath, CreateBaselineConfiguration(16 * MiB)));
        Assert.False(File.Exists(imagePath));
        Assert.Equal(F2fsPlannerFeature.Encrypt | F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.QuotaInode,
            F2fsPlannerFeatures.Parse("encrypt, extra_attr,quota"));
    }

    [Fact]
    public void SitNatCodec_AddressesEntriesAndBits_MatchOfficialFsckLayout()
    {
        var layout = F2fsPlannerGeometry.Prepare(CreateBaselineConfiguration(640 * MiB));
        Assert.Equal(512u, F2fsPlannerSitNatCodec.SitBlocksPerCopy(layout));
        Assert.Equal(layout.SitBlkaddr, F2fsPlannerSitNatCodec.SitBlockAddress(layout, 0, false));
        Assert.Equal(layout.SitBlkaddr, F2fsPlannerSitNatCodec.SitBlockAddress(layout, 54, false));
        Assert.Equal(layout.SitBlkaddr + 1, F2fsPlannerSitNatCodec.SitBlockAddress(layout, 55, false));
        Assert.Equal(layout.SitBlkaddr + 512, F2fsPlannerSitNatCodec.SitBlockAddress(layout, 0, true));
        var versionBitmap = new byte[64];
        Assert.False(F2fsPlannerSitNatCodec.TestF2fsBit(0, versionBitmap));
        F2fsPlannerSitNatCodec.SetF2fsBit(0, versionBitmap);
        Assert.Equal(0x80, versionBitmap[0]);
        Assert.True(F2fsPlannerSitNatCodec.TestF2fsBit(0, versionBitmap));
        F2fsPlannerSitNatCodec.SetF2fsBit(7, versionBitmap);
        Assert.Equal(0x81, versionBitmap[0]);
        F2fsPlannerSitNatCodec.SetF2fsBit(8, versionBitmap);
        Assert.Equal(0x80, versionBitmap[1]);
        Assert.Equal(layout.SitBlkaddr + 512, F2fsPlannerSitNatCodec.SitBlockAddress(layout, 0, versionBitmap));
        Assert.Equal(layout.NatBlkaddr, F2fsPlannerSitNatCodec.NatBlockAddress(layout, 0, false));
        Assert.Equal(layout.NatBlkaddr + 1, F2fsPlannerSitNatCodec.NatBlockAddress(layout, 455, false));
        Assert.Equal(layout.NatBlkaddr + 1024, F2fsPlannerSitNatCodec.NatBlockAddress(layout, 455u * 512u, false));
        Assert.Equal(layout.NatBlkaddr + 512, F2fsPlannerSitNatCodec.NatBlockAddress(layout, 0, true));
        var natBitmap = new byte[64];
        F2fsPlannerSitNatCodec.SetF2fsBit(0, natBitmap);
        Assert.Equal(layout.NatBlkaddr + 512, F2fsPlannerSitNatCodec.NatBlockAddress(layout, 0, natBitmap));
        var natBlock = new byte[4096];
        var natEntry = new F2fsPlannerNatEntry(3, 77, 1234);
        F2fsPlannerSitNatCodec.WriteNatEntry(natBlock, 456, natEntry);
        var readNat = F2fsPlannerSitNatCodec.ReadNatEntry(natBlock, 456);
        Assert.Equal(natEntry, readNat);
        Assert.Equal(1234u, readNat.BlockAddr);
        Assert.All(natBlock[..9], static value => Assert.Equal(0, value));
        Assert.Equal((byte)3, natBlock[9]);
        Assert.Equal(77u, BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(10)));
        Assert.Equal(1234u, BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(14)));
        var sitBlock = new byte[4096];
        var sitEntry = new F2fsPlannerSitEntry { VBlocks = 0x405, Mtime = 1_700_000_000UL };
        F2fsPlannerSitNatCodec.SetF2fsBit(3, sitEntry.ValidMap);
        F2fsPlannerSitNatCodec.WriteSitEntry(sitBlock, 56, sitEntry);
        var readSit = F2fsPlannerSitNatCodec.ReadSitEntry(sitBlock, 56);
        Assert.Equal((ushort)0x405, readSit.VBlocks);
        Assert.Equal(1_700_000_000UL, readSit.Mtime);
        Assert.Equal(sitEntry.ValidMap, readSit.ValidMap);
        Assert.Equal((byte)0x05, sitBlock[74]);
        Assert.Equal((byte)0x04, sitBlock[75]);
        Assert.Equal((byte)0x10, sitBlock[76]);
        Assert.Equal(layout.SsaBlkaddr + 3, F2fsPlannerSitNatCodec.SsaBlockAddress(layout, 3));
    }

    [Fact]
    public void Format_AndroidBuildDefaults96MiB_MatchesOfficialAndroidEmptyBaseline()
    {
        var configuration = CreateAndroidConfiguration("", F2fsPlannerFeature.None);
        FormatAndAssert(configuration, AndroidEmpty96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x499u, sb.Feature);
            Assert.Equal(1, sb.HotExtensionCount);
            Assert.Equal([4u, 5u, 6u], sb.QuotaInodeNumbers);
            Assert.Equal(AndroidKernelVersion, ReadVersionString(sb));
            var raw = ReadSuperblockBytes(path);
            Assert.Equal(36u, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(1148)));
            Assert.Equal("db\0\0\0\0\0\0"u8.ToArray(), raw.AsSpan(1440, 8).ToArray());
            Assert.All(raw.AsSpan(1448, 8).ToArray(), static value => Assert.Equal(0, value));
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x7A21C57FUL, cp.CheckpointVer);
            Assert.Equal(0x105u, cp.CkptFlags);
            Assert.Equal(0x3000UL, cp.UserBlockCount);
            Assert.Equal(11UL, cp.ValidBlockCount);
            Assert.Equal(4u, cp.ValidNodeCount);
            Assert.Equal(4u, cp.ValidInodeCount);
            Assert.Equal(10u, cp.RsvdSegmentCount);
            Assert.Equal(16u, cp.OverprovSegmentCount);
            Assert.Equal(34u, cp.FreeSegmentCount);
            Assert.Equal([0u, 1u, 2u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurNodeSegno);
            Assert.Equal([3u, 19u, 9u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurDataSegno);
            Assert.Equal([4, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([7, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            Assert.Equal(7u, cp.NextFreeNid);
            var root = ReadInode(path, layout.MainBlkaddr);
            Assert.Equal((ushort)0x41ED, root.Mode);
            Assert.Equal(2u, root.Links);
            Assert.Equal((ushort)8, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr + 3 * 512, root.Addr[2]);
        });
    }

    [Fact]
    public void Format_AndroidBuildLabel96MiB_MatchesOfficialAndroidLabelBaseline()
    {
        var configuration = CreateAndroidConfiguration("probe", F2fsPlannerFeature.None);
        FormatAndAssert(configuration, AndroidEmptyLabel96MiBHash, (path, _) =>
        {
            Assert.Equal("probe", ReadSuperblock(path).VolumeName);
        });
    }

    [Fact]
    public void Format_AndroidSystemReadOnly96MiB_MatchesOfficialAndroidSystemEmptyBaseline()
    {
        var configuration = CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro"));
        FormatAndAssert(configuration, AndroidSystemEmpty96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x4018u, sb.Feature);
            Assert.Equal([0u, 0u, 0u], sb.QuotaInodeNumbers);
            Assert.Equal(1, sb.HotExtensionCount);
            Assert.Equal(AndroidKernelVersion, ReadVersionString(sb));
            Assert.Equal(2u, sb.Segment0Blkaddr);
            Assert.Equal(2u, sb.CpBlkaddr);
            Assert.Equal(0u, sb.SegmentCountSsa);
            Assert.Equal(41u, sb.SegmentCountMain);
            Assert.Equal(41u, sb.SectionCount);
            Assert.Equal(3074u, sb.SsaBlkaddr);
            Assert.Equal(3074u, sb.MainBlkaddr);
            Assert.Equal(0u, layout.ReservedSegments);
            Assert.Equal(0d, layout.Overprovision);
            Assert.Equal([0u, 0u, 0u, 40u, 0u, 0u], layout.CurSeg);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x7A21C57FUL, cp.CheckpointVer);
            Assert.Equal(0x105u, cp.CkptFlags);
            Assert.Equal(0u, cp.RsvdSegmentCount);
            Assert.Equal(6u, cp.OverprovSegmentCount);
            Assert.Equal(17920UL, cp.UserBlockCount);
            Assert.Equal(39u, cp.FreeSegmentCount);
            Assert.Equal(2UL, cp.ValidBlockCount);
            Assert.Equal(1u, cp.ValidNodeCount);
            Assert.Equal(1u, cp.ValidInodeCount);
            Assert.Equal(4u, cp.NextFreeNid);
            Assert.Equal([40u, 0u, 0u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurNodeSegno);
            Assert.Equal([0u, 0u, 0u, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], cp.CurDataSegno);
            Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            var root = ReadInode(path, layout.MainBlkaddr + 40 * 512);
            Assert.Equal((ushort)0x41ED, root.Mode);
            Assert.Equal(2u, root.Links);
            Assert.Equal(4096UL, root.Size);
            Assert.Equal(2UL, root.Blocks);
            Assert.Equal((ushort)8, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr, root.Addr[2]);
            var dentries = F2fsDirectoryEntry.ParseBlock(ReadBlock(path, layout.MainBlkaddr));
            Assert.Equal([".", ".."], dentries.Select(static entry => entry.Name));
            Assert.All(dentries, static entry => Assert.Equal(3u, entry.Ino));
        });
    }

    [Fact]
    public void Format_AndroidSystemWithCompression96MiB_MatchesWslOracleBaseline()
    {
        var configuration = CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro,compression"));
        FormatAndAssert(configuration, AndroidSystemCompression96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x6018u, sb.Feature);
            Assert.Equal(2u, sb.Segment0Blkaddr);
            Assert.Equal(0u, sb.SegmentCountSsa);
            Assert.Equal(41u, sb.SegmentCountMain);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x105u, cp.CkptFlags);
            Assert.Equal(0u, cp.RsvdSegmentCount);
            Assert.Equal(6u, cp.OverprovSegmentCount);
            Assert.Equal([0u, 0u, 0u, 40u, 0u, 0u], layout.CurSeg);
            var root = ReadInode(path, layout.MainBlkaddr + 40 * 512);
            Assert.Equal((ushort)36, root.ExtraIsize);
            Assert.Equal(layout.MainBlkaddr, root.Addr[9]);
        });
    }

    [Fact]
    public void Format_AndroidBuildWithoutAndroidDefaults96MiB_MatchesWslOracleBaseline()
    {
        var configuration = CreateBaselineConfiguration(96 * MiB) with
        {
            Version = AndroidKernelVersion,
            WithAndroid = true,
        };
        FormatAndAssert(configuration, AndroidNoDefaults96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0u, sb.Feature);
            Assert.Equal(1, sb.HotExtensionCount);
            Assert.Equal(AndroidKernelVersion, ReadVersionString(sb));
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(2UL, cp.ValidBlockCount);
            Assert.Equal(4u, cp.NextFreeNid);
        });
    }

    [Fact]
    public void Format_NonAndroidReadOnlyWithQuotaInodes96MiB_MatchesWslOracleBaseline()
    {
        var configuration = CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro"),
        };
        FormatAndAssert(configuration, ReadOnlyWithQuota96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x4098u, sb.Feature);
            Assert.Equal([0u, 0u, 4u], sb.QuotaInodeNumbers);
            Assert.Equal(2u, sb.Segment0Blkaddr);
            Assert.Equal(0u, sb.SegmentCountSsa);
            Assert.Equal(41u, sb.SegmentCountMain);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(0u, cp.RsvdSegmentCount);
            Assert.Equal(6u, cp.OverprovSegmentCount);
            Assert.Equal(17920UL, cp.UserBlockCount);
            Assert.Equal(39u, cp.FreeSegmentCount);
            Assert.Equal(5UL, cp.ValidBlockCount);
            Assert.Equal(2u, cp.ValidNodeCount);
            Assert.Equal(5u, cp.NextFreeNid);
            Assert.Equal([2, 0, 0, 0, 0, 0, 0, 0], cp.CurNodeBlkoff);
            Assert.Equal([3, 0, 0, 0, 0, 0, 0, 0], cp.CurDataBlkoff);
            var root = ReadInode(path, layout.MainBlkaddr + 40 * 512);
            Assert.Equal(layout.MainBlkaddr, root.Addr[2]);
            var firstQuota = ReadInode(path, layout.MainBlkaddr + 40 * 512 + 1);
            Assert.Equal((ushort)0x8180, firstQuota.Mode);
            Assert.Equal(layout.MainBlkaddr + 1, firstQuota.Addr[2]);
        });
    }

    [Fact]
    public void Format_CasefoldStrictEncoding96MiB_MatchesWslOracleBaseline()
    {
        Assert.Equal((F2fsPlannerEncoding.Utf8, (ushort)0), F2fsPlannerEncoding.Parse("utf8"));
        Assert.Equal((F2fsPlannerEncoding.Utf8, F2fsPlannerEncoding.StrictModeFlag), F2fsPlannerEncoding.Parse("utf8:strict"));
        Assert.Equal((F2fsPlannerEncoding.Utf8, (ushort)0), F2fsPlannerEncoding.Parse("utf8:strict,nostrict"));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsPlannerEncoding.Parse("utf16"));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsPlannerEncoding.Parse("utf8:compact"));
        var parsed = F2fsPlannerEncoding.Parse("utf8:strict");
        var configuration = CreateBaselineConfiguration(96 * MiB) with
        {
            Features = F2fsPlannerFeature.Casefold,
            Encoding = parsed.Encoding,
            EncodingFlags = parsed.Flags,
        };
        FormatAndAssert(configuration, CasefoldStrict96MiBHash, (path, _) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x1000u, sb.Feature);
            Assert.Equal((ushort)1, sb.Encoding);
            Assert.Equal((ushort)1, sb.EncodingFlags);
        });
    }

    [Fact]
    public void ResolveOptions_CasefoldAndProjectIdBuildDefaults_MatchAddDefaultOptionsOrder()
    {
        var androidCasefold = F2fsPlannerGeometry.Prepare(CreateAndroidConfiguration("", F2fsPlannerFeature.None) with
        {
            CasefoldDefaults = true,
            ProjectIdDefaults = true,
        });
        Assert.Equal(0x1499u, androidCasefold.FeatureWord);
        Assert.Equal(7u, androidCasefold.QuotaBits);
        Assert.Equal(1u, androidCasefold.DisabledFeature);
        Assert.Equal((ushort)1, androidCasefold.Encoding);
        Assert.Equal((ushort)0, androidCasefold.EncodingFlags);
        Assert.Equal(0u, androidCasefold.RootUid);
        Assert.Equal(0u, androidCasefold.RootGid);
        Assert.Equal([4u, 5u, 6u], androidCasefold.QuotaInodeNumbers);
        var androidReadOnly = F2fsPlannerGeometry.Prepare(CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro")) with
        {
            CasefoldDefaults = true,
            ProjectIdDefaults = true,
        });
        Assert.Equal(0x4018u, androidReadOnly.FeatureWord);
        Assert.Equal(0u, androidReadOnly.QuotaBits);
        Assert.Equal((ushort)0, androidReadOnly.Encoding);
        Assert.Equal([0u, 0u, 0u], androidReadOnly.QuotaInodeNumbers);
        var nonAndroidCasefold = F2fsPlannerGeometry.Prepare(CreateBaselineConfiguration(96 * MiB) with
        {
            Version = AndroidKernelVersion,
            CasefoldDefaults = true,
            ProjectIdDefaults = true,
            EncodingFlags = 0,
        });
        Assert.Equal(0x1098u, nonAndroidCasefold.FeatureWord);
        Assert.Equal(7u, nonAndroidCasefold.QuotaBits);
        Assert.Equal((ushort)1, nonAndroidCasefold.Encoding);
    }
    [Fact]
    public void Format_AndroidCasefoldDefaults96MiB_MatchesOfficialAndroidCasefoldBaseline()
    {
        var variant = CreateAndroidConfiguration("", F2fsPlannerFeature.None) with
        {
            CasefoldDefaults = true,
            ProjectIdDefaults = true,
        };
        FormatAndAssert(variant, AndroidCasefoldEmpty96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x1499u, sb.Feature);
            Assert.Equal((ushort)1, sb.Encoding);
            Assert.Equal((ushort)0, sb.EncodingFlags);
            Assert.Equal([4u, 5u, 6u], sb.QuotaInodeNumbers);
            Assert.Equal(1, sb.HotExtensionCount);
            Assert.Equal(AndroidKernelVersion, ReadVersionString(sb));
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x105u, cp.CkptFlags);
            Assert.Equal(11UL, cp.ValidBlockCount);
            Assert.Equal(0x7A21C57FUL, cp.CheckpointVer);
        });
        var explicitCasefold = CreateAndroidConfiguration("", F2fsPlannerFeature.Casefold) with { Encoding = 1 };
        FormatAndAssert(explicitCasefold, AndroidCasefoldEmpty96MiBHash, (path, _) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x1499u, sb.Feature);
            Assert.Equal((ushort)1, sb.Encoding);
        });
    }

    [Fact]
    public void Format_AndroidCasefoldVariantWithoutAndroidDefaults96MiB_MatchesOfficialBaseline()
    {
        var configuration = new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = 96 * MiB,
            FixedTime = (long)BuildTime,
            Version = AndroidKernelVersion,
            RootUid = 1000,
            RootGid = 1000,
            Uuid = Guid.Empty,
            VolumeLabel = "",
            FakeSeed = true,
            Trimmed = true,
            WithAndroid = true,
            CasefoldDefaults = true,
            ProjectIdDefaults = true,
        };
        FormatAndAssert(configuration, AndroidCasefoldVariant96MiBHash, (path, layout) =>
        {
            var sb = ReadSuperblock(path);
            Assert.Equal(0x1098u, sb.Feature);
            Assert.Equal((ushort)1, sb.Encoding);
            Assert.Equal([4u, 5u, 6u], sb.QuotaInodeNumbers);
            Assert.Equal(1, sb.HotExtensionCount);
            Assert.Equal(AndroidKernelVersion, ReadVersionString(sb));
            Assert.Equal(1000u, ReadInode(path, layout.MainBlkaddr).Uid);
            var cp = ReadCheckpoint(path, layout);
            Assert.Equal(0x185u, cp.CkptFlags);
            Assert.Equal(11UL, cp.ValidBlockCount);
        });
    }
    private static F2fsPlannerConfiguration CreateBaselineConfiguration(ulong sizeBytes) => new()
    {
        DeviceSizeBytes = sizeBytes,
        FixedTime = (long)BuildTime,
        Version = OracleKernelVersion,
        RootUid = 0,
        RootGid = 0,
        Uuid = Guid.Empty,
        VolumeLabel = "probe",
        FakeSeed = true,
        Trimmed = true,
    };

    private static F2fsPlannerConfiguration CreateAndroidConfiguration(string label, F2fsPlannerFeature features) => new()
    {
        DeviceSizeBytes = 96 * MiB,
        FixedTime = (long)BuildTime,
        Version = AndroidKernelVersion,
        RootUid = 0,
        RootGid = 0,
        Uuid = Guid.Empty,
        VolumeLabel = label,
        FakeSeed = true,
        Trimmed = true,
        Features = features,
        WithAndroid = true,
        AndroidDefaults = true,
    };

    private static string ReadVersionString(F2fsSuperblock superblock)
    {
        var length = Encoding.UTF8.GetByteCount(AndroidKernelVersion);
        Assert.All(superblock.Version[length..], static value => Assert.Equal(0, value));
        return Encoding.UTF8.GetString(superblock.Version[..length]);
    }
    private static void FormatAndAssert(F2fsPlannerConfiguration configuration, string expectedHash, Action<string, F2fsPlannerLayout>? inspect = null)
    {
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.img");
        var layout = F2fsMkfsPlanner.Format(imagePath, configuration);
        Assert.Equal(layout.ImageBytes, (ulong)new FileInfo(imagePath).Length);
        using (var stream = File.OpenRead(imagePath))
        {
            Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(stream)));
        }

        inspect?.Invoke(imagePath, layout);
    }

    private static byte[] ReadBlock(string path, uint blockAddress)
    {
        var buffer = new byte[4096];
        using var stream = File.OpenRead(path);
        stream.Position = (long)blockAddress * 4096;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static byte[] ReadSuperblockBytes(string path)
    {
        var buffer = new byte[3072];
        using var stream = File.OpenRead(path);
        stream.Position = 1024;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static F2fsSuperblock ReadSuperblock(string path) => F2fsSuperblock.FromBytes(ReadSuperblockBytes(path));

    private static F2fsCheckpoint ReadCheckpoint(string path, F2fsPlannerLayout layout)
        => F2fsCheckpoint.FromBytes(ReadBlock(path, layout.CpBlkaddr));

    private static F2fsInode ReadInode(string path, uint blockAddress) => F2fsInode.FromBytes(ReadBlock(path, blockAddress));
}