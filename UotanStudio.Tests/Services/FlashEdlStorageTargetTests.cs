using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Services;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that the flash page's storage-target picker, its labels and the policy handed to the EDL session stay
/// index-for-index identical, so the medium the user sees is the medium the session declares.
/// <para>验证烧录页存储介质目标选择框、其标签与真正交给 EDL 会话的策略逐索引一致，使界面所见介质就是会话声明的介质。</para>
/// </summary>
public sealed class FlashEdlStorageTargetTests
{
    private static readonly (int Index, string Key, FirehoseStorageType? Declared, FirehoseStorageType? Fallback)[]
        PickerContract =
        [
            (0, "Flash_Auto", null, null),
            (1, "Flash_EdlStorageTargetUfs", FirehoseStorageType.Ufs, null),
            (2, "Flash_EdlStorageTargetEmmc", FirehoseStorageType.Emmc, null),
            (3, "Flash_EdlStorageTargetSpinor", FirehoseStorageType.Spinor, null),
            (4, "Flash_EdlStorageTargetNand", FirehoseStorageType.Nand, null),
            (5, "Flash_EdlStorageTargetNvme", FirehoseStorageType.Nvme, null)
        ];

    /// <summary>
    /// The contract itself: index 0 leaves the session default alone, so the automatic UFS-then-eMMC-then-named order
    /// stays in charge, and indexes 1 through 5 pin one medium each so no refused name may switch the target.
    /// <para>契约本身：索引 0 沿用会话默认，由先 UFS、再 eMMC、最后按拒绝语指明的自动顺序负责；索引 1 至 5 各自
    /// 锁定一种介质，被拒绝的名称不得切换目标。</para>
    /// </summary>
    [Fact]
    public void StoragePolicyForSelection_EveryPickerIndex_DeclaresTheContractedMedium()
    {
        foreach (var (index, _, declared, fallback) in PickerContract)
        {
            var policy = FlashViewModel.StoragePolicyForSelection(index);
            if (declared is not { } medium)
            {
                Assert.Null(policy);
                continue;
            }

            Assert.NotNull(policy);
            Assert.Equal(medium, policy.StorageType);
            Assert.Equal(fallback, policy.FallbackStorageType);
            Assert.True(policy.IsSatisfiedBy(medium));
            Assert.False(policy.AllowsTransitionTo(medium));
            foreach (var candidate in Enum.GetValues<FirehoseStorageType>())
            {
                Assert.Equal(candidate == fallback, policy.AllowsTransitionTo(candidate));
            }
        }
    }

    /// <summary>
    /// The labels and the mapping are two independent tables; this ties every key to the medium mapped at the same
    /// position, so a reordered label can never claim a medium the policy does not declare.
    /// <para>标签与映射是两张独立的表；该用例把每个键绑到同位置的介质，使重排后的标签绝不会声明策略未声明的介质。</para>
    /// </summary>
    [Fact]
    public void EdlStorageTargetResourceKeys_EveryPickerIndex_MatchesTheMappedPolicy()
    {
        var expectedKeys = PickerContract.Select(entry => entry.Key).ToArray();

        Assert.Equal(expectedKeys, FlashViewModel.EdlStorageTargetResourceKeys);
    }

    /// <summary>
    /// Every picker key must resolve to real text: a key registered here but absent from the resources would show
    /// its own identifier in the combo box and, for the medium rows, hide which target is being declared.
    /// <para>每个选择框键都必须解析出真实文本：在这里登记却缺失于资源的键会让下拉框显示键名本身，并让介质行隐藏
    /// 实际声明的目标。</para>
    /// </summary>
    [Fact]
    public void EdlStorageTargetResourceKeys_EveryKey_ResolvesToLocalizedText()
    {
        foreach (var key in FlashViewModel.EdlStorageTargetResourceKeys)
        {
            var label = LanguageService.Instance.GetString(key);

            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.NotEqual(key, label);
        }
    }

    /// <summary>
    /// A detached page reports index -1, and any index past the table must keep the session default instead of
    /// fabricating a medium. An index that silently mapped to eMMC would program the wrong device.
    /// <para>未附加页面报告索引 -1，表格之外的任何索引都必须沿用会话默认而不是凭空构造介质；静默映射到 eMMC
    /// 的索引会刷错设备。</para>
    /// </summary>
    [Fact]
    public void StoragePolicyForSelection_IndexOutsideThePicker_ReturnsNull()
    {
        Assert.Null(FlashViewModel.StoragePolicyForSelection(-1));
        Assert.Null(FlashViewModel.StoragePolicyForSelection(int.MinValue));
        Assert.Null(FlashViewModel.StoragePolicyForSelection(PickerContract.Length));
        Assert.Null(FlashViewModel.StoragePolicyForSelection(1024));
    }
}