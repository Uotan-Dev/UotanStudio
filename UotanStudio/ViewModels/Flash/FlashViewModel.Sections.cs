using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Services;

namespace UotanStudio.ViewModels.Flash;

/// <summary>
/// Persists the flash page's side-section expander flags and seeds them from the persisted identifiers at
/// construction; switching to the page always starts with every section collapsed.
/// <para>持久化烧录页面侧边分类的展开标志，并在构造时按持久化标识播种；切入页面时总是全部收起。</para>
/// </summary>
public sealed partial class FlashViewModel
{
    private bool _loadingSectionExpansion;

    /// <summary>Whether the Qualcomm EDL section is expanded. <para>高通 EDL 分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isEdlSectionExpanded;

    /// <summary>Whether the MediaTek section is expanded. <para>联发科分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isMtkSectionExpanded;

    /// <summary>Whether the Rockchip section is expanded. <para>瑞芯微分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isRockchipSectionExpanded;

    /// <summary>Whether the Sunxi section is expanded. <para>全志分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isSunxiSectionExpanded;

    /// <summary>Whether the UNISOC section is expanded. <para>紫光展锐分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isUnisocSectionExpanded;

    /// <summary>Whether the NVIDIA Tegra section is expanded. <para>NVIDIA Tegra 分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isNvidiaSectionExpanded;

    /// <summary>Whether the AMLogic Amlogic section is expanded. <para>晶晨 Amlogic 分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isAmlogicSectionExpanded;

    /// <summary>Whether the image operations section is expanded. <para>镜像操作分类是否展开。</para></summary>
    [ObservableProperty]
    private bool _isImageSectionExpanded;

    partial void OnIsEdlSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsMtkSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsRockchipSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsSunxiSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsUnisocSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsNvidiaSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsAmlogicSectionExpandedChanged(bool value) => PersistSectionExpansion();

    partial void OnIsImageSectionExpandedChanged(bool value) => PersistSectionExpansion();


    private void LoadSectionExpansion()
    {
        var sections = SettingsPersistenceService.Instance.LoadSettings().ExpandedFlashSections;
        _loadingSectionExpansion = true;
        try
        {
            IsEdlSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Edl);
            IsMtkSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Mtk);
            IsRockchipSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Rockchip);
            IsSunxiSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Sunxi);
            IsUnisocSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Unisoc);
            IsNvidiaSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Nvidia);
            IsAmlogicSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Amlogic);
            IsImageSectionExpanded = FlashSectionState.IsExpanded(sections, FlashSectionState.Image);
        }
        finally
        {
            _loadingSectionExpansion = false;
        }
    }

    private void PersistSectionExpansion()
    {
        if (_loadingSectionExpansion)
        {
            return;
        }

        SettingsPersistenceService.Instance.SaveExpandedFlashSections(FlashSectionState.Capture(
            IsEdlSectionExpanded,
            IsMtkSectionExpanded,
            IsRockchipSectionExpanded,
            IsImageSectionExpanded,
            IsSunxiSectionExpanded,
            IsUnisocSectionExpanded,
            IsNvidiaSectionExpanded,
            IsAmlogicSectionExpanded));
    }
}