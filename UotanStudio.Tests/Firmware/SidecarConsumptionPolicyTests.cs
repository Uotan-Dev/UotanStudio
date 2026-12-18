using System.Text;
using System.Text.Json.Nodes;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Firmware.Formats.Cpio;
using UotanStudio.Firmware.Shared.Archive.Models;
using UotanStudio.Firmware.Shared.Archive.Writing;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Locks the consumption policy for preserved extractions: <c>metadata.json</c> is the only attribute table a
/// pack reads, and flat sidecars remain extraction-time exports.
/// <para>固定受保留解包的消费策略：<c>metadata.json</c> 是打包唯一读取的属性表，扁平附属文件只是解包期导出物。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class SidecarConsumptionPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uotan-sidecar-policy-" + Guid.NewGuid().ToString("N"));
    private readonly IDisposable _scope = RepackMetadata.UseContext(RepackMetadataContext.LocalDirectory);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public SidecarConsumptionPolicyTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task CpioRepack_RestoresUidGidMode_FromStructuredPayload()
    {
        var image = Path.Combine(_root, "ramdisk.cpio");
        using (var output = File.Create(image))
        {
            new CpioArchive().SaveAll(output,
            [
                new ArchiveEntry
                {
                    Name = "bin",
                    Data = [],
                    Metadata = new ArchiveEntryMetadata
                    {
                        FileType = CpioFileType.Directory,
                        Mode = 0x41E8,
                        UserId = 2000,
                        GroupId = 3000,
                        LinkCount = 2,
                        ModificationTimeUnixSeconds = 1_700_000_000,
                        UnixPermissions = 0x1E8,
                    },
                },
                new ArchiveEntry
                {
                    Name = "bin/tool",
                    Data = Encoding.UTF8.GetBytes("tool"),
                    Metadata = new ArchiveEntryMetadata
                    {
                        FileType = CpioFileType.Regular,
                        Mode = 0x81E8,
                        UserId = 2000,
                        GroupId = 3000,
                        LinkCount = 1,
                        ModificationTimeUnixSeconds = 1_700_000_001,
                        UnixPermissions = 0x1E8,
                    },
                },
            ], ArchiveFormat.NewAscii, new WriteOptions { IncludeTrailer = true });
        }

        var extracted = Path.Combine(_root, "ramdisk");
        var unpacked = await new CpioFormatHandler().UnpackAsync(image, extracted, cancellationToken: Token);
        Assert.True(unpacked.Success, unpacked.Summary);

        var payload = FileSystemMetadataOverrides.TryLoadDocument(RepackMetadata.Read(extracted)!);
        Assert.NotNull(payload);
        Assert.True(FileSystemMetadataOverrides.TryGetFsConfig(payload!.FsConfig, "bin/tool", out var preserved));
        Assert.Equal(2000u, preserved.Uid);
        Assert.Equal(3000u, preserved.Gid);
        Assert.Equal((ushort)0x1E8, preserved.Mode);
        Assert.False(File.Exists(Path.Combine(extracted, "ramdisk_fs_config")));

        DropRecordedEntry(extracted, "bin/tool");
        File.WriteAllLines(Path.Combine(extracted, "ramdisk_fs_config"), ["/bin/tool 1 1 0600 0"]);

        var repackedImage = Path.Combine(_root, "repacked.cpio");
        var packed = await new CpioFormatHandler().PackAsync(extracted, repackedImage, Token);
        Assert.True(packed.Success, packed.Summary);

        using var repackedStream = File.OpenRead(repackedImage);
        var repackedEntries = new CpioArchive().ReadAll(repackedStream, ArchiveFormat.NewAscii);
        var tool = repackedEntries.Single(entry => entry.Name == "bin/tool");
        Assert.Equal(2000u, tool.Metadata.UserId);
        Assert.Equal(3000u, tool.Metadata.GroupId);
        Assert.Equal(0x1E8, tool.Metadata.UnixPermissions);
        Assert.Equal("tool", Encoding.UTF8.GetString(tool.Data));
    }

    [Fact]
    public async Task Unpack_FlatExportCannotExpressAPath_RecordsWarningInPackingNotes()
    {
        var source = Path.Combine(_root, "warn-source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "sp ace.txt"), "warning-input");
        var image = Path.Combine(_root, "warn.img");
        Ext4Builder.Build(source, image);

        var extracted = Path.Combine(_root, "warn-unpacked");
        var unpacked = await new Ext4FormatHandler().UnpackAsync(image, extracted, cancellationToken: Token);
        Assert.True(unpacked.Success, unpacked.Summary);

        var metadata = RepackMetadata.Read(extracted)!;
        Assert.NotNull(FileSystemMetadataOverrides.TryLoadDocument(metadata));
        Assert.True(metadata.CanPackDirectory);
        Assert.Contains("Flat metadata export reported", metadata.PackingNotes, StringComparison.Ordinal);
        Assert.Contains("fs_config: /sp ace.txt", metadata.PackingNotes, StringComparison.Ordinal);
    }

    private static void DropRecordedEntry(string extracted, string projection)
    {
        var metadataPath = Path.Combine(extracted, RepackMetadata.FileName);
        var document = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        var entries = document["configuration"]!["cpio"]!["entries"]!.AsArray();
        var recorded = entries.Single(item => (string?)item!["projection"] == projection);
        entries.Remove(recorded);
        File.WriteAllText(metadataPath, document.ToJsonString());
    }

    public void Dispose()
    {
        _scope.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}