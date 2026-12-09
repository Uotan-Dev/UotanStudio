namespace UotanStudio.Assets;

/// <summary>
/// Stable keys of the shipped bundles and of individual files inside them.
/// <para>随包资源包及其内部文件的稳定键。</para>
/// </summary>
public static class AssetNames
{
    /// <summary>Bundle keys, which are also directory paths below the asset root.
    /// <para>资源包键，同时是资源根下的目录路径。</para>
    /// </summary>
    public static class Bundles
    {
        /// <summary>The MiSans variable face the interface is set in.
        /// <para>界面使用的 MiSans 可变字形。</para>
        /// </summary>
        public const string MiSansFonts = "fonts/misans";

        /// <summary>The JetBrains Mono variable faces used for code, hex, log and terminal views.
        /// <para>用于代码、十六进制、日志与终端视图的 JetBrains Mono 可变字形。</para>
        /// </summary>
        public const string JetBrainsMonoFonts = "fonts/jetbrains-mono";

        /// <summary>Compiled magic(5) rule table. <para>编译型 magic(5) 规则表。</para></summary>
        public const string MagicRules = "firmware/magic";

        /// <summary>HarmonyOS screen-mirroring device runtime and the scrcpy server jar.
        /// <para>鸿蒙投屏设备运行时与 scrcpy 服务端 jar。</para>
        /// </summary>
        public const string Mirroring = "mirroring";
    }

    /// <summary>File names inside the font bundles.
    /// <para>字体资源包内的文件名。</para>
    /// </summary>
    public static class Fonts
    {
        /// <summary>
        /// The MiSans variable face. Its single <c>wght</c> axis spans every weight the UI needs.
        /// <para>MiSans 可变字形。其唯一的 <c>wght</c> 轴覆盖界面需要的全部字重。</para>
        /// </summary>
        public const string Variable = "MiSansVF.ttf";

        /// <summary>
        /// The upright JetBrains Mono variable face used for code, hex, log and terminal views.
        /// <para>用于代码、十六进制、日志与终端视图的 JetBrains Mono 正体可变字形。</para>
        /// </summary>
        public const string Monospace = "JetBrainsMonoVF.ttf";

        /// <summary>
        /// The italic JetBrains Mono variable face used for italic syntax tokens in editors.
        /// <para>用于编辑器中斜体语法词元的 JetBrains Mono 斜体可变字形。</para>
        /// </summary>
        public const string MonospaceItalic = "JetBrainsMonoItalicVF.ttf";
    }

    /// <summary>File names inside <see cref="Bundles.MagicRules"/>.
    /// <para><see cref="Bundles.MagicRules"/> 内的文件名。</para>
    /// </summary>
    public static class Magic
    {
        /// <summary>Serialized rule table. <para>序列化规则表。</para></summary>
        public const string Rules = "CompiledMagicData";
    }

    /// <summary>File names inside <see cref="Bundles.Mirroring"/>.
    /// <para><see cref="Bundles.Mirroring"/> 内的文件名。</para>
    /// </summary>
    public static class Mirroring
    {
        /// <summary>Server jar pushed to the device. <para>推送到设备的服务端 jar。</para></summary>
        public const string ServerJar = "scrcpy-server.jar";
    }
}