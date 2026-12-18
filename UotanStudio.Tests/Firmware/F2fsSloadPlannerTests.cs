using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsSloadPlannerTests
{
    private const long BuildTime = 1_700_000_000;

    private const string OracleKernelVersion = "Linux version 6.18.58.1-microsoft-standard-WSL2 (root@6869314ecc53) (gcc (GCC) 13.2.0, GNU ld (GNU Binutils) 2.41) #1 SMP PREEMPT_DYNAMIC Tue Oct 27 00:24:11 UTC 2026";

    private const string AndroidKernelVersion = "6.18.58.1-microsoft-standard-WSL2";

    private const string PlainBaselineHash = "33DC86804B0A85B4C80BA727CE1F7674B93171F2022C6683F2FB0ACD1967A3E0";

    private const string PlainPreservedOwnersHash = "5B24676EFD4E8EAC104C469A5BDCE290257FC12F407C54C0824A0DF4B4716D31";

    private const string EmptyTreeBaselineHash = "D82C45AABCCD0C22C0710B77939B366D93B692731C2B53485CE5598D6C6020D4";

    private const string MetaBaselineHash = "62C313A401FB8D7D28238A7501E865E504F0AC1BF00C851A4B3BCB310EF85118";

    private const string AndroidPlainNoSymHash = "1F7425E133EB7FF537FD82F222E18F861BD003FF9035DE26FDB660A594766BFC";

    private const string AndroidPlainHash = "4007198BBFC6E2C7127CE0A789EF3C2B4E381C3F5C4462A956FD0B9C5181921E";

    private const string AndroidMetaHash = "3171A29D6262053FCE053E40E9210FB5E7E185DCCE41617B5B417D7EC95BDF87";

    private const string AndroidEmptyTreeHash = "0F56F3A9FDF6DA9C15CBB59F38A970E432540CF3C26FC8D550A5A4BF50A222DF";

    private const string AndroidCompressDataHash = "8DDE6E78FAA0570567D53EF0320ECB031811EC94675B78B11F8629262C76F8EB";

    private const string AndroidSystemHash = "6983B75019521EB5477DF9446CF785C88C90F719686A3D297F31BEBFEEA83CED";

    private const string AndroidCompressHash = "3F04CC729BCDE6EE3277A59EF4B88004F702B64FE1EC5C32E0F8E90D4AAB4C7A";

    private const string AndroidSystemFsConfigHash = "49626D12EE80DBA506519D89039D89710E77E870A14268DF8559233991F4C9CF";

    [Fact]
    public void Run_PlainTree_MatchesOfficialSloadBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "plain.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var result = F2fsSloadPlanner.Run(imagePath, CreatePlainManifest());
        Assert.Equal(0x7A21C57Fu, result.CheckpointVersion);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0x3F3u, result.ValidBlockCount);
        Assert.Equal(8u, result.ValidNodeCount);
        Assert.Equal(7u, result.ValidInodeCount);
        Assert.Equal(31u, result.FreeSegmentCount);
        Assert.Equal([5u, 7u, 10u, 4u, 8u, 1u], result.CurSeg);
        Assert.Equal(PlainBaselineHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_EmptyTree_MatchesOfficialSloadBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "emptytree.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var manifest = new F2fsSloadManifest { RootChildren = [], FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(2u, result.ValidBlockCount);
        Assert.Equal(1u, result.ValidNodeCount);
        Assert.Equal(EmptyTreeBaselineHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_PlainTreeWithPreservedOwners_MatchesOfficialBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "plainP.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var result = F2fsSloadPlanner.Run(imagePath, CreatePlainManifest(1000, 1000));
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0x3F3u, result.ValidBlockCount);
        Assert.Equal(PlainPreservedOwnersHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_MetaTree_MatchesOfficialSloadBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "meta.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var manifest = new F2fsSloadManifest { RootChildren = CreateMetaEntries(), FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(5u, result.ValidBlockCount);
        Assert.Equal(4u, result.ValidNodeCount);
        Assert.Equal(4u, result.ValidInodeCount);
        Assert.Equal(MetaBaselineHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_CompressedPlainTree_MatchesOfficialClusterStructureAndDecodesContent()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "compress.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration() with { Features = F2fsPlannerFeatures.Parse("extra_attr,compression") });
        var options = new F2fsSloadOptions { Compression = new F2fsSloadCompressionOptions { Enabled = true } };
        var result = F2fsSloadPlanner.Run(imagePath, CreatePlainManifest(), options);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0x3F3u, result.ValidBlockCount);
        Assert.Equal(8u, result.ValidNodeCount);
        Assert.Equal(7u, result.ValidInodeCount);
        Assert.Equal(32u, result.FreeSegmentCount);
        Assert.Equal([5u, 6u, 8u, 4u, 7u, 1u], result.CurSeg);
        AssertCompressedLargeFile(imagePath);
    }

    [Fact]
    public void Run_AndroidPlainNoSymTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-plainnosym.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, CreateAndroidSloadOptions());
        Assert.Equal(0x381u, result.CheckpointFlags);
        Assert.Equal(0x3FBu, result.ValidBlockCount);
        Assert.Equal(10u, result.ValidNodeCount);
        Assert.Equal(9u, result.ValidInodeCount);
        Assert.Equal(0x1Eu, result.FreeSegmentCount);
        Assert.Equal([5u, 7u, 10u, 4u, 8u, 1u], result.CurSeg);
        Assert.Equal(AndroidPlainNoSymHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidPlainTree_AppliesDefaultFsConfigAndMatchesOfficialBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-plain.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainEntries(), FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, CreateAndroidSloadOptions());
        Assert.Equal(0x381u, result.CheckpointFlags);
        Assert.Equal(0x3FCu, result.ValidBlockCount);
        Assert.Equal(11u, result.ValidNodeCount);
        Assert.Equal(10u, result.ValidInodeCount);
        Assert.Equal(AndroidPlainHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidMetaTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-meta.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = CreateMetaEntries(), FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, CreateAndroidSloadOptions());
        Assert.Equal(0x381u, result.CheckpointFlags);
        Assert.Equal(0xEu, result.ValidBlockCount);
        Assert.Equal(7u, result.ValidNodeCount);
        Assert.Equal(7u, result.ValidInodeCount);
        Assert.Equal(0x1Fu, result.FreeSegmentCount);
        Assert.Equal([5u, 6u, 7u, 4u, 8u, 1u], result.CurSeg);
        Assert.Equal(AndroidMetaHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidEmptyTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-emptytree.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = [], FixedTime = BuildTime };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, CreateAndroidSloadOptions());
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0xBu, result.ValidBlockCount);
        Assert.Equal(4u, result.ValidNodeCount);
        Assert.Equal(4u, result.ValidInodeCount);
        Assert.Equal(0x20u, result.FreeSegmentCount);
        Assert.Equal([4u, 5u, 6u, 7u, 8u, 1u], result.CurSeg);
        Assert.Equal(AndroidEmptyTreeHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidCompressedDataTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-compress-data.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,compression")));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var options = CreateAndroidSloadOptions() with
        {
            Compression = new F2fsSloadCompressionOptions { Enabled = true },
        };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, options);
        Assert.Equal(0x381u, result.CheckpointFlags);
        Assert.Equal(0x3FBu, result.ValidBlockCount);
        Assert.Equal(10u, result.ValidNodeCount);
        Assert.Equal(9u, result.ValidInodeCount);
        Assert.Equal(0x1Fu, result.FreeSegmentCount);
        Assert.Equal([5u, 6u, 8u, 4u, 7u, 1u], result.CurSeg);
        Assert.Equal(AndroidCompressDataHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidSystemReadOnlyTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-system.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro")));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var options = CreateAndroidSloadOptions() with { MountPoint = "/system" };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, options);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0x3F2u, result.ValidBlockCount);
        Assert.Equal(7u, result.ValidNodeCount);
        Assert.Equal(6u, result.ValidInodeCount);
        Assert.Equal(0x26u, result.FreeSegmentCount);
        Assert.Equal([1u, 0u, 0u, 40u, 0u, 0u], result.CurSeg);
        Assert.Equal(AndroidSystemHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidSystemCompressedTree_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-compress.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro,compression")));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var options = CreateAndroidSloadOptions() with
        {
            MountPoint = "/system",
            Compression = new F2fsSloadCompressionOptions { Enabled = true },
        };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, options);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(0x3F2u, result.ValidBlockCount);
        Assert.Equal(7u, result.ValidNodeCount);
        Assert.Equal(6u, result.ValidInodeCount);
        Assert.Equal(0x27u, result.FreeSegmentCount);
        Assert.Equal([0u, 0u, 0u, 40u, 0u, 0u], result.CurSeg);
        Assert.Equal(AndroidCompressHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_AndroidSystemWithCannedFsConfig_MatchesOfficialAndroidBaseline()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-system-fsconfig.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeatures.Parse("extra_attr,project_quota,ro")));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var fsConfig = new Dictionary<string, F2fsSloadFsConfigEntry>
        {
            ["system"] = new(0, 0, 0x1ED, 0),
            ["system/blob.bin"] = new(1000, 2000, 0x180, 0),
            ["system/hello.txt"] = new(1001, 2001, 0x1A4, 0),
            ["system/large.bin"] = new(1002, 2002, 0x1A0, 0x100000),
            ["system/subdir"] = new(1003, 2003, 0x1E8, 0),
            ["system/subdir/inner.txt"] = new(1004, 2004, 0x124, 0),
        };
        var options = CreateAndroidSloadOptions() with { MountPoint = "/system", FsConfig = fsConfig };
        var result = F2fsSloadPlanner.Run(imagePath, manifest, options);
        Assert.Equal(0x181u, result.CheckpointFlags);
        Assert.Equal(AndroidSystemFsConfigHash, HashFile(imagePath));
    }

    [Fact]
    public void Run_FileContexts_WritesInlineAndNodeXattrsInOfficialEncoding()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "selinux.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        const string rootLabel = "u:object_r:rootfs:s0";
        const string fileLabel = "u:object_r:system_file:s0";
        var policyPath = Path.Combine(temp.Path, "file_contexts");
        File.WriteAllLines(policyPath, ["/ u:object_r:rootfs:s0", "/hello.txt u:object_r:system_file:s0"]);
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File("hello.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        var options = CreateAndroidSloadOptions() with { FileContexts = SelinuxFileContexts.Open(policyPath) };
        F2fsSloadPlanner.Run(imagePath, manifest, options);
        var image = File.ReadAllBytes(imagePath);
        var natBlock = ReadU32(image, 1024 + 84);
        var rootBlock = ReadU32(image, checked((int)natBlock * 4096 + 3 * 9 + 5));
        var rootOffset = checked((int)rootBlock * 4096);
        var rootXattrNid = ReadU32(image, rootOffset + 76);
        Assert.NotEqual(0u, rootXattrNid);
        var rootXattrBlock = ReadU32(image, checked((int)natBlock * 4096 + (int)rootXattrNid * 9 + 5));
        AssertXattrStream(image.AsSpan(checked((int)rootXattrBlock * 4096)), rootLabel);
        var fileBlock = ReadU32(image, checked((int)natBlock * 4096 + 7 * 9 + 5));
        var fileOffset = checked((int)fileBlock * 4096);
        Assert.Equal(0u, ReadU32(image, fileOffset + 76));
        var inlineOffset = fileOffset + 360 + (923 - 50) * 4;
        AssertXattrStream(image.AsSpan(inlineOffset), fileLabel);
    }

    [Fact]
    public void Run_NoFileContexts_WritesNoLabelsForEntriesAndRoot()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "selinux-partial.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.File("a.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime),
                F2fsSloadEntry.File("b.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime),
            ],
            FixedTime = BuildTime,
        };
        F2fsSloadPlanner.Run(imagePath, manifest, CreateAndroidSloadOptions());
        using var parser = new F2fsParser(imagePath);
        foreach (var entry in parser.ListEntriesWithRoot())
        {
            Assert.True(entry.Xattrs is null || !entry.Xattrs.ContainsKey("security.selinux"));
        }
    }
    [Fact]
    public void Run_MissingCannedFsConfigEntry_FailsExplicitly()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-fsconfig-missing.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var fsConfig = new Dictionary<string, F2fsSloadFsConfigEntry>
        {
            ["blob.bin"] = new(1000, 2000, 0x180, 0),
        };
        var options = CreateAndroidSloadOptions() with { FsConfig = fsConfig };
        Assert.Throws<InvalidOperationException>(() => F2fsSloadPlanner.Run(imagePath, manifest, options));
    }

    [Fact]
    public void Run_SparseModeRequest_IsRejectedExplicitly()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "android-sparse.img");
        F2fsMkfsPlanner.Format(imagePath, CreateAndroidConfiguration("", F2fsPlannerFeature.None));
        var manifest = new F2fsSloadManifest { RootChildren = CreatePlainNoSymEntries(), FixedTime = BuildTime };
        var options = CreateAndroidSloadOptions() with { SparseMode = true };
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsSloadPlanner.Run(imagePath, manifest, options));
    }

    [Fact]
    public void CompressionOptions_NonLz4Algorithm_IsRejected()
    {
        var options = new F2fsSloadCompressionOptions { Enabled = true, Algorithm = (F2fsSloadCompressionAlgorithm)0 };
        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }

    [Fact]
    public void FromDirectory_ScansTreeWithExclusionsFixedTimeAndTraversalSizes()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "tree");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(Path.Combine(root, "b.txt"), "bb");
        File.WriteAllText(Path.Combine(root, "a.bin"), "a");
        File.WriteAllText(Path.Combine(root, "skip.log"), "skip");
        File.WriteAllText(Path.Combine(root, "sub", "c.txt"), "ccc");
        var options = new F2fsSloadMetadataOptions
        {
            FixedTime = BuildTime,
            ExcludedPaths = [Path.Combine(root, "skip.log")],
        };
        var manifest = F2fsSloadManifest.FromDirectory(root, options);
        Assert.Equal([1L, 2L, 3L], manifest.EnumeratePayloadSizes().ToArray());
        var top = manifest.RootChildren.Select(static entry => entry.Name).OrderBy(static name => name, StringComparer.Ordinal).ToArray();
        Assert.Equal(["a.bin", "b.txt", "sub"], top);
        var directory = manifest.RootChildren.Single(static entry => entry.Kind == F2fsSloadEntryKind.Directory);
        Assert.Equal(F2fsSloadEntryKind.Directory, directory.Kind);
        Assert.Equal((uint)BuildTime, directory.Mtime);
        Assert.Equal(0u, directory.Uid);
        Assert.Equal(0u, directory.Gid);
        var child = Assert.Single(directory.Children);
        Assert.Equal("c.txt", child.Name);
        Assert.Equal(3L, child.ResolveSize());
        Assert.Equal((uint)BuildTime, child.Mtime);
    }

    [Fact]
    public void Run_OverlongEntryName_IsRejectedBeforeMutatingImage()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "invalid.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var before = HashFile(imagePath);
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File(new string('a', 256), [1], mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        Assert.Throws<InvalidOperationException>(() => F2fsSloadPlanner.Run(imagePath, manifest));
        Assert.Equal(before, HashFile(imagePath));
    }

    private static void AssertCompressedLargeFile(string imagePath)
    {
        var image = File.ReadAllBytes(imagePath);
        var natBlock = ReadU32(image, 1024 + 84);
        var natEntry = checked((int)natBlock * 4096 + 6 * 9);
        var inodeBlock = ReadU32(image, natEntry + 5);
        var inodeOffset = checked((int)inodeBlock * 4096);
        Assert.Equal((ushort)0x81A4, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(inodeOffset)));
        Assert.Equal(0x21, image[inodeOffset + 3]);
        Assert.Equal((ushort)36, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(inodeOffset + 360)));
        Assert.Equal(4_096_123UL, BinaryPrimitives.ReadUInt64LittleEndian(image.AsSpan(inodeOffset + 16)));
        Assert.Equal(1003UL, BinaryPrimitives.ReadUInt64LittleEndian(image.AsSpan(inodeOffset + 24)));
        Assert.Equal(750UL, BinaryPrimitives.ReadUInt64LittleEndian(image.AsSpan(inodeOffset + 384)));
        Assert.Equal((byte)1, image[inodeOffset + 392]);
        Assert.Equal((byte)2, image[inodeOffset + 393]);
        Assert.Equal(4u, ReadU32(image, inodeOffset + 80));
        Assert.Equal(0u, ReadU32(image, inodeOffset + 348));
        Assert.Equal(0u, ReadU32(image, inodeOffset + 352));
        Assert.Equal(0u, ReadU32(image, inodeOffset + 356));
        var addressOffset = inodeOffset + 396;
        Assert.Equal(0xFFFFFFFEu, ReadU32(image, addressOffset));
        var dataBlock = ReadU32(image, addressOffset + 4);
        Assert.InRange(dataBlock, 4096u, (uint)(image.Length / 4096) - 1);
        Assert.Equal(0xFFFFFFFFu, ReadU32(image, addressOffset + 8));
        Assert.Equal(0xFFFFFFFFu, ReadU32(image, addressOffset + 12));
        Assert.Equal(0xFFFFFFFEu, ReadU32(image, addressOffset + 16));
        using var parser = new F2fsParser(new MemoryStream(image));
        using var output = new MemoryStream();
        parser.ReadFile("large.bin", output);
        Assert.Equal(BuildLargeContent(), output.ToArray());
    }

    private static void AssertXattrStream(ReadOnlySpan<byte> stream, string expectedLabel)
    {
        Assert.Equal(0xF2F52011u, BinaryPrimitives.ReadUInt32LittleEndian(stream));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(stream[4..]));
        Assert.Equal(6, stream[24]);
        Assert.Equal(7, stream[25]);
        Assert.Equal((ushort)expectedLabel.Length, BinaryPrimitives.ReadUInt16LittleEndian(stream[26..]));
        Assert.Equal("selinux"u8.ToArray(), stream.Slice(28, 7).ToArray());
        Assert.Equal(Encoding.UTF8.GetBytes(expectedLabel), stream.Slice(35, expectedLabel.Length).ToArray());
    }

    private static uint ReadU32(byte[] image, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(offset));

    private static F2fsPlannerConfiguration CreateMkfsConfiguration() => new()
    {
        DeviceSizeBytes = 96UL * 1024 * 1024,
        FixedTime = BuildTime,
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
        DeviceSizeBytes = 96UL * 1024 * 1024,
        FixedTime = BuildTime,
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

    private static F2fsSloadOptions CreateAndroidSloadOptions() => new()
    {
        WithAndroid = true,
        KernelVersion = AndroidKernelVersion,
        QuotaRebuildTime = BuildTime,
        QuotaRebuildUid = 0,
        QuotaRebuildGid = 0,
    };

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static byte[] BuildLargeContent()
    {
        var large = new byte[4_096_123];
        var unit = Encoding.ASCII.GetBytes("F2FS-PARITY-0123456789ABCDEF\n");
        for (var offset = 0; offset < large.Length; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, large.Length - offset);
            unit.AsSpan(0, count).CopyTo(large.AsSpan(offset));
        }

        return large;
    }

    private static List<F2fsSloadEntry> CreatePlainNoSymEntries()
    {
        return
        [
            F2fsSloadEntry.File("blob.bin", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], mtime: (uint)BuildTime),
            F2fsSloadEntry.File("hello.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime),
            F2fsSloadEntry.File("large.bin", BuildLargeContent(), mtime: (uint)BuildTime),
            F2fsSloadEntry.Directory("subdir",
                [F2fsSloadEntry.File("inner.txt", "inner file\n"u8, mtime: (uint)BuildTime)],
                mtime: (uint)BuildTime),
        ];
    }

    private static List<F2fsSloadEntry> CreatePlainEntries(ushort uid = 0, ushort gid = 0)
    {
        return
        [
            F2fsSloadEntry.File("blob.bin", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], uid: uid, gid: gid, mtime: (uint)BuildTime),
            F2fsSloadEntry.File("hello.txt", "Hello, F2FS parity!\n"u8, uid: uid, gid: gid, mtime: (uint)BuildTime),
            F2fsSloadEntry.File("large.bin", BuildLargeContent(), uid: uid, gid: gid, mtime: (uint)BuildTime),
            F2fsSloadEntry.Symlink("link", "hello.txt", uid: uid, gid: gid, mtime: (uint)BuildTime),
            F2fsSloadEntry.Directory("subdir",
                [F2fsSloadEntry.File("inner.txt", "inner file\n"u8, uid: uid, gid: gid, mtime: (uint)BuildTime)],
                uid: uid, gid: gid, mtime: (uint)BuildTime),
        ];
    }

    private static F2fsSloadManifest CreatePlainManifest(ushort uid = 0, ushort gid = 0) => new()
    {
        RootChildren = CreatePlainEntries(uid, gid),
        FixedTime = BuildTime,
    };

    private static List<F2fsSloadEntry> CreateMetaEntries()
    {
        return
        [
            F2fsSloadEntry.File("hard.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime, hardlinkKey: "hardlink:hard.txt"),
            F2fsSloadEntry.File("hello.txt", "Hello, F2FS parity!\n"u8, mtime: (uint)BuildTime, hardlinkKey: "hardlink:hard.txt"),
            F2fsSloadEntry.Special("pipe", mtime: (uint)BuildTime),
            F2fsSloadEntry.File("run.sh", "exec\n"u8, mode: 0x1ED, mtime: (uint)BuildTime),
            F2fsSloadEntry.File("中文.txt", "uni\n"u8, mtime: (uint)BuildTime),
        ];
    }
}