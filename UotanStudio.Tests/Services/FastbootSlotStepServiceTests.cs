using UotanStudio.Services.Flash;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Coverage for the host fastboot slot normalization shared by slot switching and non-image flash steps:
/// AOSP accepts a reported slot with or without one leading underscore.
/// <para>宿主 fastboot 槽位归一化的覆盖：槽位切换与非镜像刷写步骤共用同一规则，AOSP 接受带或不带一个
/// 前导下划线的上报槽位。</para>
/// </summary>
public sealed class FastbootSlotStepServiceTests
{
    [Theory]
    [InlineData("a", "a")]
    [InlineData("_a", "a")]
    [InlineData(" _b ", "b")]
    [InlineData("__a", "_a")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeSlot_ReportedSlotValue_TrimsAndStripsOneLeadingUnderscore(string? reported, string expected)
    {
        Assert.Equal(expected, FastbootSlotService.NormalizeSlot(reported));
    }

    [Theory]
    [InlineData("_a", "b")]
    [InlineData("a", "b")]
    [InlineData("_b", "a")]
    [InlineData("b", "a")]
    [InlineData(" _a ", "b")]
    public void GetOtherSlot_NormalizedCurrentSlot_ReturnsTheOtherSlot(string reported, string expected)
    {
        Assert.Equal(expected, FastbootSlotService.GetOtherSlot(reported));
    }

    [Theory]
    [InlineData("")]
    [InlineData("_")]
    [InlineData("c")]
    [InlineData(null)]
    public void GetOtherSlot_UnrecognizedCurrentSlot_ThrowsInvalidOperationException(string? reported)
    {
        Assert.Throws<InvalidOperationException>(() => FastbootSlotService.GetOtherSlot(reported));
    }

    [Theory]
    [InlineData("system", "_a", "system_a")]
    [InlineData("system", "a", "system_a")]
    [InlineData("system", "b", "system_b")]
    [InlineData("system", " _b ", "system_b")]
    [InlineData("system_a", "_b", "system_a")]
    [InlineData("system_b", "a", "system_b")]
    [InlineData("system", "c", "system")]
    [InlineData("system", null, "system")]
    public void ResolveLogicalPartitionName_CurrentSlot_AppendsOnlyToBaseName(string partition, string? currentSlot, string expected)
    {
        Assert.Equal(expected, FastbootStepService.ResolveLogicalPartitionName(partition, currentSlot));
    }

    [Theory]
    [InlineData("other", "_a", "b")]
    [InlineData("other", "a", "b")]
    [InlineData("other", "_b", "a")]
    [InlineData("other", " b ", "a")]
    [InlineData("_a", null, "a")]
    [InlineData("a", "_b", "a")]
    [InlineData("b", null, "b")]
    [InlineData("_b", null, "b")]
    public void ResolveSetActiveTarget_StepPartition_ReturnsNormalizedTarget(string partition, string? currentSlot, string expected)
    {
        Assert.Equal(expected, FastbootStepService.ResolveSetActiveTarget(partition, currentSlot));
    }

    [Theory]
    [InlineData("other", null)]
    [InlineData("other", "_")]
    [InlineData("other", "c")]
    public void ResolveSetActiveTarget_OtherWithUnrecognizedCurrentSlot_ThrowsInvalidOperationException(string partition, string? currentSlot)
    {
        Assert.Throws<InvalidOperationException>(() => FastbootStepService.ResolveSetActiveTarget(partition, currentSlot));
    }

    [Theory]
    [InlineData("c")]
    [InlineData("_c")]
    [InlineData("")]
    public void ResolveSetActiveTarget_InvalidExplicitTarget_ThrowsInvalidDataException(string partition)
    {
        Assert.Throws<InvalidDataException>(() => FastbootStepService.ResolveSetActiveTarget(partition, "a"));
    }
}