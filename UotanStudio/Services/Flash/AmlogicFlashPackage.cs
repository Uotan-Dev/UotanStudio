using System.Globalization;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Amlogic;

namespace UotanStudio.Services.Flash;

/// <summary>
/// One payload entry of an AMLogic <c>ampack</c> container as the Amlogic plan list shows it: the identity name the
/// container uses, the type pair, the geometry the reader reported and whether a SHA-1 record covers it.
/// <para>晶晨计划列表展示的一个 AMLogic <c>ampack</c> 负载条目：容器使用的身份名、类型对、读取器报告的几何信息，以及是否有
/// SHA-1 记录覆盖它。</para>
/// </summary>
public sealed class AmlogicFlashPlanEntry
{
    /// <summary>The full entry name in <c>sub.main</c> order.
    /// <para>按 <c>sub.main</c> 顺序构成的完整条目名。</para></summary>
    public required string EntryName { get; init; }

    /// <summary>The sub type — the partition or boot component the entry belongs to.
    /// <para>子类型，即该条目所属的分区或引导组件。</para></summary>
    public required string SubType { get; init; }

    /// <summary>The main type — the payload role the container declares, such as <c>PARTITION</c> or <c>USB</c>.
    /// <para>主类型，即容器声明的负载角色，例如 <c>PARTITION</c> 或 <c>USB</c>。</para></summary>
    public required string MainType { get; init; }

    /// <summary>Byte offset of the payload inside the container.
    /// <para>负载在容器中的字节偏移。</para></summary>
    public long Offset { get; init; }

    /// <summary>Payload size in bytes. <para>负载字节大小。</para></summary>
    public long Size { get; init; }

    /// <summary>Whether a SHA-1 VERIFY record with the same sub type covers this payload entry.
    /// <para>是否存在同子类型的 SHA-1 VERIFY 记录覆盖该负载条目。</para></summary>
    public bool HasVerifyRecord { get; init; }

    /// <summary>Whether the entry reuses another entry's data instead of owning its own bytes.
    /// <para>该条目是否复用其他条目的数据而非拥有自己的字节。</para></summary>
    public bool IsBackup { get; init; }
}

/// <summary>
/// Reads one AMLogic <c>ampack</c> container through the firmware layer's bounded reader and reports the payload entries
/// the Amlogic plan list shows. The page only consumes this type, so no container parsing lives in the view model.
/// <para>经固件层的有界读取器读取一个 AMLogic <c>ampack</c> 容器，并报告晶晨计划列表展示的负载条目。页面只消费本类型，
/// 容器解析不放在视图模型中。</para>
/// </summary>
/// <remarks>
/// Detection and the item table are the firmware reader's alone: the page probes the registered handler to route a
/// container and then states the geometry the reader reports. The SHA-1 VERIFY records the container carries are
/// folded into the payload entry they cover, because a plan list names what is written rather than the digests that
/// verify it.
/// <para>识别与条目表只归固件读取器：页面经已注册处理器探测路由容器，再陈述读取器报告的几何信息。容器携带的 SHA-1
/// VERIFY 记录归并到其所覆盖的负载条目，因为计划列表列出的是被写入的内容，而不是校验它的摘要。</para>
/// </remarks>
public sealed class AmlogicFlashPackage
{
    /// <summary>The format name the registered AMLogic handler reports; the page routes on this name rather than on
    /// file extensions. <para>已注册 AMLogic 处理器报告的格式名；页面按该名称路由而不是按扩展名。</para></summary>
    public const string FormatName = "AMLogic ampack";

    private AmlogicFlashPackage(string sourcePath, AmlogicImageVersion version, uint alignment, uint crc32,
        long containerBytes, IReadOnlyList<AmlogicFlashPlanEntry> entries)
    {
        SourcePath = sourcePath;
        Version = version;
        Alignment = alignment;
        Crc32 = crc32;
        ContainerBytes = containerBytes;
        Entries = entries;
    }

    /// <summary>Full path of the container the plan was read from.
    /// <para>计划所读取容器的完整路径。</para></summary>
    public string SourcePath { get; }

    /// <summary>The header generation the container declares.
    /// <para>容器声明的头部版本。</para></summary>
    public AmlogicImageVersion Version { get; }

