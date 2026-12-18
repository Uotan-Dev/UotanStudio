using System.Text;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsSelinuxTests
{
    private const long BuildTime = 1_700_000_000;

    private const string AndroidKernelVersion = "6.18.58.1-microsoft-standard-WSL2";

    private const string OracleKernelVersion = "Linux version 6.18.58.1-microsoft-standard-WSL2 (root@6869314ecc53) (gcc (GCC) 13.2.0, GNU ld (GNU Binutils) 2.41) #1 SMP PREEMPT_DYNAMIC Tue Oct 27 00:24:11 UTC 2026";

    private const string OracleSystemSelinuxHash = "35BFE8D0CFBA4F6B55C80E77D0E829285543021999ADA0DAE01889C912992D31";

    private const string OracleDataSelinuxHash = "F1DC1BCECC795B42CDDAFFB8725012BCD7B08B5BD72C2139ADC6E731FE07D571";

    [Fact]
    public void Run_FileContexts_ResolvesExactRegexTypePrefixAndLastMatch()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "labels.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var policy = CreatePolicy(temp, "file_contexts",
            "/ u:object_r:rootfs:s0",
            "/.* u:object_r:default_file:s0",
            "/a\\.txt u:object_r:exact_file:s0",
            "/a\\.txt -- u:object_r:typed_file:s0",
            "/etc(/.*)? u:object_r:etc_file:s0",
            "/etc -d u:object_r:etc_dir:s0",
            "/etc/conf -d u:object_r:wrong_dir:s0",
            "/run\\.sh u:object_r:wrong_type:s0",
            "/run\\.sh -- u:object_r:exec_file:s0");
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime),
                F2fsSloadEntry.File("run.sh", "r"u8, mode: 0x1ED, mtime: (uint)BuildTime),
                F2fsSloadEntry.Symlink("link", "a.txt", mtime: (uint)BuildTime),
                F2fsSloadEntry.Directory("etc", [F2fsSloadEntry.File("conf", "c"u8, mtime: (uint)BuildTime)], mtime: (uint)BuildTime),
            ],
            FixedTime = BuildTime,
        };
        F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions { FileContexts = SelinuxFileContexts.Open(policy) });
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:rootfs:s0");
        AssertLabel(labels, "a.txt", "u:object_r:typed_file:s0");
        AssertLabel(labels, "run.sh", "u:object_r:exec_file:s0");
        AssertLabel(labels, "link", "u:object_r:default_file:s0");
        AssertLabel(labels, "etc", "u:object_r:etc_dir:s0");
        AssertLabel(labels, "etc/conf", "u:object_r:etc_file:s0");
    }

    [Fact]
    public void Run_FileContexts_UnlistedPath_FailsFatal()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "miss.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var policy = CreatePolicy(temp, "file_contexts", "/ u:object_r:rootfs:s0");
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        var error = Assert.Throws<InvalidDataException>(() =>
            F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions { FileContexts = SelinuxFileContexts.Open(policy) }));
        Assert.Contains("///a.txt", error.Message);
        Assert.Contains("NoMatch", error.Message);
    }

    [Fact]
    public void Run_FileContexts_ExcludedNoneRule_FailsFatal()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "none.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var policy = CreatePolicy(temp, "file_contexts", "/ u:object_r:rootfs:s0", "/a.txt <<none>>");
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        var error = Assert.Throws<InvalidDataException>(() =>
            F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions { FileContexts = SelinuxFileContexts.Open(policy) }));
        Assert.Contains("Excluded", error.Message);
    }

    [Fact]
    public void Run_FileContexts_MultiplePaths_LaterFileOverridesEarlier()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "multi.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var first = CreatePolicy(temp, "first",
            "/ u:object_r:root_one:s0",
            "/a.txt u:object_r:first_file:s0");
        var second = CreatePolicy(temp, "second", "/a.txt u:object_r:second_file:s0");
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions
        {
            FileContexts = SelinuxFileContexts.Open([first, second]),
        });
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:root_one:s0");
        AssertLabel(labels, "a.txt", "u:object_r:second_file:s0");
    }

    [Fact]
    public void Run_FileContexts_MountPointControlsLookupPath()
    {
        using var temp = new TempDirectory();
        var manifest = new F2fsSloadManifest
        {
            RootChildren = [F2fsSloadEntry.File("hello.txt", "hello"u8, mtime: (uint)BuildTime)],
            FixedTime = BuildTime,
        };
        var defaultImage = Path.Combine(temp.Path, "default.img");
        F2fsMkfsPlanner.Format(defaultImage, CreateMkfsConfiguration());
        var defaultPolicy = CreatePolicy(temp, "default",
            "/ u:object_r:root_default:s0",
            "/hello.txt u:object_r:hello_default:s0");
        F2fsSloadPlanner.Run(defaultImage, manifest, new F2fsSloadOptions { FileContexts = SelinuxFileContexts.Open(defaultPolicy) });
        var defaultLabels = ReadLabels(defaultImage);
        AssertLabel(defaultLabels, string.Empty, "u:object_r:root_default:s0");
        AssertLabel(defaultLabels, "hello.txt", "u:object_r:hello_default:s0");

        var systemPolicy = CreatePolicy(temp, "system",
            "/system u:object_r:root_system:s0",
            "/system/hello.txt u:object_r:hello_system:s0");
        foreach (var mountPoint in new[] { "/system", "/system/" })
        {
            var systemImage = Path.Combine(temp.Path, "system-" + Guid.NewGuid().ToString("N") + ".img");
            F2fsMkfsPlanner.Format(systemImage, CreateMkfsConfiguration());
            F2fsSloadPlanner.Run(systemImage, manifest, new F2fsSloadOptions
            {
                MountPoint = mountPoint,
                FileContexts = SelinuxFileContexts.Open(systemPolicy),
            });
            var systemLabels = ReadLabels(systemImage);
            AssertLabel(systemLabels, string.Empty, "u:object_r:root_system:s0");
            AssertLabel(systemLabels, "hello.txt", "u:object_r:hello_system:s0");
        }

        var wrongImage = Path.Combine(temp.Path, "wrong.img");
        F2fsMkfsPlanner.Format(wrongImage, CreateMkfsConfiguration());
        var wrongError = Assert.Throws<InvalidDataException>(() =>
            F2fsSloadPlanner.Run(wrongImage, manifest, new F2fsSloadOptions
            {
                MountPoint = "/system",
                FileContexts = SelinuxFileContexts.Open(defaultPolicy),
            }));
        Assert.Contains("//system", wrongError.Message);
    }

    [Fact]
    public void Run_FileContexts_WithCannedFsConfig_AppliesAttributesAndLabels()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "fsconfig.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var policy = CreatePolicy(temp, "file_contexts",
            "/ u:object_r:rootfs:s0",
            "/a\\.txt u:object_r:file_a:s0",
            "/sub u:object_r:sub_dir:s0",
            "/sub/b\\.txt u:object_r:file_b:s0");
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime),
                F2fsSloadEntry.Directory("sub", [F2fsSloadEntry.File("b.txt", "b"u8, mtime: (uint)BuildTime)], mtime: (uint)BuildTime),
            ],
            FixedTime = BuildTime,
        };
        var fsConfig = new Dictionary<string, F2fsSloadFsConfigEntry>
        {
            ["a.txt"] = new(1000, 2000, 0x1A0, 0),
            ["sub"] = new(1001, 2001, 0x1E8, 0),
            ["sub/b.txt"] = new(1002, 2002, 0x180, 0),
        };
        F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions
        {
            FsConfig = fsConfig,
            FileContexts = SelinuxFileContexts.Open(policy),
        });
        var entries = ReadEntries(imagePath);
        Assert.Equal(1000u, entries["a.txt"].Uid);
        Assert.Equal(2000u, entries["a.txt"].Gid);
        Assert.Equal(0x81A0, entries["a.txt"].Mode);
        Assert.Equal(1001u, entries["sub"].Uid);
        Assert.Equal(2001u, entries["sub"].Gid);
        Assert.Equal(0x41E8, entries["sub"].Mode);
        Assert.Equal(1002u, entries["sub/b.txt"].Uid);
        Assert.Equal(2002u, entries["sub/b.txt"].Gid);
        Assert.Equal(0x8180, entries["sub/b.txt"].Mode);
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:rootfs:s0");
        AssertLabel(labels, "a.txt", "u:object_r:file_a:s0");
        AssertLabel(labels, "sub", "u:object_r:sub_dir:s0");
        AssertLabel(labels, "sub/b.txt", "u:object_r:file_b:s0");
    }

    [Fact]
    public void Run_DirectSelinuxLabels_OverrideEngineAndKeepRawBytes()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "direct.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var policy = CreatePolicy(temp, "file_contexts", "/b.txt u:object_r:engine_b:s0");
        var directRoot = "u:object_r:direct_root:s0\0"u8.ToArray();
        var directEntry = "u:object_r:direct_a:s0\0"u8.ToArray();
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime, selinuxLabel: directEntry),
                F2fsSloadEntry.File("b.txt", "b"u8, mtime: (uint)BuildTime),
            ],
            FixedTime = BuildTime,
        };
        F2fsSloadPlanner.Run(imagePath, manifest, new F2fsSloadOptions
        {
            FileContexts = SelinuxFileContexts.Open(policy),
            RootSelinuxLabel = directRoot,
        });
        var labels = ReadLabels(imagePath);
        Assert.Equal(directRoot, labels[string.Empty]);
        Assert.Equal(directEntry, labels["a.txt"]);
        AssertLabel(labels, "b.txt", "u:object_r:engine_b:s0");
    }

    [Fact]
    public void Run_DirectSelinuxLabelsWithoutFileContexts_WriteOnlyDirectLabels()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "directonly.img");
        F2fsMkfsPlanner.Format(imagePath, CreateMkfsConfiguration());
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)BuildTime, selinuxLabel: "u:object_r:only_a:s0"u8.ToArray()),
                F2fsSloadEntry.File("b.txt", "b"u8, mtime: (uint)BuildTime),
            ],
            FixedTime = BuildTime,
        };
        F2fsSloadPlanner.Run(imagePath, manifest);
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, "a.txt", "u:object_r:only_a:s0");
        Assert.False(labels.ContainsKey("b.txt"));
        Assert.False(labels.ContainsKey(string.Empty));
    }

    [Fact]
    public void Build_CommaSeparatedFileContextsAndCannedFsConfig_ProducesLabelsAndAttributes()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "a.txt"), "aa");
        File.WriteAllText(Path.Combine(source, "sub", "b.txt"), "bb");
        var config = Path.Combine(temp.Path, "fs_config");
        File.WriteAllLines(config,
        [
            "/system/a.txt 1000 2000 0640",
            "/system/sub 1001 2001 0750",
            "/system/sub/b.txt 1002 2002 0600",
        ]);
        var first = CreatePolicy(temp, "first",
            "/system u:object_r:root_system:s0",
            "/system/a\\.txt u:object_r:first_a:s0",
            "/system/sub(/.*)? u:object_r:sub_files:s0");
        var second = CreatePolicy(temp, "second", "/system/a\\.txt u:object_r:second_a:s0");
        var imagePath = Path.Combine(temp.Path, "built.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            MountPoint = "/system",
            ImageSizeBytes = 96L * 1024 * 1024,
            FsConfigPath = config,
            FileContextsPath = first + "," + second,
        });
        var entries = ReadEntries(imagePath);
        Assert.Equal(1000u, entries["a.txt"].Uid);
        Assert.Equal(0x81A0, entries["a.txt"].Mode);
        Assert.Equal(1001u, entries["sub"].Uid);
        Assert.Equal(0x41E8, entries["sub"].Mode);
        Assert.Equal(1002u, entries["sub/b.txt"].Uid);
        Assert.Equal(0x8180, entries["sub/b.txt"].Mode);
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:root_system:s0");
        AssertLabel(labels, "a.txt", "u:object_r:second_a:s0");
        AssertLabel(labels, "sub", "u:object_r:sub_files:s0");
        AssertLabel(labels, "sub/b.txt", "u:object_r:sub_files:s0");
    }

    [Fact]
    public void Build_MissingFileContexts_FailsWithoutPublishing()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "a");
        var imagePath = Path.Combine(temp.Path, "missing.img");
        var options = new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            ImageSizeBytes = 96L * 1024 * 1024,
            FileContextsPath = Path.Combine(temp.Path, "absent_file_contexts"),
        };
        Assert.Throws<FileNotFoundException>(() => F2fsBuilder.Build(source, imagePath, options));
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void Build_MoreThanEightFileContexts_IsRejected()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "a");
        var policy = CreatePolicy(temp, "file_contexts", "/a.txt u:object_r:file_a:s0");
        var list = string.Join(',', Enumerable.Repeat(policy, 9));
        var imagePath = Path.Combine(temp.Path, "many.img");
        var options = new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            ImageSizeBytes = 96L * 1024 * 1024,
            FileContextsPath = list,
        };
        Assert.Throws<ArgumentException>(() => F2fsBuilder.Build(source, imagePath, options));
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void Build_PreservedEditPlanLabels_AreWrittenWithoutFileContexts()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "data");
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
                        ["security.selinux"] = "u:object_r:plan_root:s0"u8.ToArray(),
                    },
                },
                new()
                {
                    Path = "a.txt",
                    Mode = 0x81A4,
                    Xattrs = new(StringComparer.Ordinal)
                    {
                        ["security.selinux"] = "u:object_r:plan_a:s0"u8.ToArray(),
                    },
                },
            ],
        };
        var plan = new FileSystemEditPlan(source, manifest, new(StringComparer.Ordinal) { ["a.txt"] = "file:data" });
        using var scope = plan.Enter();
        var imagePath = Path.Combine(temp.Path, "planned.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            ImageSizeBytes = 96L * 1024 * 1024,
        });
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:plan_root:s0");
        AssertLabel(labels, "a.txt", "u:object_r:plan_a:s0");
    }

    [Fact]
    public void Build_AndroidSystemSelinuxAndFsConfig_MatchesOracleBytes()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        WritePlainNoSymTree(source);
        var config = Path.Combine(temp.Path, "fs_config");
        File.WriteAllLines(config,
        [
            "/system 0 0 0755",
            "/system/blob.bin 1000 2000 0600",
            "/system/hello.txt 1001 2001 0644",
            "/system/large.bin 1002 2002 0640 capabilities=0x100000",
            "/system/subdir 1003 2003 0750",
            "/system/subdir/inner.txt 1004 2004 0444",
        ]);
        var first = CreatePolicy(temp, "p1",
            "/system u:object_r:rootfs:s0",
            "/system/.* u:object_r:default_file:s0",
            "/system/blob\\.bin u:object_r:blob_file:s0",
            "/system/hello\\.txt u:object_r:system_file:s0",
            "/system/large\\.bin u:object_r:large_file:s0",
            "/system/large\\.bin -- u:object_r:large_typed:s0",
            "/system/subdir -d u:object_r:subdir:s0",
            "/system/subdir/inner\\.txt u:object_r:inner_file:s0");
        var second = CreatePolicy(temp, "p2", "/system/hello\\.txt u:object_r:hello_override:s0");
        var imagePath = Path.Combine(temp.Path, "system-selinux.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            ReadOnly = true,
            MountPoint = "/system",
            ImageSizeBytes = 96L * 1024 * 1024,
            FsConfigPath = config,
            FileContextsPath = first + "," + second,
        });
        Assert.Equal(OracleSystemSelinuxHash, HashFile(imagePath));
    }

    [Fact]
    public void Build_AndroidDataSelinuxAndFsConfig_MatchesOracleBytes()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        WritePlainNoSymTree(source);
        var config = Path.Combine(temp.Path, "fs_config");
        File.WriteAllLines(config,
        [
            "/blob.bin 1000 2000 0600",
            "/hello.txt 1001 2001 0644",
            "/large.bin 1002 2002 0640 capabilities=0x100000",
            "/subdir 1003 2003 0750",
            "/subdir/inner.txt 1004 2004 0444",
        ]);
        var policy = CreatePolicy(temp, "p3",
            "/ u:object_r:root_default:s0",
            "/.* u:object_r:default_file:s0",
            "/blob\\.bin u:object_r:blob_file:s0",
            "/hello\\.txt -- u:object_r:hello_type:s0",
            "/subdir -d u:object_r:subdir:s0",
            "/subdir/inner\\.txt u:object_r:inner_file:s0");
        var imagePath = Path.Combine(temp.Path, "data-selinux.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            BuildTime = BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = AndroidKernelVersion,
            ImageSizeBytes = 96L * 1024 * 1024,
            FsConfigPath = config,
            FileContextsPath = policy,
        });
        Assert.Equal(OracleDataSelinuxHash, HashFile(imagePath));
        var labels = ReadLabels(imagePath);
        AssertLabel(labels, string.Empty, "u:object_r:root_default:s0");
        AssertLabel(labels, "blob.bin", "u:object_r:blob_file:s0");
        AssertLabel(labels, "hello.txt", "u:object_r:hello_type:s0");
        AssertLabel(labels, "large.bin", "u:object_r:default_file:s0");
        AssertLabel(labels, "subdir", "u:object_r:subdir:s0");
        AssertLabel(labels, "subdir/inner.txt", "u:object_r:inner_file:s0");
    }

    private static void WritePlainNoSymTree(string root)
    {
        var subdir = Path.Combine(root, "subdir");
        Directory.CreateDirectory(subdir);
        File.WriteAllBytes(Path.Combine(root, "blob.bin"), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
        File.WriteAllBytes(Path.Combine(root, "hello.txt"), "Hello, F2FS parity!\n"u8.ToArray());
        File.WriteAllBytes(Path.Combine(root, "large.bin"), BuildLargePayload());
        File.WriteAllBytes(Path.Combine(subdir, "inner.txt"), "inner file\n"u8.ToArray());
        var time = DateTimeOffset.FromUnixTimeSeconds(BuildTime).UtcDateTime;
        File.SetLastWriteTimeUtc(Path.Combine(root, "blob.bin"), time);
        File.SetLastWriteTimeUtc(Path.Combine(root, "hello.txt"), time);
        File.SetLastWriteTimeUtc(Path.Combine(root, "large.bin"), time);
        File.SetLastWriteTimeUtc(Path.Combine(subdir, "inner.txt"), time);
    }

    private static byte[] BuildLargePayload()
    {
        var unit = "F2FS-PARITY-0123456789ABCDEF\n"u8.ToArray();
        const int size = 4_096_123;
        var payload = new byte[size];
        for (var offset = 0; offset < size; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, size - offset);
            unit.AsSpan(0, count).CopyTo(payload.AsSpan(offset));
        }

        return payload;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private static string CreatePolicy(TempDirectory temp, string name, params string[] lines)
    {
        var path = Path.Combine(temp.Path, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static Dictionary<string, byte[]> ReadLabels(string imagePath)
    {
        using var parser = new F2fsParser(imagePath);
        return parser.ListEntriesWithRoot()
            .Where(static entry => entry.Xattrs?.ContainsKey("security.selinux") == true)
            .ToDictionary(static entry => entry.Path == "." ? string.Empty : entry.Path,
                static entry => entry.Xattrs!["security.selinux"], StringComparer.Ordinal);
    }

    private static Dictionary<string, F2fsFileEntry> ReadEntries(string imagePath)
    {
        using var parser = new F2fsParser(imagePath);
        return parser.ListEntriesWithRoot()
            .ToDictionary(static entry => entry.Path == "." ? string.Empty : entry.Path, StringComparer.Ordinal);
    }

    private static void AssertLabel(Dictionary<string, byte[]> labels, string path, string expected)
    {
        Assert.Equal(Encoding.UTF8.GetBytes(expected), labels[path]);
    }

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
}