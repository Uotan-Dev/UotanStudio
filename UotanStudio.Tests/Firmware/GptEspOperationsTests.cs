using UotanStudio.Firmware.BlockImage.Gpt;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class GptEspOperationsTests
{
    [Fact]
    public void SetEfiSystemPartitionType_PreservesIdentityRangeAttributesAndName()
    {
        var id = Guid.NewGuid();
        var partition = new GptPartition(2, Guid.NewGuid(), id, 2048, 4095, 5, "EFI", 1_048_576, 1_048_576);

        var result = GptEspOperations.SetEfiSystemPartitionType(partition);

        Assert.Equal(GptTypePresets.EfiSystemPartition, result.TypeId);
        Assert.Equal(id, result.Id);
        Assert.Equal(partition.FirstLba, result.FirstLba);
        Assert.Equal(partition.LastLba, result.LastLba);
        Assert.Equal(partition.Attributes, result.Attributes);
        Assert.Equal(partition.Name, result.Name);
        Assert.True(GptEspOperations.IsEfiSystemPartition(result));
    }
}
