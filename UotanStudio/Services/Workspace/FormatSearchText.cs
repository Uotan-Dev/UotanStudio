using UotanStudio.Firmware.Formats.Arsc;
using UotanStudio.Firmware.Formats.AXml;
using UotanStudio.Firmware.Formats.DeviceTree;
using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Smali;
using UotanStudio.Services.Workspace.Documents;

namespace UotanStudio.Services.Workspace;

internal static class FormatSearchText
{
    private const int ArscHeaderLength = 12;

    /// <summary>
    /// Identifies and text-ifies a project file by extension/magic; <c>null</c> when unrecognized.
    /// <para>按扩展名/魔数识别并文本化项目文件；无法识别时为 <c>null</c>。</para>
    /// </summary>
    /// <param name="path">
    /// The project file path.
    /// <para>项目文件路径。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// The token checked before and during parsing.
    /// <para>解析前后均检查的取消令牌。</para>
    /// </param>
    /// <returns>
    /// The searchable text, or <c>null</c> when the file is skipped.
    /// <para>可搜索文本，跳过该文件时为 <c>null</c>。</para>
    /// </returns>
    internal static string? TryRead(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var extension = Path.GetExtension(path);
        byte[] header;
        try
        {
            header = UotanStudio.Core.FormatDetector.ReadHeader(path, ArscHeaderLength);
        }
        catch
        {
            header = [];
        }

        try
        {
            if (DocumentFormatPolicy.IsDtbExtension(extension) || DocumentFormatPolicy.IsDtbMagic(header))
            {
                return ReadDtb(path);
            }

            if (DocumentFormatPolicy.IsArscExtension(extension) || ArscParser.IsArsc(header))
            {
                return ReadArsc(path, cancellationToken);
            }

            if (DocumentFormatPolicy.IsDexExtension(extension) || DocumentFormatPolicy.IsDexMagic(header))
            {
                return ReadDex(path, cancellationToken);
            }

            if (DocumentFormatPolicy.IsJarExtension(extension))
            {
                return ReadContainer(path, cancellationToken);
            }

            if (IsManifestPath(path) || AXmlParser.IsAxml(header))
            {
                return ReadAxml(path, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// Parses DTB bytes into DTS text.
    /// <para>把 DTB 字节解析为 DTS 文本。</para>
    /// </summary>
    /// <param name="path">
    /// The DTB file path.
    /// <para>DTB 文件路径。</para>
    /// </param>
    /// <returns>
    /// The rendered DTS text.
    /// <para>渲染出的 DTS 文本。</para>
    /// </returns>
    private static string ReadDtb(string path) => DtsFormat.Write(DtbFormat.Read(File.ReadAllBytes(path)));

    /// <summary>
    /// Parses ARSC bytes into resource-table search text.
    /// <para>把 ARSC 字节解析为资源表搜索文本。</para>
    /// </summary>
    /// <param name="path">
    /// The ARSC file path.
    /// <para>ARSC 文件路径。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// The token checked around parsing.
    /// <para>解析过程两侧检查的取消令牌。</para>
    /// </param>
    /// <returns>
    /// The serialized resource-table text.
    /// <para>序列化后的资源表文本。</para>
    /// </returns>
    private static string ReadArsc(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var table = ArscParser.Parse(File.ReadAllBytes(path));
        cancellationToken.ThrowIfCancellationRequested();
        return ResourceTableSearchText.Serialize(table);
    }

    /// <summary>
    /// Disassembles plain DEX bytes into Smali text.
    /// <para>把普通 DEX 字节反汇编为 Smali 文本。</para>
    /// </summary>
    /// <param name="path">
    /// The DEX file path.
    /// <para>DEX 文件路径。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// The token checked before disassembly.
    /// <para>反汇编前检查的取消令牌。</para>
    /// </param>
    /// <returns>
    /// The disassembled Smali text.
    /// <para>反汇编得到的 Smali 文本。</para>
    /// </returns>
    private static string ReadDex(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Disassembler.DisassembleAll(DexFile.Load(File.ReadAllBytes(path)));
    }

    /// <summary>
    /// Merges and disassembles every classes*.dex entry of a JAR/APK container into Smali text.
    /// <para>把 JAR/APK 容器的全部 classes*.dex 条目合并反汇编为 Smali 文本。</para>
    /// </summary>
    /// <param name="path">
    /// The container file path.
    /// <para>容器文件路径。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// The token checked before merging.
    /// <para>合并前检查的取消令牌。</para>
    /// </param>
    /// <returns>
    /// The merged Smali text.
    /// <para>合并后的 Smali 文本。</para>
    /// </returns>
    private static string ReadContainer(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return DexContainerSearchText.BuildMergedSource(path);
    }

    /// <summary>
    /// Parses AXML bytes into XML text.
    /// <para>把 AXML 字节解析为 XML 文本。</para>
    /// </summary>
    /// <param name="path">
    /// The AXML file path.
    /// <para>AXML 文件路径。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// The token checked around parsing.
    /// <para>解析过程两侧检查的取消令牌。</para>
    /// </param>
    /// <returns>
    /// The rendered XML text.
    /// <para>渲染出的 XML 文本。</para>
    /// </returns>
    private static string ReadAxml(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = AXmlParser.Parse(File.ReadAllBytes(path));
        cancellationToken.ThrowIfCancellationRequested();
        return document.ToXml();
    }

    /// <summary>
    /// Whether the file name is AndroidManifest.xml (case-insensitive).
    /// <para>判断文件名是否为 AndroidManifest.xml（大小写不敏感）。</para>
    /// </summary>
    /// <param name="path">
    /// The project file path.
    /// <para>项目文件路径。</para>
    /// </param>
    /// <returns>
    /// True when the file name matches.
    /// <para>文件名匹配时为真。</para>
    /// </returns>
    private static bool IsManifestPath(string path) =>
        Path.GetFileName(path).Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase);
}