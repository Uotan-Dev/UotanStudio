using Avalonia.Media;

namespace UotanStudio.Fonts;

/// <summary>
/// Identifiers of the interface and monospace font faces that ship in the <c>fonts</c> asset bundle. The whole UI
/// resolves its text through the composite <see cref="DefaultReference"/> chain: JetBrains Mono supplies Latin and
/// English glyphs and MiSans supplies the Chinese and other CJK fallback, so the Linux build linking a graphics backend without
/// fontconfig never depends on system fonts.
/// <para>随包 <c>fonts</c> 资源包中界面字体与等宽字体字形的标识。整个界面经复合字族链 <see cref="DefaultReference"/>
/// 解析文本：JetBrains Mono 提供拉丁字母与英文字形，MiSans 提供中文及其他 CJK 回退字形，因此 Linux 构建链接不带
/// fontconfig 的图形后端时也不依赖系统字体。</para>
/// </summary>
public static class BundledFont
{
    /// <summary>
    /// The family name the bundled variable face declares in its own <c>name</c> table. It is used verbatim so
    /// family resolution never depends on a registered alias.
    /// <para>随包可变字形在其 <c>name</c> 表中声明的字族名。这里原样使用，使字族解析不依赖任何注册别名。</para>
    /// </summary>
    public const string FamilyName = "MiSans VF";

    /// <summary>The <c>fonts:</c> key that <see cref="ZstdEmbeddedFontCollection"/> registers.<para><see cref="ZstdEmbeddedFontCollection"/> 注册的 <c>fonts:</c> 键。</para></summary>
    public const string CollectionKey = "fonts:UotanStudio/MiSansVF";

    /// <summary>
    /// The full MiSans family reference, used as the CJK fallback component of the composite default chain.
    /// <para>完整的 MiSans 字族引用，作为复合默认字族链的 CJK 回退组成项。</para>
    /// </summary>
    public const string Reference = CollectionKey + "#" + FamilyName;

    /// <summary>
    /// The lightest coordinate of the bundled variable face's <c>wght</c> axis; requests below it clamp here.
    /// <para>随包可变字形 <c>wght</c> 轴的最轻坐标；更轻的请求会被夹取到该值。</para>
    /// </summary>
    public const int MinimumWeight = 150;

    /// <summary>
    /// The heaviest coordinate of the bundled variable face's <c>wght</c> axis; requests above it clamp here.
    /// <para>随包可变字形 <c>wght</c> 轴的最重坐标；更重的请求会被夹取到该值。</para>
    /// </summary>
    public const int MaximumWeight = 700;

    /// <summary>
    /// The family name the bundled monospace font variable faces declare in their <c>name</c> tables.
    /// <para>随包等宽字体可变字形在其 <c>name</c> 表中声明的字族名。</para>
    /// </summary>
    public const string MonospaceFamilyName = "JetBrains Mono";

    /// <summary>
    /// The <c>fonts:</c> key that <see cref="ZstdEmbeddedFontCollection"/> registers for the bundled monospace faces.
    /// <para><see cref="ZstdEmbeddedFontCollection"/> 为随包等宽字形注册的 <c>fonts:</c> 键。</para>
    /// </summary>
    public const string MonospaceCollectionKey = "fonts:UotanStudio/JetBrainsMonoVF";

    /// <summary>
    /// The full JetBrains Mono family reference, used as the primary Latin component of the composite default chain.
    /// <para>完整的 JetBrains Mono 字族引用，作为复合默认字族链的主要拉丁字母组成项。</para>
    /// </summary>
    public const string MonospaceReference = MonospaceCollectionKey + "#" + MonospaceFamilyName;

    /// <summary>
    /// The composite family reference used by every interface context: JetBrains Mono supplies Latin and English
    /// glyphs, while MiSans is the fallback that supplies Chinese and other CJK glyphs. Both components resolve through
    /// the bundled <c>fonts:</c> collections, so a character missing from JetBrains Mono never reaches system fonts.
    /// <para>所有界面上下文使用的复合字族引用：JetBrains Mono 提供拉丁字母与英文字形，MiSans 作为回退提供中文及其他
    /// CJK 字形。两个组成项都经随包 <c>fonts:</c> 字体集合解析，因此 JetBrains Mono 缺失的字符不会落到系统字体。</para>
    /// </summary>
    public const string DefaultReference = MonospaceReference + ", " + Reference;

    /// <summary>
    /// The lightest coordinate of the bundled monospace font variable face's <c>wght</c> axis; requests below it clamp here.
    /// <para>随包等宽字体可变字形 <c>wght</c> 轴的最轻坐标；更轻的请求会被夹取到该值。</para>
    /// </summary>
    public const int MonospaceMinimumWeight = 100;

    /// <summary>
    /// The heaviest coordinate of the bundled monospace font variable face's <c>wght</c> axis; requests above it clamp here.
    /// <para>随包等宽字体可变字形 <c>wght</c> 轴的最重坐标；更重的请求会被夹取到该值。</para>
    /// </summary>
    public const int MonospaceMaximumWeight = 800;

    /// <summary>
    /// Shared <see cref="FontFamily"/> instance for the composite default chain.
    /// <para>复合默认字族链的共享 <see cref="FontFamily"/> 实例。</para>
    /// </summary>
    /// <value>The <c>fonts:UotanStudio/JetBrainsMonoVF#JetBrains Mono, fonts:UotanStudio/MiSansVF#MiSans VF</c> family.
    /// <para><c>fonts:UotanStudio/JetBrainsMonoVF#JetBrains Mono, fonts:UotanStudio/MiSansVF#MiSans VF</c> 字族。</para></value>
    public static FontFamily DefaultFontFamily { get; } = new(DefaultReference);

    /// <summary>
    /// Shared <see cref="FontFamily"/> instance for the bundled monospace chain: JetBrains Mono supplies Latin glyphs
    /// and MiSans is the fallback for CJK glyphs missing from it.
    /// <para>随包等宽字体链的共享 <see cref="FontFamily"/> 实例：JetBrains Mono 提供拉丁字形，MiSans 回退缺失的 CJK 字形。</para>
    /// </summary>
    public static FontFamily MonospaceFontFamily { get; } = DefaultFontFamily;
}