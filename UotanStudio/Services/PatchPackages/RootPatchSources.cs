using UotanStudio.Firmware.Formats.Patcher;
using UotanStudio.Net.Components.Root;

namespace UotanStudio.Services.PatchPackages;

/// <summary>Root patch package families the boot patch window can provision.
/// <para>修补 Boot 窗口可在线供给的根补丁包类型族。</para></summary>
/// <remarks>The declaration order matches the source list the window presents, so the combo box index maps
/// directly onto this enum. <para>声明顺序与窗口呈现的列表顺序一致，因此下拉框索引可直接映射到本枚举。</para></remarks>
public enum RootPatchPackageSource
{
    /// <summary>Boot ramdisk patch package.<para>启动镜像内存盘修补包。</para></summary>
    Magisk,
    /// <summary>Alternate boot ramdisk patch package.<para>备用启动镜像内存盘修补包。</para></summary>
    MagiskAlpha,
    /// <summary>Kernel module or GKI package.<para>内核模块或 GKI 包。</para></summary>
    KernelSu,
    /// <summary>Kernel package supporting module, KPM and GKI modes.<para>支持模块、KPM 及 GKI 模式的内核包。</para></summary>
    SukiSu,
    /// <summary>Password-protected kernel patch package.<para>需要密码的内核修补包。</para></summary>
    APatch,
}

/// <summary>
/// Maps <see cref="RootPatchPackageSource"/> onto the source key, storage folder and expected package family.
/// <para>把 <see cref="RootPatchPackageSource"/> 映射到来源供应方键、存储文件夹与期望的包类型族。</para>
/// </summary>
public static class RootPatchSources
{
    /// <summary>kernel patch superkey the flash panel's root patch uses when the caller supplies none.
    /// <para>闪刷面板的 Root 修补在调用方未提供密钥时使用的 内核修补超级密钥。</para>
    /// </summary>
    /// <remarks>The patch core accepts any non-empty key. The boot patch window leaves its superkey field
    /// empty for the user to fill; this value only backs the flash panel, which has no key input.
    /// <para>修补核心接受任意非空密钥。修补 Boot 窗口的超级密钥框默认留空由用户填写；该值只供没有密钥输入的
    /// 闪刷面板内部使用。</para></remarks>
    public const string KernelPatchDefaultSuperKey = "123";

    /// <summary>Every provisionable source in presentation order.
    /// <para>按呈现顺序排列的全部可供给来源。</para></summary>
    /// <value>Five stable entries; the collection is immutable after initialization.
    /// <para>五个稳定条目；初始化后不可变。</para></value>
    public static IReadOnlyList<RootPatchPackageSource> All { get; } =
    [
        RootPatchPackageSource.Magisk,
        RootPatchPackageSource.MagiskAlpha,
        RootPatchPackageSource.KernelSu,
        RootPatchPackageSource.SukiSu,
        RootPatchPackageSource.APatch,
    ];

    extension(RootPatchPackageSource source)
    {
        /// <summary>Returns the catalog key of a source.
        /// <para>返回来源对应的清单键。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <returns>The key from <see cref="RootPatchCatalog"/>, which is also the storage folder name.
        /// <para><see cref="RootPatchCatalog"/> 中的键，同时作为存储文件夹名。</para></returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> is not a declared value.
        /// <para><paramref name="source"/> 不是已声明的取值。</para></exception>
        public string Key() => source switch
        {
            RootPatchPackageSource.Magisk => RootPatchCatalog.MagiskKey,
            RootPatchPackageSource.MagiskAlpha => RootPatchCatalog.MagiskAlphaKey,
            RootPatchPackageSource.KernelSu => RootPatchCatalog.KernelSuKey,
            RootPatchPackageSource.SukiSu => RootPatchCatalog.SukiSuKey,
            RootPatchPackageSource.APatch => RootPatchCatalog.APatchKey,
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown root patch source."),
        };

