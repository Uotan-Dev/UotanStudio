using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.FileSystem.Ext4.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4BuildFidelityTests
{
    private const long BuildTime = 1_700_000_000;
    private static readonly byte[] TestUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];
    private static readonly byte[] TestHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];

    [Fact]
    public void Populate_WithProvider_PreservesHardlinksSpecialFilesXattrsAndAcl()
    {
        using var temp = new TempDirectory();
        var source = CreateEmptySource(temp, "fake");
        var root = Path.GetFullPath(source);
        var provider = new FakeProvider();
        var acl = new byte[] { 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x04, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00 };
        var capability = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(capability.AsSpan(0, 4), 0x02000001);
        BinaryPrimitives.WriteUInt32LittleEndian(capability.AsSpan(4, 4), 0x2000);
        provider.AddDirectory(root,
            Entry(root, "a.txt", 0x81A4, uid: 1000, gid: 1001, dev: 7, ino: 42, nlink: 2, size: 5),
            Entry(root, "b.txt", 0x81A4, uid: 1000, gid: 1001, dev: 7, ino: 42, nlink: 2, size: 5),
            Entry(root, "link", 0xA1FF, dev: 7, ino: 43, nlink: 1, size: 5, target: "a.txt"),
            Entry(root, "sub", 0x41ED, uid: 500, gid: 501, dev: 7, ino: 44, nlink: 2),
            Entry(root, "pipe", 0x11A4, dev: 7, ino: 45, nlink: 1),
            Entry(root, "char", 0x21B6, dev: 7, ino: 46, nlink: 1, rdevMajor: 1, rdevMinor: 3),
            Entry(root, "block", 0x61B0, dev: 7, ino: 47, nlink: 1, rdevMajor: 8, rdevMinor: 0),
            Entry(root, "sock", 0xC1C0, dev: 7, ino: 48, nlink: 1));
        provider.AddDirectory(root + "/sub",
            Entry(root + "/sub", "file.txt", 0x81A4, uid: 42, gid: 43, dev: 7, ino: 49, nlink: 1, size: 6));
        provider.SetContent(root + "/a.txt", "hello"u8.ToArray());
        provider.SetContent(root + "/b.txt", "hello"u8.ToArray());
        provider.SetContent(root + "/sub/file.txt", "nested"u8.ToArray());
        provider.SetXattrs(root + "/a.txt", new Dictionary<string, byte[]>
        {
            ["user.tag"] = "v1"u8.ToArray(),
            ["system.posix_acl_access"] = acl,
            ["security.capability"] = capability,
        });

        var output = Path.Combine(temp.Path, "fidelity.img");
        Ext4PlannerImageBuilder.Build(source, output, CreatePlannerOptions(), provider, TestContext.Current.CancellationToken);

        using var parser = new Ext4Parser(output);
        var entries = parser.ListFiles().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        Assert.Contains("a.txt", entries.Keys);
        Assert.Contains("b.txt", entries.Keys);
        Assert.Contains("link", entries.Keys);
        Assert.Contains("sub", entries.Keys);
        Assert.Contains("sub/file.txt", entries.Keys);
        Assert.Equal(entries["a.txt"].Inode, entries["b.txt"].Inode);
        Assert.Equal(1000U, entries["a.txt"].Uid);
        Assert.Equal(1001U, entries["a.txt"].Gid);
        Assert.Equal(0x81A4, entries["a.txt"].Mode);
        Assert.Equal("a.txt", entries["link"].SymlinkTarget);
        Assert.Equal(0x1000, entries["pipe"].Mode & 0xF000);
        Assert.Equal(0x2000, entries["char"].Mode & 0xF000);
        Assert.Equal((1U << 8) | 3U, entries["char"].DeviceId);
        Assert.Equal(0x6000, entries["block"].Mode & 0xF000);
        Assert.Equal(8U << 8, entries["block"].DeviceId);
        Assert.Equal(0xC000, entries["sock"].Mode & 0xF000);
        Assert.Equal(500U, entries["sub"].Uid);
        Assert.Equal(501U, entries["sub"].Gid);
        Assert.Equal(0x41ED, entries["sub"].Mode);

        var xattrs = entries["a.txt"].Xattrs;
        Assert.NotNull(xattrs);
        Assert.Equal("v1"u8.ToArray(), Assert.Contains("user.tag", xattrs));
        Assert.Equal(acl, Assert.Contains("system.posix_acl_access", xattrs));
        Assert.Equal(capability, Assert.Contains("security.capability", xattrs));
        var secondXattrs = entries["b.txt"].Xattrs;
        Assert.NotNull(secondXattrs);
        Assert.Equal(xattrs.Count, secondXattrs.Count);
        foreach (var pair in xattrs)
        {
            Assert.Equal(pair.Value, Assert.Contains(pair.Key, secondXattrs));
        }

        using var content = new MemoryStream();
        parser.ReadFile("a.txt", content);
        Assert.Equal("hello", Encoding.UTF8.GetString(content.ToArray()));
        using var nested = new MemoryStream();
        parser.ReadFile("sub/file.txt", nested);
        Assert.Equal("nested", Encoding.UTF8.GetString(nested.ToArray()));
    }

    [Fact]
    public void Populate_WithProvider_CanSkipHostExtendedAttributes()
    {
        using var temp = new TempDirectory();
        var source = CreateEmptySource(temp, "skip-xattr");
        var root = Path.GetFullPath(source);
        var provider = new FakeProvider();
        provider.AddDirectory(root, Entry(root, "a.txt", 0x81A4, dev: 7, ino: 42, nlink: 1, size: 5));
        provider.SetContent(root + "/a.txt", "hello"u8.ToArray());
        provider.SetXattrs(root + "/a.txt", new Dictionary<string, byte[]> { ["user.tag"] = "v1"u8.ToArray() });

        var output = Path.Combine(temp.Path, "skip-xattr.img");
        Ext4PlannerImageBuilder.Build(source, output, CreatePlannerOptions(copyHostXattrs: false), provider, TestContext.Current.CancellationToken);

        using var parser = new Ext4Parser(output);
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "a.txt");
        Assert.Null(entry.Xattrs);
    }

    [Fact]
    public void Populate_WithProvider_RejectsHostExtendedAttributesWhenExtAttrDisabled()
    {
        using var temp = new TempDirectory();
        var source = CreateEmptySource(temp, "reject-xattr");
        var root = Path.GetFullPath(source);
        var provider = new FakeProvider();
        provider.AddDirectory(root, Entry(root, "a.txt", 0x81A4, dev: 7, ino: 42, nlink: 1, size: 5));
        provider.SetContent(root + "/a.txt", "hello"u8.ToArray());
        provider.SetXattrs(root + "/a.txt", new Dictionary<string, byte[]> { ["user.tag"] = "v1"u8.ToArray() });

        var output = Path.Combine(temp.Path, "reject-xattr.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4PlannerImageBuilder.Build(source, output, CreatePlannerOptions(features: "^ext_attr"), provider, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Populate_WithProvider_RejectsUnknownSpecialFileType()
    {
        using var temp = new TempDirectory();
        var source = CreateEmptySource(temp, "reject-special");
        var root = Path.GetFullPath(source);
        var provider = new FakeProvider();
        provider.AddDirectory(root, Entry(root, "weird", 0xD1A4, dev: 7, ino: 42, nlink: 1));

        var output = Path.Combine(temp.Path, "reject-special.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4PlannerImageBuilder.Build(source, output, CreatePlannerOptions(), provider, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_HostHardlinks_ShareOneInode()
    {
        using var temp = new TempDirectory();
        var source = CreateEmptySource(temp, "hardlink");
        var first = Path.Combine(source, "a.txt");
        var second = Path.Combine(source, "b.txt");
        File.WriteAllText(first, "linked");
        if (OperatingSystem.IsWindows())
        {
            Assert.True(CreateHardLinkW(second, first, IntPtr.Zero));
        }
        else
        {
            Assert.Equal(0, Link(first, second));
        }

        var output = Path.Combine(temp.Path, "hardlink.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 8L * 1024 * 1024,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        using var parser = new Ext4Parser(output);
        var entries = parser.ListFiles().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal(entries["a.txt"].Inode, entries["b.txt"].Inode);
        using var content = new MemoryStream();
        parser.ReadFile("b.txt", content);
        Assert.Equal("linked", Encoding.UTF8.GetString(content.ToArray()));
    }

    private static Ext4PlannerOptions CreatePlannerOptions(bool copyHostXattrs = true, string? features = null)
        => new()
        {
            BlockSize = 4096,
            InodeSize = 256,
            Profile = Ext4Profile.System,
            Features = features,
            TargetSizeBytes = 8L * 1024 * 1024,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            FakeTime = BuildTime,
            CopyHostExtendedAttributes = copyHostXattrs,
        };

    private static string CreateEmptySource(TempDirectory temp, string name)
    {
        var source = Path.Combine(temp.Path, name + "-src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "marker.txt"), "marker");
        return source;
    }

    private static Ext4PlannerSourceEntry Entry(string parent, string name, uint mode, uint uid = 0, uint gid = 0,
        ulong dev = 0, ulong ino = 0, uint nlink = 1, long size = 0, uint rdevMajor = 0, uint rdevMinor = 0, string? target = null)
        => new()
        {
            FullPath = parent + "/" + name,
            Name = name,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Dev = dev,
            Ino = ino,
            Nlink = nlink,
            Size = size,
            Atime = 1_650_000_000,
            Ctime = 1_650_000_000,
            Mtime = 1_650_000_000,
            AtimeNsec = 123_456_789,
            CtimeNsec = 222_333_444,
            MtimeNsec = 333_444_555,
            RdevMajor = rdevMajor,
            RdevMinor = rdevMinor,
            SymlinkTarget = target,
        };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int Link(string oldPath, string newPath);

    private sealed class FakeProvider : IExt4PlannerSourceProvider
    {
        private readonly Dictionary<string, List<Ext4PlannerSourceEntry>> _directories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> _contents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, byte[]>> _xattrs = new(StringComparer.Ordinal);

        public void AddDirectory(string path, params Ext4PlannerSourceEntry[] entries)
            => _directories[path] = [.. entries];

        public void SetContent(string path, byte[] content) => _contents[path] = content;

        public void SetXattrs(string path, Dictionary<string, byte[]> xattrs) => _xattrs[path] = xattrs;

        public IReadOnlyList<Ext4PlannerSourceEntry> ReadDirectory(string directoryPath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _directories.TryGetValue(directoryPath, out var entries) ? entries : [];
        }

        public Ext4PlannerSourceEntry Stat(string path)
        {
            foreach (var entries in _directories.Values)
            {
                foreach (var entry in entries)
                {
                    if (string.Equals(entry.FullPath, path, StringComparison.Ordinal))
                    {
                        return entry;
                    }
                }
            }

            throw new FileNotFoundException("Fake entry not found.", path);
        }

        public Stream OpenRead(Ext4PlannerSourceEntry entry)
            => new MemoryStream(_contents[entry.FullPath], writable: false);

        public IReadOnlyDictionary<string, byte[]> ReadExtendedAttributes(Ext4PlannerSourceEntry entry)
            => _xattrs.TryGetValue(entry.FullPath, out var xattrs) ? xattrs : new Dictionary<string, byte[]>(StringComparer.Ordinal);
    }
}