    /// <summary>The entry alignment the header declares. <para>头部声明的条目对齐。</para></summary>
    public uint Alignment { get; }

    /// <summary>The CRC-32 the header stores; the page does not recompute it.
    /// <para>头部存储的 CRC-32；页面不重算它。</para></summary>
    public uint Crc32 { get; }

    /// <summary>The container file length in bytes. <para>容器文件的字节长度。</para></summary>
    public long ContainerBytes { get; }

    /// <summary>The payload entries in container order, with every VERIFY record folded into the entry it covers.
    /// <para>按容器顺序排列的负载条目；每条 VERIFY 记录都归并到它所覆盖的条目。</para></summary>
    public IReadOnlyList<AmlogicFlashPlanEntry> Entries { get; }

    /// <summary>The summed payload size of every entry, which is what a total write covers.
    /// <para>全部条目的负载字节总和，即整包写入覆盖的总量。</para></summary>
    public long PayloadBytes
    {
        get
        {
            var total = 0L;
            foreach (var entry in Entries)
            {
                total += entry.Size;
            }

            return total;
        }
    }

    /// <summary>
    /// Reports whether the registered handlers accept the file as an AMLogic <c>ampack</c> container. Detection reads
    /// the handler's own header probe, so a new AMLogic container shape only has to be registered once.
    /// <para>判断已注册处理器是否把该文件接受为 AMLogic <c>ampack</c> 容器。识别使用处理器自身的头部探测，因此新增一种
    /// AMLogic 容器形态只需注册一次。</para>
    /// </summary>
    /// <param name="path">Candidate file. <para>候选文件。</para></param>
    /// <returns><see langword="true"/> when the detected handler is the AMLogic one.
    /// <para>识别出的处理器为 AMLogic 处理器时返回 <see langword="true"/>。</para></returns>
    public static bool IsPackage(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        FirmwareFormatRegistry.RegisterAll();
        return FormatDetector.Detect(path) is { } handler &&
            handler.FormatName.Equals(FormatName, StringComparison.Ordinal);
    }

    /// <summary>Reads the container header and item table and builds the plan the Amlogic section shows.
    /// <para>读取容器头部与条目表，并构建晶晨分类展示的计划。</para></summary>
    /// <param name="path">The <c>ampack</c> container to read. <para>要读取的 <c>ampack</c> 容器。</para></param>
    /// <param name="cancellationToken">Cancels the header and item-table read.
    /// <para>取消头部与条目表的读取。</para></param>
    /// <returns>The plan carrying the payload entries and the header facts the page states.
    /// <para>携带负载条目与页面所述头部事实的计划。</para></returns>
    /// <exception cref="InvalidDataException">The file is not an AMLogic container, or the reader rejected its
    /// geometry; the message is the reader's own diagnostic. <para>文件不是 AMLogic 容器，或读取器拒绝了其几何信息；消息即读取器自身的诊断。</para></exception>
    /// <exception cref="FileNotFoundException">The container does not exist. <para>容器不存在。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public static async Task<AmlogicFlashPackage> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var image = await AmlogicImageReader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        List<AmlogicFlashPlanEntry> entries = [];
        foreach (var item in image.Entries)
        {
            if (item.IsVerify)
            {
                continue;
            }

            entries.Add(new AmlogicFlashPlanEntry
            {
                EntryName = item.Name,
                SubType = item.SubType,
                MainType = item.MainType,
                Offset = item.Offset,
                Size = item.SizeBytes,
                HasVerifyRecord = item.HasVerifyRecord,
                IsBackup = item.IsBackup
            });
        }

        return new AmlogicFlashPackage(Path.GetFullPath(path), image.Version, image.Alignment, image.Crc32,
            image.Length, entries);
    }

    /// <summary>Formats one header fact for the summary line. <para>为摘要行格式化一项头部信息。</para></summary>
    /// <param name="package">The loaded container. <para>已加载的容器。</para></param>
    /// <returns>The header generation as the container declares it.
    /// <para>按容器声明给出的头部版本。</para></returns>
    internal static string DescribeVersion(AmlogicFlashPackage package) =>
        ((uint)package.Version).ToString(CultureInfo.InvariantCulture);
}