using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace UotanStudio.Firmware.Formats.PartitionTable;

/// <summary>One partition entry reported by an XML DA partition-table document.
/// <para>XML 下载代理分区表文档上报的一条分区条目。</para></summary>
/// <param name="Name">The exact partition name. <para>精确的分区名称。</para></param>
/// <param name="Start">The start byte offset in the selected region. <para>所选区域内的起始字节偏移。</para></param>
/// <param name="Size">The partition byte length. <para>分区字节长度。</para></param>
public sealed record MtkXmlPartitionEntry(string Name, long Start, long Size)
{
    /// <summary>Gets the exclusive end offset of this partition.
    /// <para>获取该分区的独占结束偏移。</para></summary>
    public long End => checked(Start + Size);
}

/// <summary>
/// Parses the <c>&lt;pt&gt;</c> partition-table document returned by <c>CMD:READ-PARTITION-TABLE</c> in the
/// MediaTek XML download agent protocol.
/// <para>解析联发科 XML 下载代理协议中 <c>CMD:READ-PARTITION-TABLE</c> 返回的 <c>&lt;pt&gt;</c> 分区表文档。</para>
/// </summary>
/// <remarks>
/// Each <c>&lt;pt&gt;</c> element carries <c>&lt;name&gt;</c>, <c>&lt;start&gt;</c> and <c>&lt;size&gt;</c>
/// children; start and size are hexadecimal (<c>0x</c> prefix) or decimal unsigned integers. DTD processing is
/// prohibited, the document length is bounded, names must be unique and printable, and ranges must be positive,
/// non-overlapping and inside <c>regionCapacityBytes</c> when that capacity is supplied. No repair
/// or guessing occurs on malformed input.
/// <para>每个 <c>&lt;pt&gt;</c> 元素包含 <c>&lt;name&gt;</c>、<c>&lt;start&gt;</c> 与 <c>&lt;size&gt;</c> 子元素；
/// 起始与长度均为十六进制（<c>0x</c> 前缀）或无符号十进制整数。禁止 DTD 处理，文档长度有界，名称必须唯一且可打印，
/// 区间必须为正、互不重叠，且在提供 <c>regionCapacityBytes</c> 时不得越界。输入畸形时不修复、不猜测。</para>
/// </remarks>
public static class MtkXmlPartitionTable
{
    /// <summary>The largest XML document accepted for parsing.
    /// <para>接受解析的最大 XML 文档长度。</para></summary>
    public const int MaximumDocumentBytes = 256 * 1024;

    /// <summary>The largest number of <c>&lt;pt&gt;</c> entries accepted.
    /// <para>接受的最大 <c>&lt;pt&gt;</c> 条目数。</para></summary>
    public const int MaximumEntryCount = 4096;

    /// <summary>Parses a partition-table document without a region capacity bound.
    /// <para>在不受区域容量约束的情况下解析分区表文档。</para></summary>
    /// <param name="xml">The XML document text. <para>XML 文档文本。</para></param>
    /// <param name="table">The validated entries, or <see langword="null"/> on rejection.
    /// <para>通过校验的条目列表；拒绝时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when at least one valid entry was parsed.
    /// <para>解析出至少一个有效条目时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(string xml, out IReadOnlyList<MtkXmlPartitionEntry>? table) =>
        TryParse(xml, long.MaxValue, out table);

    /// <summary>Parses a partition-table document and validates every entry against <paramref name="regionCapacityBytes"/>.
    /// <para>解析分区表文档，并按 <paramref name="regionCapacityBytes"/> 校验每条分区区间。</para></summary>
    /// <param name="xml">The XML document text. <para>XML 文档文本。</para></param>
    /// <param name="regionCapacityBytes">The positive capacity of the physical region the offsets refer to.
    /// <para>偏移所指向物理区域的正数容量。</para></param>
    /// <param name="table">The validated entries, or <see langword="null"/> on rejection.
    /// <para>通过校验的条目列表；拒绝时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when at least one valid entry was parsed.
    /// <para>解析出至少一个有效条目时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(string xml, long regionCapacityBytes, out IReadOnlyList<MtkXmlPartitionEntry>? table)
    {
        table = null;
        if (string.IsNullOrWhiteSpace(xml) || regionCapacityBytes <= 0
            || xml.Length > MaximumDocumentBytes)
        {
            return false;
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024,
                MaxCharactersInDocument = MaximumDocumentBytes,
                CheckCharacters = true,
                ConformanceLevel = ConformanceLevel.Document
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return false;
        }

        var root = document.Root;
        if (root is null)
        {
            return false;
        }

        IReadOnlyList<XElement> nodes = root.Name.LocalName == "pt"
            ? new[] { root }
            : root.Elements().Where(static element => element.Name.LocalName == "pt").ToArray();
        if (nodes.Count is 0 or > MaximumEntryCount)
        {
            return false;
        }

        var entries = new List<MtkXmlPartitionEntry>(nodes.Count);
        foreach (var node in nodes)
        {
            if (node.Elements().Any(static element => element.Name.LocalName != "name"
                    && element.Name.LocalName != "start" && element.Name.LocalName != "size")
                || !TryChildText(node, "name", out var name)
                || !TryChildText(node, "start", out var startText)
                || !TryChildText(node, "size", out var sizeText)
                || !TryUnsigned(startText, out var start)
                || !TryUnsigned(sizeText, out var size)
                || start > long.MaxValue || size > long.MaxValue)
            {
                return false;
            }

            name = name.Trim();
            if (name.Length is 0 or > 64 || string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
            {
                return false;
            }

            var offset = (long)start;
            var length = (long)size;
            if (length == 0 || length > regionCapacityBytes - offset)
            {
                return false;
            }

            var end = checked(offset + length);
            foreach (var existing in entries)
            {
                if (string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
                    || offset < existing.End && existing.Start < end)
                {
                    return false;
                }
            }

            entries.Add(new MtkXmlPartitionEntry(name, offset, length));
        }

        table = entries.AsReadOnly();
        return true;
    }

    private static bool TryChildText(XElement node, string localName, out string value)
    {
        value = string.Empty;
        var matches = node.Elements().Where(element => element.Name.LocalName == localName).ToArray();
        if (matches.Length != 1 || matches[0].HasElements)
        {
            return false;
        }

        value = matches[0].Value;
        return true;
    }

    private static bool TryUnsigned(string text, out ulong value)
    {
        var trimmed = text.Trim();
        var hex = trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return ulong.TryParse(hex ? trimmed.AsSpan(2) : trimmed,
            hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture, out value);
    }
}