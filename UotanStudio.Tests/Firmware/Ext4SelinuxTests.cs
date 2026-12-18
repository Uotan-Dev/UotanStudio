using System.Security.Cryptography;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4SelinuxTests
{
    private const int BlockSize = 4096;
    private const int InodeSize = 256;
    private const long DefaultTargetSizeBytes = 16L * 1024 * 1024;
    private const long BuildTimeSeconds = 1_700_000_000;
    private static readonly byte[] GoldenUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];
    private static readonly byte[] GoldenHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];
    private static readonly byte[] CapSetUidAndSetGid = [0x01, 0x00, 0x00, 0x02, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    [Fact]
    public void Build_FileContextsExactRegexAndTypePrefix_WritesLabelsWithNulTerminator()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var contexts = temp.Write("file_contexts",
            "/system(/.*)? u:object_r:system_file:s0\n"
            + "/system/lost\\+found u:object_r:lostfound_file:s0\n"
            + "/system/hello\\.txt u:object_r:hello_file:s0\n"
            + "/system/hello\\.txt -d u:object_r:dir_only:s0\n"
            + "/system/empty -d u:object_r:empty_dir:s0\n"
            + "/system/link -l u:object_r:link_file:s0\n"
            + "/system/sub/.* u:object_r:sub_regex_file:s0\n");
        var output = Path.Combine(temp.Path, "out", "labels.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, contexts));

        var entries = ReadEntries(output);
        AssertLabel(entries["."], "u:object_r:system_file:s0");
        AssertLabel(entries["lost+found"], "u:object_r:lostfound_file:s0");
        AssertLabel(entries["hello.txt"], "u:object_r:hello_file:s0");
        AssertLabel(entries["empty"], "u:object_r:empty_dir:s0");
        AssertLabel(entries["link"], "u:object_r:link_file:s0");
        AssertLabel(entries["sub"], "u:object_r:system_file:s0");
        AssertLabel(entries["sub/in.txt"], "u:object_r:sub_regex_file:s0");
        Assert.Equal("6924d750eb343642d73db5b37084aac3a20729df072f21a8dccaa72c67a8910b", HashFile(output));
    }

    [Fact]
    public void Build_FileContextsMultiplePaths_LaterPathOverridesEarlier()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var first = temp.Write("file_contexts.first",
            "/system(/.*)? u:object_r:generic:s0\n"
            + "/system/hello\\.txt u:object_r:first_hello:s0\n"
            + "/system/sub/.* u:object_r:first_sub:s0\n");
        var second = temp.Write("file_contexts.second",
            "/system/hello\\.txt u:object_r:second_hello:s0\n"
            + "/system/sub/.* u:object_r:second_sub:s0\n");
        var output = Path.Combine(temp.Path, "out", "multi.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, "," + first + ",," + second + ","));

        var entries = ReadEntries(output);
        AssertLabel(entries["."], "u:object_r:generic:s0");
        AssertLabel(entries["hello.txt"], "u:object_r:second_hello:s0");
        AssertLabel(entries["sub/in.txt"], "u:object_r:second_sub:s0");
    }

    [Fact]
    public void Build_FileContextsUpToEightPaths_LoadedAndNineRejected()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var contexts = temp.Write("file_contexts", "/system/hello\\.txt u:object_r:hello_file:s0\n/system(/.*)? u:object_r:system_file:s0\n");
        var eight = string.Join(',', Enumerable.Repeat(contexts, 8));
        var output = Path.Combine(temp.Path, "out", "eight.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, eight));
        AssertLabel(ReadEntries(output)["hello.txt"], "u:object_r:hello_file:s0");

        var nineOutput = Path.Combine(temp.Path, "out", "nine.img");
        var error = Assert.Throws<ArgumentException>(() =>
            Ext4Builder.Build(source, nineOutput, CreateOptions(fsConfig, string.Join(',', Enumerable.Repeat(contexts, 9)))));
        Assert.Contains("at most 8", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(nineOutput));
    }

    [Theory]
    [InlineData("/system(/.*)? u:object_r:generic:s0\n/system/hello\\.txt <<none>>\n", "Excluded")]
    [InlineData("/system/other u:object_r:other:s0\n", "NoMatch")]
    public void Build_FileContextsUnresolvedLabel_FailsWithoutLeavingOutput(string contextText, string expectedStatus)
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var contexts = temp.Write("file_contexts", contextText);
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "fatal.img");

        var error = Assert.Throws<InvalidOperationException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, contexts)));

        Assert.Contains(expectedStatus, error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_MissingFileContexts_ThrowsFileNotFoundAndPreservesExistingOutput()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "existing.img");
        var sentinel = "existing image"u8.ToArray();
        File.WriteAllBytes(output, sentinel);
        var missing = Path.Combine(temp.Path, "missing_file_contexts");

        Assert.Throws<FileNotFoundException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, missing)));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_MalformedFileContexts_ThrowsInvalidDataException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var contexts = temp.Write("file_contexts", "/system/[ u:object_r:broken:s0\n");
        var output = Path.Combine(temp.Path, "out", "malformed.img");

        Assert.Throws<InvalidDataException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, contexts)));

        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_NoFileContexts_WritesNoSelinuxLabels()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var output = Path.Combine(temp.Path, "out", "unlabeled.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, null));

        var entries = ReadEntries(output);
        Assert.All(entries.Values, static entry => Assert.False(entry.Xattrs?.ContainsKey("security.selinux") ?? false));
        Assert.Equal(0x81A4, entries["hello.txt"].Mode);
    }

    [Fact]
    public void Build_FileContextsWithOnlyEmptyTokens_WritesNoSelinuxLabels()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config", FullFsConfig);
        var output = Path.Combine(temp.Path, "out", "empty-tokens.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, ",,,"));

        Assert.All(ReadEntries(output).Values, static entry => Assert.False(entry.Xattrs?.ContainsKey("security.selinux") ?? false));
    }

    [Fact]
    public void Build_FileContextsWithoutFsConfig_AppliesBuiltinFsConfigAndLabels()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "bin"));
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        temp.Write("source/hello.txt", "hello selinux\n");
        temp.Write("source/bin/run-as", "#!/bin/sh\n");
        temp.Write("source/bin/tool", "#!/bin/sh\n");
        temp.Write("source/sub/in.txt", "sub\n");
        PinFixtureTimes(source);
        var contexts = temp.Write("file_contexts",
            "/system(/.*)? u:object_r:system_file:s0\n"
            + "/system/lost\\+found u:object_r:lostfound_file:s0\n"
            + "/system/bin/run-as u:object_r:runas_exec:s0\n");
        var output = Path.Combine(temp.Path, "out", "builtin.img");

        Ext4Builder.Build(source, output, CreateOptions(null, contexts));

        var entries = ReadEntries(output);
        Assert.Equal((0u, 0u, (ushort)0x41ED), (entries["."].Uid, entries["."].Gid, entries["."].Mode));
        Assert.Equal((0u, 2000u, (ushort)0x41E9), (entries["bin"].Uid, entries["bin"].Gid, entries["bin"].Mode));
        Assert.Equal((0u, 2000u, (ushort)0x81E8), (entries["bin/run-as"].Uid, entries["bin/run-as"].Gid, entries["bin/run-as"].Mode));
        Assert.Equal((0u, 2000u, (ushort)0x81ED), (entries["bin/tool"].Uid, entries["bin/tool"].Gid, entries["bin/tool"].Mode));
        Assert.Equal((0u, 0u, (ushort)0x81A4), (entries["hello.txt"].Uid, entries["hello.txt"].Gid, entries["hello.txt"].Mode));
        Assert.Equal((0u, 0u, (ushort)0x41ED), (entries["sub"].Uid, entries["sub"].Gid, entries["sub"].Mode));
        Assert.Equal((0u, 0u, (ushort)0x81A4), (entries["sub/in.txt"].Uid, entries["sub/in.txt"].Gid, entries["sub/in.txt"].Mode));
        AssertLabel(entries["."], "u:object_r:system_file:s0");
        AssertLabel(entries["bin/run-as"], "u:object_r:runas_exec:s0");
        AssertLabel(entries["hello.txt"], "u:object_r:system_file:s0");
        AssertLabel(entries["lost+found"], "u:object_r:lostfound_file:s0");
        Assert.True(entries["bin/run-as"].Xattrs!.TryGetValue("security.capability", out var capability));
        Assert.Equal(CapSetUidAndSetGid, capability);
        Assert.False(entries["bin/tool"].Xattrs!.ContainsKey("security.capability"));
        Assert.Equal("dbe3c7606070280cb46fa57952abe12a19dafa383593946c43dbf97018e78fe2", HashFile(output));
    }

    [Fact]
    public void Build_FileContextsWithFsConfigCapabilities_WritesBothXattrs()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "bin"));
        temp.Write("source/hello.txt", "hello selinux\n");
        temp.Write("source/bin/ping", "#!/bin/sh\nexit 0\n");
        PinFixtureTimes(source);
        var fsConfig = temp.Write("fs_config",
            "/ 0 0 0755\n/lost+found 0 0 0700\n/system 0 0 0755\n/system/hello.txt 0 0 0644\n"
            + "/system/bin 0 0 0755\n/system/bin/ping 0 0 0755 capabilities=0x2000\n");
        var contexts = temp.Write("file_contexts",
            "/system(/.*)? u:object_r:system_file:s0\n"
            + "/system/bin/ping u:object_r:ping_exec:s0\n");
        var output = Path.Combine(temp.Path, "out", "caps-labels.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, contexts));

        var ping = ReadEntries(output)["bin/ping"];
        AssertLabel(ping, "u:object_r:ping_exec:s0");
        Assert.True(ping.Xattrs!.TryGetValue("security.capability", out var capability));
        Assert.Equal(20, capability.Length);
        Assert.Equal([0x01, 0x00, 0x00, 0x02, 0x00, 0x20, 0x00, 0x00], capability.AsSpan(0, 8).ToArray());
        Assert.Equal(new byte[12], capability.AsSpan(8, 12).ToArray());
    }

    [Fact]
    public void Build_MountPointRoot_LooksUpRootAndChildPaths()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp);
        var fsConfig = temp.Write("fs_config",
            "/ 0 0 0755\n/lost+found 0 0 0700\n/hello.txt 0 0 0644\n/empty 0 0 0755\n"
            + "/link 0 0 0777\n/sub 0 0 0755\n/sub/in.txt 0 0 0644\n");
        var contexts = temp.Write("file_contexts",
            "/ u:object_r:rootfs:s0\n"
            + "/lost\\+found u:object_r:lostfound_file:s0\n"
            + "/hello\\.txt u:object_r:hello_file:s0\n"
            + "/empty -d u:object_r:empty_dir:s0\n"
            + "/link -l u:object_r:link_file:s0\n"
            + "/sub(/.*)? u:object_r:sub_file:s0\n");
        var output = Path.Combine(temp.Path, "out", "root-mount.img");

        Ext4Builder.Build(source, output, CreateOptions(fsConfig, contexts, "/"));

        var entries = ReadEntries(output);
        AssertLabel(entries["."], "u:object_r:rootfs:s0");
        AssertLabel(entries["lost+found"], "u:object_r:lostfound_file:s0");
        AssertLabel(entries["hello.txt"], "u:object_r:hello_file:s0");
        AssertLabel(entries["empty"], "u:object_r:empty_dir:s0");
        AssertLabel(entries["link"], "u:object_r:link_file:s0");
        AssertLabel(entries["sub"], "u:object_r:sub_file:s0");
        AssertLabel(entries["sub/in.txt"], "u:object_r:sub_file:s0");
        Assert.Equal("4612804d3d30f3813a31a5ef156f478524ee1b5dce1c4fb93c5e62ea4599d4b8", HashFile(output));
    }

    [Fact]
    public async Task Pack_PreservedExtractionWithFileContextsOverride_KeepsSavedLabelsAndInheritsParentLabel()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "preserved-source");
        Directory.CreateDirectory(source);
        temp.Write("preserved-source/hello.txt", "hello selinux\n");
        temp.Write("preserved-source/sub/in.txt", "sub\n");
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        PinFixtureTimes(source);
        var fsConfig = temp.Write("fs_config",
            "/ 0 0 0755\n/lost+found 0 0 0700\n/system 0 0 0755\n/system/hello.txt 0 0 0644\n"
            + "/system/empty 0 0 0755\n/system/sub 0 0 0755\n/system/sub/in.txt 0 0 0644\n");
        var contexts = temp.Write("file_contexts",
            "/system(/.*)? u:object_r:system_file:s0\n"
            + "/system/hello\\.txt u:object_r:preserved_hello:s0\n"
            + "/system/sub/.* u:object_r:preserved_sub:s0\n");
        var image = Path.Combine(temp.Path, "out", "source.img");
        Ext4Builder.Build(source, image, CreateOptions(fsConfig, contexts));
        IFormatHandler handler = new Ext4FormatHandler();
        var extraction = Path.Combine(temp.Path, "extracted");
        var unpack = await handler.UnpackAsync(image, extraction, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unpack.Success, unpack.Summary);
        Directory.CreateDirectory(Path.Combine(extraction, "sub"));
        File.WriteAllText(Path.Combine(extraction, "sub", "new.txt"), "new file\n");
        var output = Path.Combine(temp.Path, "out", "rebuilt.img");

        using (RepackMetadata.UsePackingOverrides(new Dictionary<string, string> { ["FileContextsPath"] = contexts }))
        {
            var packed = await handler.PackAsync(extraction, output, TestContext.Current.CancellationToken);
            Assert.True(packed.Success, packed.Summary);
        }

        var entries = ReadEntries(output);
        AssertLabel(entries["hello.txt"], "u:object_r:preserved_hello:s0");
        AssertLabel(entries["sub/in.txt"], "u:object_r:preserved_sub:s0");
        AssertLabel(entries["sub/new.txt"], "u:object_r:preserved_sub:s0");
        AssertLabel(entries["."], "u:object_r:system_file:s0");
    }

    private const string FullFsConfig =
        "/ 0 0 0755\n/lost+found 0 0 0700\n/system 0 0 0755\n/system/hello.txt 0 0 0644\n"
        + "/system/empty 0 0 0755\n/system/link 0 0 0777\n/system/sub 0 0 0755\n/system/sub/in.txt 0 0 0644\n";

    private static Ext4Options CreateOptions(string? fsConfigPath, string? fileContextsPath, string mountPoint = "/system")
        => new()
        {
            TargetSizeBytes = DefaultTargetSizeBytes,
            BlockSize = BlockSize,
            InodeSize = InodeSize,
            Uuid = GoldenUuid.ToArray(),
            HashSeed = GoldenHashSeed.ToArray(),
            BuildTime = BuildTimeSeconds,
            VolumeName = "system",
            FsConfigPath = fsConfigPath,
            FileContextsPath = fileContextsPath,
            MountPoint = mountPoint,
        };

    private static string CreateFixture(TempDirectory temp)
    {
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        temp.Write("source/hello.txt", "hello selinux\n");
        temp.Write("source/sub/in.txt", "sub\n");
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        File.CreateSymbolicLink(Path.Combine(source, "link"), "hello.txt");
        PinFixtureTimes(source);
        return source;
    }

    private static void PinFixtureTimes(string source)
    {
        var pinned = DateTimeOffset.FromUnixTimeSeconds(BuildTimeSeconds).UtcDateTime;
        foreach (var path in Directory.EnumerateFileSystemEntries(source, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.SetLastWriteTimeUtc(path, pinned);
            }
            else
            {
                File.SetLastWriteTimeUtc(path, pinned);
            }
        }

        Directory.SetLastWriteTimeUtc(source, pinned);
    }

    private static Dictionary<string, Ext4Parser.Ext4FileEntry> ReadEntries(string image)
    {
        using var parser = new Ext4Parser(image);
        return parser.ListEntriesWithRoot().ToDictionary(static entry => entry.Path, static entry => entry, StringComparer.Ordinal);
    }

    private static void AssertLabel(Ext4Parser.Ext4FileEntry entry, string expected)
    {
        Assert.NotNull(entry.Xattrs);
        Assert.True(entry.Xattrs!.TryGetValue("security.selinux", out var value));
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        Assert.Equal(expectedBytes.Length + 1, value.Length);
        Assert.Equal(expectedBytes, value.AsSpan(0, expectedBytes.Length).ToArray());
        Assert.Equal(0, value[^1]);
        Assert.Equal(expected, Encoding.UTF8.GetString(value, 0, value.Length - 1));
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}