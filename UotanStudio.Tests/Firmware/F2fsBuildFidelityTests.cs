using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsBuildFidelityTests
{
    private const long BuildTimeSeconds = 1_700_000_000;
    private const long MiB = 1024L * 1024;
    private const string KernelVersion = "uotan-f2fs-fidelity-kernel";

    [Fact]
    public void Build_HighUidGid_RoundTripsForRootAndFsConfigEntries()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "high ids");
        var configPath = Path.Combine(temp.Path, "fs_config");
        File.WriteAllText(configPath, "a.txt 3000000000 4000000000 0751\n");
        var imagePath = Path.Combine(temp.Path, "ids.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            RootUid = 0x12345678,
            RootGid = 0x9ABCDEF0,
            FsConfigPath = configPath,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var root = entries.Single(static entry => entry.Path == ".");
        Assert.Equal(0x12345678u, root.Uid);
        Assert.Equal(0x9ABCDEF0u, root.Gid);
        var file = entries.Single(static entry => entry.Path == "a.txt");
        Assert.Equal(3000000000u, file.Uid);
        Assert.Equal(4000000000u, file.Gid);
        Assert.Equal((ushort)(0x8000 | 0x1E9), file.Mode);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "a.txt")), ReadEntry(parser, "a.txt"));
    }

    [Fact]
    public void Build_NonSelinuxXattrsAndAcl_RoundTripAndOverrideFileContexts()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "a.txt"), "xattr file");
        File.WriteAllText(Path.Combine(source, "sub", "b.txt"), "nested");
        var policyPath = Path.Combine(temp.Path, "file_contexts");
        File.WriteAllLines(policyPath, ["/ u:object_r:engine_root:s0", "/.* u:object_r:engine_file:s0"]);
        var imagePath = Path.Combine(temp.Path, "xattrs.img");
        var acl = new byte[] { 2, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        var xattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal)
        {
            [string.Empty] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["security.selinux"] = Encoding.UTF8.GetBytes("u:object_r:rootfs:s0"),
                ["user.root_note"] = [1, 2, 3],
            },
            ["a.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["user.note"] = Encoding.UTF8.GetBytes("hello"),
                ["trusted.tag"] = [7, 8],
                ["system.posix_acl_access"] = acl,
                ["security.selinux"] = Encoding.UTF8.GetBytes("u:object_r:direct_file:s0"),
            },
            ["sub/b.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["user.sub"] = [9],
            },
        };
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            FileContextsPath = policyPath,
            FileXattrs = xattrs,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var root = entries.Single(static entry => entry.Path == ".");
        Assert.NotNull(root.Xattrs);
        Assert.Equal(Encoding.UTF8.GetBytes("u:object_r:rootfs:s0"), root.Xattrs!["security.selinux"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, root.Xattrs["user.root_note"]);
        var file = entries.Single(static entry => entry.Path == "a.txt");
        Assert.NotNull(file.Xattrs);
        Assert.Equal(Encoding.UTF8.GetBytes("hello"), file.Xattrs!["user.note"]);
        Assert.Equal(new byte[] { 7, 8 }, file.Xattrs["trusted.tag"]);
        Assert.Equal(acl, file.Xattrs["system.posix_acl_access"]);
        Assert.Equal(Encoding.UTF8.GetBytes("u:object_r:direct_file:s0"), file.Xattrs["security.selinux"]);
        var nested = entries.Single(static entry => entry.Path == "sub/b.txt");
        Assert.Equal(new byte[] { 9 }, nested.Xattrs!["user.sub"]);
        Assert.Equal(Encoding.UTF8.GetBytes("u:object_r:engine_file:s0"), nested.Xattrs["security.selinux"]);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "a.txt")), ReadEntry(parser, "a.txt"));
    }

    [Fact]
    public void Build_XattrExceedingNodeCapacity_FailsWithoutPublishing()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "x");
        var imagePath = Path.Combine(temp.Path, "xattr-overflow.img");
        var error = Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsBuilder.Build(source, imagePath,
            new F2fsOptions
            {
                Profile = F2fsProfile.Standard,
                BuildTime = BuildTimeSeconds,
                Uuid = Guid.Empty,
                KernelVersion = KernelVersion,
                FileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal)
                {
                    ["a.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                    {
                        ["user.big"] = new byte[5000],
                    },
                },
                ImageSizeBytes = 64 * MiB,
                CancellationToken = TestContext.Current.CancellationToken,
            }));
        Assert.Contains("capacity", error.Message);
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void Build_SubSecondTimestampsAndCrtime_RoundTrip()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var path = Path.Combine(source, "time.txt");
        File.WriteAllText(path, "timestamp");
        var writeTime = new DateTime(2024, 6, 15, 12, 34, 56, DateTimeKind.Utc).AddTicks(7890123);
        File.SetLastWriteTimeUtc(path, writeTime);
        File.SetCreationTimeUtc(path, writeTime);
        var imagePath = Path.Combine(temp.Path, "time.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeature.ExtraAttr | F2fsFeature.InodeCrtime,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        var expectedSeconds = new DateTimeOffset(writeTime).ToUnixTimeSeconds();
        const uint expectedNanoseconds = 789_012_300;
        using var parser = new F2fsParser(imagePath);
        var entry = parser.ListEntriesWithRoot().Single(static item => item.Path == "time.txt");
        Assert.NotNull(entry.Metadata?.ModificationTime);
        Assert.Equal(expectedSeconds, entry.Metadata!.ModificationTime!.Seconds);
        Assert.Equal(expectedNanoseconds, entry.Metadata.ModificationTime.Nanoseconds);
        Assert.NotNull(entry.Metadata.BirthTime);
        Assert.Equal(expectedSeconds, entry.Metadata.BirthTime!.Seconds);
        Assert.Equal(expectedNanoseconds, entry.Metadata.BirthTime.Nanoseconds);
    }

    [Fact]
    public void Build_FixedBuildTime_ZeroesNanosecondsAndStampsCrtime()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var path = Path.Combine(source, "fixed.txt");
        File.WriteAllText(path, "fixed");
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeSeconds(BuildTimeSeconds + 500).UtcDateTime.AddTicks(1234567));
        var imagePath = Path.Combine(temp.Path, "fixed.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeature.ExtraAttr | F2fsFeature.InodeCrtime,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entry = parser.ListEntriesWithRoot().Single(static item => item.Path == "fixed.txt");
        Assert.Equal(BuildTimeSeconds, entry.Metadata!.ModificationTime!.Seconds);
        Assert.Equal(0u, entry.Metadata.ModificationTime.Nanoseconds);
        Assert.Equal(BuildTimeSeconds, entry.Metadata.AccessTime!.Seconds);
        Assert.Equal(0u, entry.Metadata.AccessTime.Nanoseconds);
        Assert.Equal(BuildTimeSeconds, entry.Metadata.ChangeTime!.Seconds);
        Assert.Equal(0u, entry.Metadata.ChangeTime.Nanoseconds);
        Assert.Equal(BuildTimeSeconds, entry.Metadata.BirthTime!.Seconds);
        Assert.Equal(0u, entry.Metadata.BirthTime.Nanoseconds);
    }

    [Fact]
    public void Build_HostHardlinks_ShareOneInodeAndLinkCount()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var content = new byte[10_000];
        for (var i = 0; i < content.Length; i++)
        {
            content[i] = (byte)(i % 251);
        }

        var a = Path.Combine(source, "a.bin");
        var b = Path.Combine(source, "b.bin");
        var c = Path.Combine(source, "c.bin");
        File.WriteAllBytes(a, content);
        File.CreateHardLink(b, a);
        File.WriteAllBytes(c, content);
        var imagePath = Path.Combine(temp.Path, "hardlinks.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var entryA = entries.Single(static entry => entry.Path == "a.bin");
        var entryB = entries.Single(static entry => entry.Path == "b.bin");
        var entryC = entries.Single(static entry => entry.Path == "c.bin");
        Assert.Equal(entryA.Inode, entryB.Inode);
        Assert.NotEqual(entryA.Inode, entryC.Inode);
        Assert.Equal(2u, entryA.Metadata!.LinkCount);
        Assert.Equal(2u, entryB.Metadata!.LinkCount);
        Assert.Equal(1u, entryC.Metadata!.LinkCount);
        Assert.Equal(content, ReadEntry(parser, "a.bin"));
        Assert.Equal(content, ReadEntry(parser, "b.bin"));
        Assert.Equal(content, ReadEntry(parser, "c.bin"));
    }

    [Fact]
    public void Build_PreservedPlanXattrsOwnersAndTimestamps_RoundTrip()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "planned");
        var modification = new FileSystemTimestamp(BuildTimeSeconds + 123, 456_000_000);
        var access = new FileSystemTimestamp(BuildTimeSeconds + 120, 111_000_000);
        var change = new FileSystemTimestamp(BuildTimeSeconds + 121, 222_000_000);
        var birth = new FileSystemTimestamp(BuildTimeSeconds + 100, 333_000_000);
        var manifest = new FileSystemPreservationData
        {
            Format = "F2FS",
            ParsedEntries =
            [
                new()
                {
                    Path = ".",
                    Mode = 0x41ED,
                    Xattrs = new(StringComparer.Ordinal)
                    {
                        ["security.selinux"] = Encoding.UTF8.GetBytes("u:object_r:plan_root:s0"),
                        ["user.root"] = [4, 5],
                    },
                },
                new()
                {
                    Path = "a.txt",
                    Mode = 0x81A4,
                    Uid = 3000000010,
                    Gid = 4000000010,
                    Metadata = new FileSystemInodeMetadata
                    {
                        ModificationTime = modification,
                        AccessTime = access,
                        ChangeTime = change,
                        BirthTime = birth,
                    },
                    Xattrs = new(StringComparer.Ordinal)
                    {
                        ["security.selinux"] = Encoding.UTF8.GetBytes("u:object_r:plan_file:s0"),
                        ["user.note"] = Encoding.UTF8.GetBytes("planned note"),
                        ["system.posix_acl_access"] = [2, 0, 0, 0],
                    },
                },
            ],
        };
        var plan = new FileSystemEditPlan(source, manifest, new(StringComparer.Ordinal) { ["a.txt"] = "file:planned" });
        using var scope = plan.Enter();
        var imagePath = Path.Combine(temp.Path, "planned.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeature.ExtraAttr | F2fsFeature.InodeCrtime,
            RootUid = 0x11112222,
            RootGid = 0x33334444,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var root = entries.Single(static entry => entry.Path == ".");
        Assert.Equal(0x11112222u, root.Uid);
        Assert.Equal(0x33334444u, root.Gid);
        Assert.Equal(Encoding.UTF8.GetBytes("u:object_r:plan_root:s0"), root.Xattrs!["security.selinux"]);
        Assert.Equal(new byte[] { 4, 5 }, root.Xattrs["user.root"]);
        var file = entries.Single(static entry => entry.Path == "a.txt");
        Assert.Equal(3000000010u, file.Uid);
        Assert.Equal(4000000010u, file.Gid);
        Assert.Equal(modification, file.Metadata!.ModificationTime);
        Assert.Equal(access, file.Metadata.AccessTime);
        Assert.Equal(change, file.Metadata.ChangeTime);
        Assert.Equal(birth, file.Metadata.BirthTime);
        Assert.Equal(Encoding.UTF8.GetBytes("planned note"), file.Xattrs!["user.note"]);
        Assert.Equal(new byte[] { 2, 0, 0, 0 }, file.Xattrs["system.posix_acl_access"]);
        Assert.Equal(Encoding.UTF8.GetBytes("u:object_r:plan_file:s0"), file.Xattrs["security.selinux"]);
        Assert.Equal("planned"u8.ToArray(), ReadEntry(parser, "a.txt"));
    }

    private static byte[] ReadEntry(F2fsParser parser, string path)
    {
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }
}