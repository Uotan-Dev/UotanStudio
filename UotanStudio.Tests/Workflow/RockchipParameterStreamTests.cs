using System.Text;
using UotanStudio.Services.Flash;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class RockchipParameterStreamTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Parse_SplitUtf8AndLateUuid_PreservesEntries(bool wrap)
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(_directory.FullName, "parameter");
        const string prefix = "CMDLINE: mtdparts=rk:0x20@0x10(";
        var padding = new string(' ', 4095 - prefix.Length);
        var guid = Guid.NewGuid();
        var bytes = Encoding.UTF8.GetBytes($"{padding}{prefix}引导),-@0x30(data:grow):\0uuid:引导={guid:D}\n");
        await File.WriteAllBytesAsync(path, wrap ? RockchipParmContainer.Wrap(bytes) : bytes, token);

        var partitions = RockchipParameterParser.Parse(path, token);

        Assert.Equal(2, partitions.Count);
        Assert.Equal("引导", partitions[0].Name);
        Assert.Equal(guid, partitions[0].UniqueGuid);
        Assert.Equal(0x20, partitions[0].SizeSectors);
        Assert.Equal(0x30, partitions[1].OffsetSectors);
        Assert.True(partitions[1].IsGrow);
    }

    [Fact]
    public async Task Parse_CorruptTrailer_RejectsAndHonorsPreCancellation()
    {
        var path = Path.Combine(_directory.FullName, "parameter");
        var bytes = RockchipParmContainer.Wrap("CMDLINE: mtdparts=rk:1@0(boot)"u8);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);

        Assert.Throws<InvalidDataException>(() => RockchipParameterParser.Parse(path, TestContext.Current.CancellationToken));
        Assert.ThrowsAny<OperationCanceledException>(() => RockchipParameterParser.Parse(path, new CancellationToken(true)));
    }
}