        /// <summary>Returns the folder name that holds this source's downloaded packages.
        /// <para>返回存放该来源已下载补丁包的文件夹名。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <returns>The lower-case source key, which is a stable on-disk name.
        /// <para>小写的来源键，即稳定的磁盘目录名。</para></returns>
        public string CommandFolderName() => source.Key();

        /// <summary>Returns the human-readable project name with canonical casing.
        /// <para>返回规范大小写的项目显示名称。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <returns>The source name with canonical casing. <para>按规范大小写显示的来源名称。</para></returns>
        public string DisplayName() => source switch
        {
            RootPatchPackageSource.Magisk => "Magisk",
            RootPatchPackageSource.MagiskAlpha => "Magisk Alpha",
            RootPatchPackageSource.KernelSu => "KernelSU",
            RootPatchPackageSource.SukiSu => "SukiSU",
            RootPatchPackageSource.APatch => "APatch",
            _ => source.Key(),
        };

        /// <summary>Returns the package family a source's downloads are expected to contain.
        /// <para>返回该来源的下载文件预期包含的包类型族。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <returns>The primary package family, or <see cref="BootPatchKind.Unknown"/> for an unrecognized source.
        /// <para>主要包类型；未识别的来源返回 <see cref="BootPatchKind.Unknown"/>。其他可用类型由 <see cref="Accepts"/> 判断。</para></returns>
        public BootPatchKind ExpectedKind() => source switch
        {
            RootPatchPackageSource.Magisk or RootPatchPackageSource.MagiskAlpha => BootPatchKind.Magisk,
            RootPatchPackageSource.KernelSu or RootPatchPackageSource.SukiSu => BootPatchKind.KernelSu,
            RootPatchPackageSource.APatch => BootPatchKind.APatch,
            _ => BootPatchKind.Unknown,
        };

        /// <summary>Reports whether a detected package family can be patched from this source.
        /// <para>判断检测到的包类型族能否由该来源修补。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <param name="kind">Detected package family. <para>检测到的包类型族。</para></param>
        /// <returns>True for the expected type, GKI images from either module source, or KPM builds from the combined source.
        /// <para>包类型符合预期、任一模块来源提供 GKI 镜像或多模式来源提供 KPM 包时返回 true。</para></returns>
        public bool Accepts(BootPatchKind kind)
            => kind == source.ExpectedKind()
                || (source == RootPatchPackageSource.SukiSu && kind == BootPatchKind.KernelPatch)
                || (source is RootPatchPackageSource.KernelSu or RootPatchPackageSource.SukiSu
                    && kind == BootPatchKind.GkiKernel);

        /// <summary>Returns the kernel patch superkey the flash panel uses for this source when the caller supplies none.
        /// <para>返回闪刷面板在该来源未提供密钥时使用的 内核修补超级密钥。</para></summary>
        /// <param name="source">Provisionable source. <para>可供给来源。</para></param>
        /// <returns><see cref="KernelPatchDefaultSuperKey"/> for the combined module and KPM source; <see langword="null"/> otherwise.
        /// <para>多模式模块来源返回 <see cref="KernelPatchDefaultSuperKey"/>；其他来源为 <see langword="null"/>。</para></returns>
        public string? DefaultSuperKey()
            => source == RootPatchPackageSource.SukiSu ? KernelPatchDefaultSuperKey : null;
    }

    /// <summary>Maps a source list index onto a source.
    /// <para>把来源列表索引映射为来源。</para></summary>
    /// <param name="index">Zero-based index in presentation order. <para>按呈现顺序的零基索引。</para></param>
    /// <returns>The matching source, or <see langword="null"/> when the index is outside the list.
    /// <para>匹配的来源；索引超出列表时为 <see langword="null"/>。</para></returns>
    public static RootPatchPackageSource? FromIndex(int index)
        => index >= 0 && index < All.Count ? All[index] : null;
}