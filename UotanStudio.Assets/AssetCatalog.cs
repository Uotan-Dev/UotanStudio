namespace UotanStudio.Assets;

/// <summary>
/// The asset bundles this build ships, resolved from the embedded manifest on first use.
/// <para>本次构建随包的资源包，首次使用时由内嵌清单解析。</para>
/// </summary>
/// <remarks>
/// Each bundle is carried by exactly one zstd frame, so the catalog itself never names a frame: the frame identity
/// travels with the bundle as <see cref="AssetBundle.Pack"/>.
/// <para>每个资源包恰好由一个 zstd 帧承载，因此目录本身不点名帧：帧的身份随资源包经
/// <see cref="AssetBundle.Pack"/> 一并给出。</para>
/// </remarks>
public static class AssetCatalog
{
    private static readonly Lazy<IReadOnlyList<AssetBundle>> All = new(CreateAll, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The MiSans variable face decoded into memory at startup.
    /// <para>启动时解码进内存的 MiSans 可变字形。</para>
    /// </summary>
    public static AssetBundle MiSans => BundledManifest.Get(AssetNames.Bundles.MiSansFonts);

    /// <summary>The JetBrains Mono upright and italic variable faces decoded into memory at startup.
    /// <para>启动时解码进内存的 JetBrains Mono 正体与斜体可变字形。</para>
    /// </summary>
    public static AssetBundle JetBrainsMono => BundledManifest.Get(AssetNames.Bundles.JetBrainsMonoFonts);

    /// <summary>Compiled magic(5) rule table read by the format detector.
    /// <para>格式探测使用的编译型 magic(5) 规则表。</para>
    /// </summary>
    public static AssetBundle MagicRules => BundledManifest.Get(AssetNames.Bundles.MagicRules);

    /// <summary>HarmonyOS screen-mirroring device runtime; also carries the optional scrcpy server jar.
    /// <para>鸿蒙投屏设备运行时；同时承载可选的 scrcpy 服务端 jar。</para>
    /// </summary>
    public static AssetBundle Mirroring => BundledManifest.Get(AssetNames.Bundles.Mirroring);

    /// <summary>Every bundle the catalog declares, in declaration order.
    /// <para>清单声明的全部资源包，按声明顺序。</para>
    /// </summary>
    public static IReadOnlyList<AssetBundle> Bundles => All.Value;

    private static IReadOnlyList<AssetBundle> CreateAll() =>
    [
        MiSans,
        JetBrainsMono,
        MagicRules,
        Mirroring,
    ];
}