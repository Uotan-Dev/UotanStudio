using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsSelinuxTests
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;
    private const string BaselineHash = "85E921B32A8A07460917C946AF3AA0E1A3ABD3A94FC48A6AB182A699781B3F28";
    private const string MixedXattrHash = "9D57D99379F2FD50AB3C53B14BE04A6BB6651762F048EF0FDFC49390B14A243B";
    private const string MountSpecificHash = "5288387D9414B320012B9FE8DF43122BCB1ACF34F21EE66085DE1694FDF2EEC8";

    private const string SelinuxRules = """
        # oracle fixture
        /                          u:object_r:rootfs:s0
        /dir(/.*)?                 u:object_r:dir_data:s0
        /dir/sub(/.*)?             u:object_r:sub_data:s0
        /excluded\.txt            <<none>>
        /script\.sh               -- u:object_r:script_exec:s0
        /typed_dir                 -d u:object_r:typed_dir:s0
        /typed_dir/.*              -- u:object_r:typed_file:s0
        /rootfile\.txt            u:object_r:root_file:s0
        /link                      -l u:object_r:link_file:s0
        /.*\.bin                  u:object_r:bin_file:s0
        """;

    private const string MountRules = """
        /system u:object_r:rootfs_mount:s0
        /rootfile\.txt u:object_r:unmounted_root:s0
        /system/rootfile\.txt u:object_r:mounted_root:s0
        /system/dir(/.*)? u:object_r:mounted_dir:s0
        """;

    [Fact]
    public void Build_SelinuxFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        WriteSelinuxFixture(source);
        var contexts = metadata.Write("file_contexts", SelinuxRules);
        var options = PinnedOptions();
        options.FileContextsPath = contexts;

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.Equal(4096, image.Length);
        Assert.Equal(BaselineHash, Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_SelinuxFixtureWithExistingAndUserXattrs_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        WriteSelinuxFixture(source);
        var contexts = metadata.Write("file_contexts", SelinuxRules);
        var options = PinnedOptions();
        options.FileContextsPath = contexts;
        options.FileXattrs = MixedFixtureAttributes();

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.Equal(4096, image.Length);
        Assert.Equal(MixedXattrHash, Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_SelinuxFixtureWithMountPoint_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        WriteSelinuxFixture(source);
        var contexts = metadata.Write("file_contexts", MountRules);
        var options = PinnedOptions();
        options.FileContextsPath = contexts;
        options.MountPoint = "/system";

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.Equal(4096, image.Length);
        Assert.Equal(MountSpecificHash, Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_FileContextsExactRegexTypePrefixAndExclusion_MatchesLibselinuxLabels()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        WriteSelinuxFixture(source);
        var contexts = metadata.Write("file_contexts", SelinuxRules);
        var options = PinnedOptions();
        options.FileContextsPath = contexts;

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, options));

        AssertLabel(entries, "", "u:object_r:rootfs:s0");
        AssertLabel(entries, "dir", "u:object_r:dir_data:s0");
        AssertLabel(entries, "dir/nested.txt", "u:object_r:dir_data:s0");
        AssertLabel(entries, "dir/sub", "u:object_r:sub_data:s0");
        AssertLabel(entries, "dir/sub/deep.bin", "u:object_r:bin_file:s0");
        AssertLabel(entries, "typed_dir", "u:object_r:typed_dir:s0");
        AssertLabel(entries, "typed_dir/typed_file", "u:object_r:typed_file:s0");
        AssertLabel(entries, "rootfile.txt", "u:object_r:root_file:s0");
        AssertLabel(entries, "script.sh", "u:object_r:script_exec:s0");
        AssertLabel(entries, "link", "u:object_r:link_file:s0");
        Assert.Null(SelinuxLabel(entries, "excluded.txt"));
        Assert.Null(SelinuxLabel(entries, "empty"));
    }

    [Fact]
    public void Build_FileContextsLabelValue_HasNoTerminatingNul()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("rootfile.txt", "root\n");
        PinTimestamps(source.Path);
        var contexts = metadata.Write("file_contexts", "/rootfile\\.txt u:object_r:root_file:s0\n");
        var options = PinnedOptions();
        options.FileContextsPath = contexts;

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, options));

        var label = Assert.Single(entries["rootfile.txt"].Xattrs!, attribute => attribute.Name == "security.selinux");
        Assert.Equal("u:object_r:root_file:s0"u8.ToArray(), label.Value);
        Assert.Equal(ErofsXattr.NameIndexSecurity, label.NameIndex);
        Assert.Null(SelinuxLabel(entries, ""));
    }

    [Fact]
    public void Build_WithoutFileContextsPath_WritesNoLabelAndPreservesExistingLabel()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("plain.txt", "plain\n");
        source.Write("labelled.txt", "labelled\n");
        PinTimestamps(source.Path);
        var existing = "u:object_r:source_label:s0\0"u8.ToArray();
        var plainOptions = PinnedOptions();
        var plainEntries = ReadEntries(InMemoryImage.Erofs(source.Path, plainOptions));
        Assert.Null(SelinuxLabel(plainEntries, "plain.txt"));
        Assert.Null(SelinuxLabel(plainEntries, ""));
        var preservedOptions = PinnedOptions();
        preservedOptions.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            ["labelled.txt"] = [new ErofsXattrEntry { Name = "security.selinux", Value = existing }],
        };

        var preservedEntries = ReadEntries(InMemoryImage.Erofs(source.Path, preservedOptions));

        Assert.Equal(existing, SelinuxLabel(preservedEntries, "labelled.txt"));
        Assert.Null(SelinuxLabel(preservedEntries, "plain.txt"));
    }

    [Fact]
    public void Build_FileContextsOverride_ReplacesExistingLabelAndKeepsOtherXattrsSorted()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("keep.txt", "keep\n");
        source.Write("drop.txt", "drop\n");
        source.Write("excluded.txt", "excluded\n");
        PinTimestamps(source.Path);
        var contexts = metadata.Write("file_contexts",
            "/keep\\.txt u:object_r:keep_label:s0\n/excluded\\.txt <<none>>\n");
        var oldLabel = "u:object_r:old_label:s0\0"u8.ToArray();
        var options = PinnedOptions();
        options.FileContextsPath = contexts;
        options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            ["keep.txt"] =
            [
                new ErofsXattrEntry { Name = "user.zeta", Value = "z"u8.ToArray() },
                new ErofsXattrEntry { Name = "security.selinux", Value = oldLabel },
                new ErofsXattrEntry { Name = "user.alpha", Value = "a"u8.ToArray() },
                new ErofsXattrEntry { Name = "user.middle", Value = "m"u8.ToArray() },
            ],
            ["drop.txt"] =
            [
                new ErofsXattrEntry { Name = "security.selinux", Value = oldLabel },
                new ErofsXattrEntry { Name = "user.keep", Value = "k"u8.ToArray() },
            ],
            ["excluded.txt"] =
            [
                new ErofsXattrEntry { Name = "security.selinux", Value = oldLabel },
                new ErofsXattrEntry { Name = "user.keep", Value = "e"u8.ToArray() },
            ],
        };

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, options));

        AssertLabel(entries, "keep.txt", "u:object_r:keep_label:s0");
        Assert.Equal(
            ["security.selinux", "user.alpha", "user.middle", "user.zeta"],
            entries["keep.txt"].Xattrs!.Select(attribute => attribute.Name));
        Assert.Null(SelinuxLabel(entries, "drop.txt"));
        Assert.Equal("k"u8.ToArray(), Assert.Single(entries["drop.txt"].Xattrs!, attribute => attribute.Name == "user.keep").Value);
        Assert.Null(SelinuxLabel(entries, "excluded.txt"));
        Assert.Equal("e"u8.ToArray(), Assert.Single(entries["excluded.txt"].Xattrs!, attribute => attribute.Name == "user.keep").Value);
    }

    [Fact]
    public void Build_FileContextsPreservedTable_AddsMissingLabelWithoutReplacingExistingLabel()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("existing.txt", "existing\n");
        source.Write("missing.txt", "missing\n");
        PinTimestamps(source.Path);
        var options = PinnedOptions();
        options.FileContexts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["existing.txt"] = "u:object_r:preserved_existing:s0",
            ["missing.txt"] = "u:object_r:preserved_missing:s0",
        };
        options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            ["existing.txt"] =
            [
                new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:manifest_label:s0"u8.ToArray() },
                new ErofsXattrEntry { Name = "user.keep", Value = "k"u8.ToArray() },
            ],
        };

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, options));

        Assert.Equal("u:object_r:manifest_label:s0"u8.ToArray(), SelinuxLabel(entries, "existing.txt"));
        Assert.Equal("k"u8.ToArray(), Assert.Single(entries["existing.txt"].Xattrs!, attribute => attribute.Name == "user.keep").Value);
        Assert.Equal("u:object_r:preserved_missing:s0"u8.ToArray(), SelinuxLabel(entries, "missing.txt"));
    }

    [Fact]
    public void Build_FileContextsPathWithPreservedTable_UsesEngineAndIgnoresTable()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("engine.txt", "engine\n");
        source.Write("missed.txt", "missed\n");
        PinTimestamps(source.Path);
        var contexts = metadata.Write("file_contexts", "/engine\\.txt u:object_r:engine_label:s0\n");
        var options = PinnedOptions();
        options.FileContextsPath = contexts;
        options.FileContexts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["engine.txt"] = "u:object_r:preserved_engine:s0",
            ["missed.txt"] = "u:object_r:preserved_missed:s0",
        };
        var optionsWithOldLabel = PinnedOptions();
        optionsWithOldLabel.FileContextsPath = contexts;
        optionsWithOldLabel.FileContexts = options.FileContexts;
        optionsWithOldLabel.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            ["engine.txt"] = [new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:old_label:s0"u8.ToArray() }],
            ["missed.txt"] =
            [
                new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:old_label:s0"u8.ToArray() },
                new ErofsXattrEntry { Name = "user.keep", Value = "k"u8.ToArray() },
            ],
        };

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, optionsWithOldLabel));

        AssertLabel(entries, "engine.txt", "u:object_r:engine_label:s0");
        Assert.Null(SelinuxLabel(entries, "missed.txt"));
        Assert.Equal("k"u8.ToArray(), Assert.Single(entries["missed.txt"].Xattrs!, attribute => attribute.Name == "user.keep").Value);
        var tableOnlyEntries = ReadEntries(InMemoryImage.Erofs(source.Path, options));
        AssertLabel(tableOnlyEntries, "engine.txt", "u:object_r:engine_label:s0");
        Assert.Null(SelinuxLabel(tableOnlyEntries, "missed.txt"));
    }

    [Fact]
    public void Build_MountPointPrefix_SelectsMountedRules()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        WriteSelinuxFixture(source);
        var contexts = metadata.Write("file_contexts", MountRules);
        var mountedOptions = PinnedOptions();
        mountedOptions.FileContextsPath = contexts;
        mountedOptions.MountPoint = "/system";
        var trailingOptions = PinnedOptions();
        trailingOptions.FileContextsPath = contexts;
        trailingOptions.MountPoint = "/system/";
        var unmountedOptions = PinnedOptions();
        unmountedOptions.FileContextsPath = contexts;

        var mounted = InMemoryImage.Erofs(source.Path, mountedOptions);
        var trailing = InMemoryImage.Erofs(source.Path, trailingOptions);
        var mountedEntries = ReadEntries(mounted);
        var unmountedEntries = ReadEntries(InMemoryImage.Erofs(source.Path, unmountedOptions));

        AssertLabel(mountedEntries, "", "u:object_r:rootfs_mount:s0");
        AssertLabel(mountedEntries, "rootfile.txt", "u:object_r:mounted_root:s0");
        AssertLabel(mountedEntries, "dir/nested.txt", "u:object_r:mounted_dir:s0");
        Assert.Null(SelinuxLabel(mountedEntries, "typed_dir/typed_file"));
        Assert.Equal(MountSpecificHash, Convert.ToHexString(SHA256.HashData(mounted)));
        Assert.Equal(MountSpecificHash, Convert.ToHexString(SHA256.HashData(trailing)));
        Assert.Null(SelinuxLabel(unmountedEntries, ""));
        AssertLabel(unmountedEntries, "rootfile.txt", "u:object_r:unmounted_root:s0");
        Assert.Null(SelinuxLabel(unmountedEntries, "dir"));
    }

    [Fact]
    public void Build_MountPointWithFsConfig_AppliesBothOverrides()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("rootfile.txt", "root\n");
        source.Write("dir/nested.txt", "nested\n");
        PinTimestamps(source.Path);
        var contexts = metadata.Write("file_contexts",
            "/system u:object_r:rootfs_mount:s0\n/system/rootfile\\.txt u:object_r:mounted_root:s0\n");
        var fsConfig = metadata.Write("fs_config",
            "/ 11 12 0750\n/system/rootfile.txt 1234 5678 0600\n/system/dir 4321 8765 0700\n");
        var options = PinnedOptions();
        options.FileContextsPath = contexts;
        options.FsConfigPath = fsConfig;
        options.MountPoint = "/system";

        var entries = ReadEntries(InMemoryImage.Erofs(source.Path, options));

        Assert.Equal(11u, entries[""].Uid);
        Assert.Equal(12u, entries[""].Gid);
        Assert.Equal(0x1E8, entries[""].Mode & 0xFFF);
        AssertLabel(entries, "", "u:object_r:rootfs_mount:s0");
        Assert.Equal(1234u, entries["rootfile.txt"].Uid);
        Assert.Equal(5678u, entries["rootfile.txt"].Gid);
        Assert.Equal(0x180, entries["rootfile.txt"].Mode & 0xFFF);
        AssertLabel(entries, "rootfile.txt", "u:object_r:mounted_root:s0");
        Assert.Equal(4321u, entries["dir"].Uid);
        Assert.Equal(8765u, entries["dir"].Gid);
        Assert.Equal(0x1C0, entries["dir"].Mode & 0xFFF);
        Assert.Null(SelinuxLabel(entries, "dir"));
        Assert.Equal(0u, entries["dir/nested.txt"].Uid);
        Assert.Null(SelinuxLabel(entries, "dir/nested.txt"));
    }

    [Theory]
    [InlineData("/bad[ u:object_r:broken:s0\n")]
    [InlineData("/bad -z u:object_r:broken:s0\n")]
    public void Build_InvalidFileContexts_ThrowsInvalidDataExceptionAndWritesNoOutput(string rules)
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("file.txt", "content\n");
        PinTimestamps(source.Path);
        var contexts = metadata.Write("file_contexts", rules);
        var output = Path.Combine(metadata.Path, "out.img");
        var options = PinnedOptions();
        options.FileContextsPath = contexts;

        Assert.Throws<InvalidDataException>(() => new ErofsBuilder().Build(source.Path, output, options));

        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_MissingFileContexts_ThrowsFileNotFoundException()
    {
        using var source = new TempDirectory();
        using var metadata = new TempDirectory();
        source.Write("file.txt", "content\n");
        PinTimestamps(source.Path);
        var options = PinnedOptions();
        options.FileContextsPath = Path.Combine(metadata.Path, "missing_file_contexts");

        Assert.Throws<FileNotFoundException>(() => InMemoryImage.Erofs(source.Path, options));
    }

    private static ErofsOptions PinnedOptions() => new()
    {
        Compress = false,
        BlockSize = BlockSize,
        Uuid = new byte[16],
        BuildTime = BuildTime,
        AllRoot = true,
        VolumeName = string.Empty,
        XattrNameFilter = true,
    };

    private static void WriteSelinuxFixture(TempDirectory source)
    {
        source.Write("rootfile.txt", "root\n");
        source.Write("dir/nested.txt", "nested\n");
        source.Write("dir/sub/deep.bin", "deep\n");
        source.Write("excluded.txt", "excluded\n");
        source.Write("script.sh", "#!/bin/sh\necho hi\n");
        source.Write("typed_dir/typed_file", "typed\n");
        Directory.CreateDirectory(Path.Combine(source.Path, "empty"));
        File.CreateSymbolicLink(Path.Combine(source.Path, "link"), "rootfile.txt");
        PinTimestamps(source.Path);
    }

    private static Dictionary<string, IReadOnlyList<ErofsXattrEntry>> MixedFixtureAttributes()
        => new(StringComparer.Ordinal)
        {
            ["rootfile.txt"] =
            [
                new ErofsXattrEntry { Name = "user.shared", Value = "common"u8.ToArray() },
                new ErofsXattrEntry { Name = "user.tag", Value = "alpha"u8.ToArray() },
                new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:old_label:s0"u8.ToArray() },
            ],
            ["script.sh"] = [new ErofsXattrEntry { Name = "user.shared", Value = "common"u8.ToArray() }],
            ["typed_dir/typed_file"] = [new ErofsXattrEntry { Name = "user.shared", Value = "common"u8.ToArray() }],
            ["dir/nested.txt"] =
            [
                new ErofsXattrEntry { Name = "user.color", Value = "blue"u8.ToArray() },
                new ErofsXattrEntry { Name = "user.alpha", Value = "1"u8.ToArray() },
                new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:old_label:s0"u8.ToArray() },
            ],
            ["excluded.txt"] =
            [
                new ErofsXattrEntry { Name = "user.keep", Value = "yes"u8.ToArray() },
                new ErofsXattrEntry { Name = "security.selinux", Value = "u:object_r:old_label:s0"u8.ToArray() },
            ],
        };

    private static void PinTimestamps(string root)
    {
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, pinned);
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(directory, pinned);
        }

        Directory.SetLastWriteTimeUtc(root, pinned);
    }

    private static Dictionary<string, ErofsFileEntry> ReadEntries(byte[] image)
    {
        using var parser = new ErofsParser(image);
        return parser.EnumerateEntries().ToDictionary(entry => entry.Path == "." ? string.Empty : entry.Path, StringComparer.Ordinal);
    }

    private static void AssertLabel(Dictionary<string, ErofsFileEntry> entries, string path, string expected)
    {
        Assert.Equal(Encoding.UTF8.GetBytes(expected), SelinuxLabel(entries, path));
    }

    private static byte[]? SelinuxLabel(Dictionary<string, ErofsFileEntry> entries, string path)
        => entries[path].Xattrs?.SingleOrDefault(attribute => attribute.Name == "security.selinux")?.Value;
}