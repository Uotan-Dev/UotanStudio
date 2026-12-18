using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Covers the host-metadata path of the EROFS writer that runs without an edit plan: the superblock slot a
/// small-block multi-device image must never overwrite.
/// <para>覆盖 EROFS 写入方在没有编辑计划时执行的宿主元数据路径：小块设备多设备镜像绝不得覆写的超级块槽位。</para>
/// </summary>
public class ErofsUnixMetadataCollectionTests
{
    [Fact]
    public void Build_ExtraDevicesWithFiveTwelveByteBlocks_KeepsSuperblockSlotIntact()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", "payload"u8.ToArray());
        var descriptors = new ErofsDeviceSpec[8];
        for (var index = 0; index < descriptors.Length; index++)
        {
            descriptors[index] = new ErofsDeviceSpec($"ext{index}.img", 4096);
        }

        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = 512,
            Compress = false,
            ExtraDeviceCount = 8,
            ExtraDeviceImages = descriptors,
        });

        var superblock = ErofsSuperblock.FromImage(image);
        var tableStart = (long)superblock.DevtSlotoff * ErofsDeviceSlot.Size;
        Assert.Equal((ushort)8, superblock.ExtraDevices);
        Assert.True(tableStart >= ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize,
            $"The device table at byte {tableStart} overwrote the superblock slot.");
        for (var index = 0; index < descriptors.Length; index++)
        {
            var slot = ErofsDeviceSlot.FromBytes(
                image.AsSpan((int)(tableStart + index * ErofsDeviceSlot.Size), ErofsDeviceSlot.Size),
                superblock.Has48Bit);
            Assert.Equal($"ext{index}.img", Encoding.UTF8.GetString(slot.Tag).TrimEnd('\0'));
            Assert.Equal((ulong)(4096 / 512), slot.Blocks);
        }

        using var primary = new MemoryStream(image, writable: false);
        var streams = new Stream[descriptors.Length + 1];
        streams[0] = primary;
        try
        {
            for (var index = 0; index < descriptors.Length; index++)
            {
                streams[index + 1] = new MemoryStream(new byte[4096], writable: false);
            }

            using var parser = new ErofsParser(streams);
            Assert.Equal("payload", Encoding.UTF8.GetString(parser.ReadFileBytes("data.bin")));
        }
        finally
        {
            for (var index = 1; index < streams.Length; index++)
            {
                streams[index]?.Dispose();
            }
        }
    }
}