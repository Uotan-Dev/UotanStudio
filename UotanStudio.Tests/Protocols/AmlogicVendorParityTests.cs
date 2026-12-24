using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Amlogic;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AmlogicVendorParityTests
{
    [Fact]
    public void MediaPacket_MatchesTheVendorV2Layout()
    {
        var packet = new byte[AmlogicConstants.MediaPacket];

        AmlogicFrames.WriteMediaPacket(packet, retry: 1, length: 0x10000, sequence: 0x120, checksum: 0x89ABCDEF);

        Assert.Equal(new byte[]
        {
            1, 0, 0, 0,
            0, 0, 1, 0,
            0x20, 0x01, 0, 0,
            0xEF, 0xCD, 0xAB, 0x89,
            0xEF, 0x00,
            0x00, 0x02,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
        }, packet);
    }

    [Fact]
    public void LargeMemoryHeader_MatchesTheProtocolGuideExample()
    {
        var header = new byte[16];

        AmlogicFrames.WriteLargeMemHeader(header, 0xD900C000, 0x20, 0x69D2, 0);

        Assert.Equal(new byte[]
        {
            0x00, 0xC0, 0x00, 0xD9,
            0x20, 0x00, 0x00, 0x00,
            0xD2, 0x69, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00
        }, header);
    }

    [Fact]
    public void AmlcTrailer_MatchesTheVendorAmLsLayout()
    {
        var chunk = new byte[0x200];
        for (var index = 0; index < chunk.Length; index++)
        {
            chunk[index] = (byte)(index * 7);
        }

        var packet = AmlogicFrames.BuildAmlcFinalPacket(1, 0xDC0C1BE2, chunk);

        Assert.Equal(512, packet.Length);
        Assert.Equal("AMLS", Encoding.ASCII.GetString(packet, 0, 4));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4)));
        Assert.Equal(0xDC0C1BE2u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(12)));
        Assert.Equal(chunk.AsSpan(16, 496).ToArray(), packet.AsSpan(16, 496).ToArray());
    }

    [Fact]
    public void Timeouts_MatchTheVendorTransferBudgets()
    {
        Assert.Equal(50_000, AmlogicConstants.ControlTimeoutMs);
        Assert.Equal(5_000, AmlogicConstants.IdentifyTimeoutMs);
        Assert.Equal(30_000, AmlogicConstants.BulkTimeoutMs);
        Assert.Equal(30_000, AmlogicConstants.MediaTimeoutMs);
        Assert.Equal(60_000, AmlogicConstants.StatusTimeoutMs);
        Assert.Equal(2_000, AmlogicConstants.DiskInitialDelayMs);
        Assert.Equal(3, AmlogicConstants.MediaAttempts);
        Assert.Equal(12 * 60 * 1_000, AmlogicConstants.MediaBusyRetries * AmlogicConstants.MediaBusyDelayMs);
        Assert.Equal(20 * 60 * 1_000, AmlogicConstants.BulkBusyRetries * AmlogicConstants.BulkBusyDelayMs);
    }

    [Theory]
    [InlineData(0x00, "normal")]
    [InlineData(0xFE, "sparse")]
    [InlineData(0x1FE, "normal")]
    [InlineData(0x2FE, "ubifs")]
    public void StorageFormat_MapsTheVendorFileTypesToDownloadTypes(uint fileType, string expected)
    {
        var entry = new AmlogicFlashEntry("boot.PARTITION", "PARTITION", "boot", 0, 16, false,
            AmlogicFlashEntryKind.Storage)
        {
            FileType = fileType
        };

        Assert.Equal(expected, entry.StorageFormat);
    }
}