using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Formats.Amlogic;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.HarmonyUpdateBin;
using UotanStudio.Firmware.Formats.Lp;

namespace UotanStudio.Firmware.Application.Containers;

/// <summary>
/// Container structure analyzer: recognizes super / payload.bin / ZIP / HarmonyOS update.bin and, for every other
/// vendor or archive package registered in <see cref="FormatDetector"/>, enumerates the selectable inner entries
/// from the handler's own metadata. All bounded read-only parsing (metadata/manifest level), no data extraction,
/// AOT-safe (no reflection).
/// <para>容器结构分析器：识别 super / payload.bin / ZIP / HarmonyOS update.bin，并对
/// <see cref="FormatDetector"/> 中注册的其它厂商或归档包，从处理器自身的元数据枚举可勾选内部条目。
/// 全部为有界只读解析（元数据/清单级别），不提取数据，AOT 安全（无反射）。</para>
/// </summary>
public static class ContainerStructureAnalyzer
{
    private static readonly string[] ZipImageExtensions =
    [
        ".img", ".raw", ".ext4", ".erofs", ".f2fs", ".simg", ".sparse"
    ];

    /// <summary>
    /// Extensions of vendor bundle packages a ZIP may carry as one member, so the new-project list can show and
    /// extract an inner whole-firmware package instead of only image members.
    /// <para>ZIP 成员可能携带的厂商 bundle 包扩展名，使新建项目列表能列出并提取内部整包，
    /// 而不只是镜像成员。</para>
    /// </summary>
    private static readonly HashSet<string> VendorBundleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ofp", "ops", "ozip", "ftf", "sin", "pac", "nb0", "ntpi", "ruu", "mpk", "cpb", "dz", "kdz",
        "rkfw", "rkaf", "app", "aml", "ampack", "insert"
    };

    /// <summary>Standard payload entry name inside a ZIP. <para>ZIP 内 payload 条目的标准名称。</para></summary>
    private const string PayloadMarker = "payload.bin";

    /// <summary>
    /// Upper bound on the entries listed from one vendor container; a package declaring more keeps its leading
    /// entries and reports <see cref="ContainerStructure.IsTruncated"/>, so an untrusted header cannot make the
    /// list unbounded and the package stays analyzable.
    /// <para>单个厂商容器最多列出的条目数；声明更多的包保留前若干条并通过
    /// <see cref="ContainerStructure.IsTruncated"/> 上报，使不可信头部无法让列表无界膨胀，同时整包仍可分析。</para>
    /// </summary>
    private const int MaximumVendorEntries = 10000;

    /// <summary>
    /// Detects the container kind by magic and enumerates inner entries; failures (IO/format) return
    /// <see cref="ContainerStructure.Empty"/>.
    /// <para>按魔数识别容器类型并枚举内部条目；失败（IO/格式错误）返回 <see cref="ContainerStructure.Empty"/>。</para>
    /// </summary>
    /// <param name="filePath">The container file path. <para>容器文件路径。</para></param>
    /// <returns>The structure analysis result. <para>结构分析结果。</para></returns>
    public static ContainerStructure Analyze(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ContainerStructure.Empty;
        }

        try
        {
            var header = FormatDetector.ReadHeader(filePath, 4100);
            if (header.Length >= 4 && FormatDetector.HasMagic(header, 0, "CrAU"))
            {
                return AnalyzePayload(filePath);
            }

            if (new global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinFormatHandler().CanHandle(filePath))
            {
                return AnalyzeUpdateBin(filePath);
            }

            if (new LpFormatHandler().CanHandle(filePath))
            {
                return AnalyzeSuper(filePath);
            }

            if (header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B)
            {
                return AnalyzeZip(filePath);
            }

            return AnalyzeVendor(filePath);
        }
        catch (Exception)
        {
            return ContainerStructure.Empty;
        }
    }

    /// <summary>
    /// Analyzes a payload (ZIP-wrapped included): lists manifest partition names and target sizes.
    /// <para>分析 payload（含 ZIP 包裹）：列出 manifest 中的分区名与目标大小。</para>
    /// </summary>
    private static ContainerStructure AnalyzePayload(string filePath)
    {
        var info = global::UotanStudio.Firmware.Formats.Payload.PayloadParser.GetPartitionInfo(filePath);
        var entries = info.Select(p => new ContainerEntry(p.Name, "payload", (long)p.SizeBytes, FromPayload: true))
            .ToList();
        return new ContainerStructure(ContainerKind.Payload, entries);
    }

    /// <summary>
    /// Analyzes a HarmonyOS <c>update.bin</c> package: lists its component names, sizes and output extensions.
    /// <para>分析 HarmonyOS <c>update.bin</c> 包：列出组件名、大小与输出扩展名。</para>
    /// </summary>
    private static ContainerStructure AnalyzeUpdateBin(string filePath)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.SequentialScan);
        var package = global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinReader.Read(stream, stream.Length);
        var entries = new List<ContainerEntry>(package.Components.Count);
        foreach (var component in package.Components)
        {
            var extension = Path.GetExtension(component.OutputName);
            entries.Add(new ContainerEntry(component.Name,
                extension.Length > 1 ? extension[1..] : "update.bin", component.Size, FromPayload: false));
        }

        return new ContainerStructure(ContainerKind.UpdateBin, entries);
    }

    /// <summary>
    /// Analyzes a super image: reads slot-0 LP metadata and sizes each logical partition by extents.
    /// <para>分析 super 镜像：读取槽 0 LP 元数据，按 extent 计算每个逻辑分区大小。</para>
    /// </summary>
    private static ContainerStructure AnalyzeSuper(string filePath)
    {
        var metadata = MetadataReader.ReadFromImageFile(filePath);
        var sectorSize = (long)MetadataFormat.LP_SECTOR_SIZE;
        var entries = new List<ContainerEntry>(metadata.Partitions.Count);
        foreach (var partition in metadata.Partitions)
        {
            ulong sectors = 0;
            for (var i = 0; i < partition.NumExtents; i++)
            {
                sectors += metadata.Extents[(int)partition.FirstExtentIndex + i].NumSectors;
            }

            entries.Add(new ContainerEntry(partition.NameString, "super", checked((long)sectors * sectorSize), FromPayload: false));
        }

        return new ContainerStructure(ContainerKind.Super, entries);
    }

    /// <summary>
    /// Analyzes a ZIP: when a payload.bin exists, appends payload partitions after the ZIP image entries;
    /// vendor bundle members are listed as extractable inner packages. A ZIP that carries no image member,
    /// no payload and no update.bin is first offered to the handler that claims the file's own extension, so a
    /// named vendor package such as <c>.ftf</c> is resolved through its own handler instead of being reported as
    /// an empty archive, while a plain <c>.zip</c> stays a ZIP even though some handler accepts it by content.
    /// <para>分析 ZIP：内含 payload.bin 时在 ZIP 镜像条目之外追加 payload 分区；厂商 bundle 成员作为可提取的
    /// 内部整包列出。既无镜像成员、无 payload、也无 update.bin 的 ZIP 先交给厂商分析器，使 Sony FTF 或 ZIP
    /// 包裹的厂商包经自身处理器解析，而不是被报告为空归档。</para>
    /// </summary>
    private static ContainerStructure AnalyzeZip(string filePath)
    {
        using var archive = ZipContainer.OpenRead(filePath);
        var entries = new List<ContainerEntry>();
        var nestedBundles = new List<ContainerEntry>();
        var hasCoreEntry = false;
        var hasPayload = false;
        string? payloadMemberPath = null;
        System.IO.Compression.ZipArchiveEntry? updateBinEntry = null;
        var isTruncated = false;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            if (string.Equals(entry.Name, PayloadMarker, StringComparison.OrdinalIgnoreCase))
            {
                hasPayload = true;
                if (payloadMemberPath is null || entry.FullName == PayloadMarker) payloadMemberPath = entry.FullName;
                continue;
            }

            if (string.Equals(entry.Name, "update.bin", StringComparison.OrdinalIgnoreCase))
            {
                if (updateBinEntry is not null)
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("The ZIP contains multiple update.bin entries."), FirmwareErrorCodes.UnsupportedFormat);
                }
                updateBinEntry = entry;
                hasCoreEntry = true;
                entries.Add(new ContainerEntry(entry.FullName, "update.bin", (long)entry.Length, FromPayload: false)
                {
                    InnerFormat = "HarmonyOS update.bin"
                });
                continue;
            }

            var extension = Path.GetExtension(entry.FullName);
            if (ZipImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                hasCoreEntry = true;
                entries.Add(new ContainerEntry(entry.FullName, extension.TrimStart('.'), (long)entry.Length, FromPayload: false)
                {
                    InnerFormat = ProbeZipEntry(entry)
                });
                continue;
            }

            if (IsGptDiskImageMember(entry, extension))
            {
                hasCoreEntry = true;
                entries.Add(new ContainerEntry(entry.FullName, extension.TrimStart('.'), (long)entry.Length, FromPayload: false)
                {
                    InnerFormat = "gpt"
                });
                continue;
            }

            if (IsVendorBundleMember(extension))
            {
                if (nestedBundles.Count >= MaximumVendorEntries)
                {
                    isTruncated = true;
                    continue;
                }

                nestedBundles.Add(new ContainerEntry(entry.FullName, extension[1..].ToLowerInvariant(),
                    (long)entry.Length, FromPayload: false)
                {
                    InnerFormat = "bundle"
                });
            }
        }

        if (!hasPayload && !hasCoreEntry)
        {
            var vendor = ResolveVendorByName(filePath);
            if (vendor.Kind != ContainerKind.None)
            {
                return vendor;
            }
        }

        entries.AddRange(nestedBundles);

        if (hasPayload)
        {
            var info = global::UotanStudio.Firmware.Formats.Payload.PayloadParser.GetPartitionInfo(filePath);
            entries.AddRange(info.Select(p => new ContainerEntry(p.Name, "payload", (long)p.SizeBytes, FromPayload: true)
            { PayloadMemberPath = payloadMemberPath }));
        }

        if (updateBinEntry is not null)
        {
            using var updateStream = new ForwardSeekableStream(updateBinEntry.Open(), updateBinEntry.Length);
            var package = HarmonyUpdateBinReader.Read(updateStream, updateBinEntry.Length);
            entries.AddRange(package.Components.Select(component => new ContainerEntry(
                $"{updateBinEntry.FullName}/{component.OutputName}",
                Path.GetExtension(component.OutputName).TrimStart('.') is { Length: > 0 } extension ? extension : "update.bin",
                component.Size,
                FromPayload: false)
            {
                InnerFormat = component.ComponentType == 1 ? "zip" : null
            }));
        }

        return new ContainerStructure(ContainerKind.Zip, entries) { IsTruncated = isTruncated };
    }

    /// <summary>
    /// Reports whether a ZIP member extension names a vendor bundle package that can be listed and extracted on
    /// its own, as opposed to an ordinary image member.
    /// <para>判断 ZIP 成员的扩展名是否指向可独立列出与提取的厂商 bundle 包，而非普通镜像成员。</para>
    /// </summary>
    /// <param name="extension">The member extension including its leading dot. <para>含前导点的成员扩展名。</para></param>
    /// <returns><see langword="true"/> when the dot-less extension is a known vendor bundle extension.
    /// <para>不带点的扩展名为已知厂商 bundle 扩展名时为 <see langword="true"/>。</para></returns>
    private static bool IsVendorBundleMember(string extension)
        => extension.Length > 1 && VendorBundleExtensions.Contains(extension[1..]);

    /// <summary>
    /// Reports whether a ZIP member with a <c>.bin</c> extension is a real GPT whole-disk image, so the new-project
    /// list can offer the disk image inside an archive such as a recovery package. The check is deliberately strict:
    /// only the explicit <c>.bin</c> extension is probed, and only a bounded prefix whose primary header passes the
    /// <see cref="GptReader"/> rules, whose partition entry array matches its CRC and which declares at least one
    /// valid existing partition is accepted; any other archive member stays unlisted.
    /// <para>判断扩展名为 <c>.bin</c> 的 ZIP 成员是否为真实 GPT 整盘镜像，使新建项目列表可以列出恢复包等归档中的
    /// 整盘镜像。检查刻意保守：只探测显式的 <c>.bin</c> 扩展名，且只接受有界前缀中主头部通过 <see cref="GptReader"/>
    /// 规则、分区条目数组与 CRC 相符并声明至少一个有效现存分区的成员；其它归档成员保持不列出。</para>
    /// </summary>
    /// <param name="entry">ZIP member to probe. <para>待探测的 ZIP 成员。</para></param>
    /// <param name="extension">Member extension including the leading dot. <para>含前导点的成员扩展名。</para></param>
    /// <returns><see langword="true"/> only for a validated GPT disk image member.
    /// <para>仅对通过校验的 GPT 整盘镜像成员为 <see langword="true"/>。</para></returns>
    private static bool IsGptDiskImageMember(System.IO.Compression.ZipArchiveEntry entry, string extension)
    {
        if (entry.Length <= 0 || !string.Equals(extension, ".bin", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var stream = entry.Open();
            var buffer = new byte[(int)Math.Min(GptHeaderProbe.MaximumProbeLength, entry.Length)];
            var read = 0;
            while (read < buffer.Length)
            {
                var count = stream.Read(buffer, read, buffer.Length - read);
                if (count <= 0)
                {
                    break;
                }

                read += count;
            }

            return GptHeaderProbe.TryIdentify(buffer.AsSpan(0, read), entry.Length, out _);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or ObjectDisposedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Probes one ZIP member's leading bytes so the list can show the real image type instead of only the
    /// file extension; a member that cannot be read yields <see langword="null"/> and never fails the listing.
    /// <para>探测单个 ZIP 成员的起始字节，使列表能显示真实镜像类型而不只是扩展名；
    /// 成员无法读取时返回 <see langword="null"/>，绝不让整个列表失败。</para>
    /// </summary>
    /// <param name="entry">The ZIP entry to probe. <para>待探测的 ZIP 条目。</para></param>
    /// <returns>The probed type label, or <see langword="null"/>. <para>探测到的类型标签；可能为 <see langword="null"/>。</para></returns>
    private static string? ProbeZipEntry(System.IO.Compression.ZipArchiveEntry entry)
    {
        if (entry.Length <= 0)
        {
            return null;
        }

        return ContainerEntryFormatProbe.Identify(() => entry.Open(), entry.FullName);
    }

    /// <summary>
    /// Analyzes any other registered vendor or archive package through its format handler: the handler's own
    /// metadata supplies the entry names, and any size it reports is kept for the capacity estimate.
    /// <para>经格式处理器分析其它已注册的厂商或归档包：条目名来自处理器自身的元数据，
    /// 它上报的大小会被保留用于容量估算。</para>
    /// </summary>
    /// <param name="filePath">The package path. <para>包路径。</para></param>
    /// <returns>A <see cref="ContainerKind.Vendor"/> structure, or an empty structure when no handler claims the file.
    /// <para><see cref="ContainerKind.Vendor"/> 结构；没有处理器接受该文件时为空结构。</para></returns>
    private static ContainerStructure AnalyzeVendor(string filePath)
    {
        var handler = FormatDetector.Detect(filePath);
        return handler is null ? ContainerStructure.Empty : AnalyzeVendor(handler, filePath);
    }

    /// <summary>
    /// Analyzes a package through an already-selected handler, dispatching the archive and AMLogic families to
    /// their dedicated listing paths.
    /// <para>通过已选定的处理器分析包，把归档与 AMLogic 家族分派到各自的列举路径。</para>
    /// </summary>
    /// <param name="handler">Handler that accepted the file. <para>接受该文件的处理器。</para></param>
    /// <param name="filePath">The package path. <para>包路径。</para></param>
    /// <returns>The vendor structure, or an empty structure when the handler listed nothing.
    /// <para>厂商结构；处理器未列出任何条目时为空结构。</para></returns>
    private static ContainerStructure AnalyzeVendor(IReadonlyFormatHandler handler, string filePath)
    {
        if (handler is UotanStudio.Firmware.Formats.Cpio.CpioFormatHandler archiveHandler)
        {
            return AnalyzeArchive(filePath, archiveHandler);
        }

        if (handler is AmlogicFormatHandler)
        {
            return AnalyzeAmlogic(filePath);
        }

        var listing = ReadVendorEntries(handler, filePath);
        if (listing.Entries.Count == 0)
        {
            return ContainerStructure.Empty;
        }

        var label = ResolveVendorLabel(filePath, handler);
        return new ContainerStructure(ContainerKind.Vendor, listing.Entries)
        {
            VendorLabel = label,
            IsTruncated = listing.IsTruncated
        };
    }

    /// <summary>
    /// Resolves a ZIP-backing file through the registered handler that claims its own extension, so a named
    /// vendor package such as <c>.ftf</c> is analyzed by the Sony FTF handler while an outer ZIP that a handler
    /// merely accepts by content (for example HTC RUU, which accepts every plain ZIP) stays a ZIP archive.
    /// <para>通过声明了文件自身扩展名的已注册处理器解析 ZIP 承载的文件，使 <c>.ftf</c> 之类具名厂商包由
    /// Sony FTF 处理器分析，而仅被某处理器按内容接受的外层 ZIP（例如 HTC RUU 会接受任意普通 ZIP）仍保持为 ZIP 归档。</para>
    /// </summary>
    /// <param name="filePath">The outer container path. <para>外层容器路径。</para></param>
    /// <returns>The vendor structure, or an empty structure when no handler claims the name.
    /// <para>厂商结构；没有处理器声明该文件名时为空结构。</para></returns>
    private static ContainerStructure ResolveVendorByName(string filePath)
    {
        var handler = FormatDetector.Detect(filePath);
        if (handler is null)
        {
            return ContainerStructure.Empty;
        }

        var extension = Path.GetExtension(filePath).TrimStart('.');
        if (string.IsNullOrEmpty(extension)
            || !handler.FileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return ContainerStructure.Empty;
        }

        return AnalyzeVendor(handler, filePath);
    }

    /// <summary>
    /// Analyzes a CPIO/TAR archive (including compressed variants): one bounded pass lists every member, its
    /// size and a probed content type, so the new-project list can show what each inner file actually is.
    /// <para>分析 CPIO/TAR 归档（含压缩变体）：单次有界遍历列出每个成员、其大小与探测到的内容类型，
    /// 使新建项目列表能显示每个内部文件的实际类型。</para>
    /// </summary>
    /// <param name="filePath">The archive path. <para>归档路径。</para></param>
    /// <param name="handler">The archive handler that accepted the file. <para>接受该文件的归档处理器。</para></param>
    /// <returns>A <see cref="ContainerKind.Vendor"/> structure, or an empty structure when nothing was listed.
    /// <para><see cref="ContainerKind.Vendor"/> 结构；未列出任何条目时为空结构。</para></returns>
    private static ContainerStructure AnalyzeArchive(string filePath, UotanStudio.Firmware.Formats.Cpio.CpioFormatHandler handler)
    {
        var metadata = handler.ReadMetadataAsync(filePath).GetAwaiter().GetResult();
        if (!metadata.Success || metadata.Entries.Count == 0)
        {
            return ContainerStructure.Empty;
        }

        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in metadata.Components)
        {
            if (!string.IsNullOrWhiteSpace(component.Name))
            {
                sizes[component.Name] = component.SizeBytes;
            }
        }

        var entries = new List<ContainerEntry>(metadata.Entries.Count);
        var isTruncated = false;
        foreach (var name in metadata.Entries)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (entries.Count >= MaximumVendorEntries)
            {
                isTruncated = true;
                break;
            }

            var size = sizes.TryGetValue(name, out var reported) ? reported : 0;
            var extension = Path.GetExtension(Path.GetFileName(name.Replace('\\', '/')));
            entries.Add(new ContainerEntry(name,
                extension.Length > 1 ? extension[1..].ToLowerInvariant() : "archive", size, FromPayload: false));
        }

        if (entries.Count == 0)
        {
            return ContainerStructure.Empty;
        }

        var probed = ProbeArchiveEntries(handler, filePath, metadata.Entries);
        entries = [.. entries.Select(entry => probed.TryGetValue(entry.Name, out var inner)
            ? entry with { InnerFormat = inner }
            : entry)];

        return new ContainerStructure(ContainerKind.Vendor, entries)
        {
            VendorLabel = ResolveVendorLabel(filePath, handler),
            IsTruncated = isTruncated
        };
    }

    /// <summary>
    /// Reads the leading bytes of every archive member in one bounded pass and names its content type, so the
    /// listing can show what each inner file is without extracting it; members whose payload is empty or
    /// unreadable are simply left out of the map.
    /// <para>单次有界遍历读取每个归档成员的起始字节并给出内容类型，使列表无需解包即可显示每个内部文件是什么；
    /// 负载为空或不可读的成员只是不进入映射。</para>
    /// </summary>
    /// <param name="handler">The archive handler that owns the decoding path. <para>拥有解码路径的归档处理器。</para></param>
    /// <param name="filePath">The archive path. <para>归档路径。</para></param>
    /// <param name="names">Entry names to probe. <para>待探测的条目名。</para></param>
    /// <returns>A map from entry name to the probed type label. <para>条目名到探测类型标签的映射。</para></returns>
    private static Dictionary<string, string> ProbeArchiveEntries(UotanStudio.Firmware.Formats.Cpio.CpioFormatHandler handler, string filePath, IReadOnlyList<string> names) =>
        handler.ProbeEntryFormats(filePath, [.. names]);

    /// <summary>
    /// Lists a vendor package's inner entries from its handler metadata, preferring component sizes when the
    /// handler reports them. A handler that reports components but no entries (for example OPPO or HTC RUU)
    /// still yields selectable entries from the component names, so those packages are not silently reported
    /// as a plain single file.
    /// <para>从处理器元数据列出厂商包的内部条目，处理器上报组件大小时优先使用。只上报组件而不上报条目的处理器
    /// （例如 OPPO 或 HTC RUU）仍会按组件名得到可勾选条目，避免整包被静默当成普通单文件。</para>
    /// </summary>
    /// <param name="handler">The handler that accepted the file. <para>接受该文件的处理器。</para></param>
    /// <param name="filePath">The package path. <para>包路径。</para></param>
    /// <returns>The leading inner entries plus whether the handler declared more than the bound allows.
    /// <para>前若干内部条目，以及处理器是否声明了超过上限的条目。</para></returns>
    private static VendorListing ReadVendorEntries(IReadonlyFormatHandler handler, string filePath)
    {
        FirmwareOpResult result;
        try
        {
            result = handler.ReadMetadataAsync(filePath).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new([], false);
        }

        if (!result.Success)
        {
            return new([], false);
        }

        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in result.Components)
        {
            if (!string.IsNullOrWhiteSpace(component.Name))
            {
                sizes[component.Name] = component.SizeBytes;
            }
        }

        var fallbackFormat = result.Metadata.TryGetValue("Format", out var format) ? format : "entry";
        var entries = new List<ContainerEntry>(Math.Min(result.Entries.Count, MaximumVendorEntries));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isTruncated = false;
        foreach (var name in result.Entries)
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
            {
                continue;
            }

            if (entries.Count >= MaximumVendorEntries)
            {
                isTruncated = true;
                break;
            }

            var size = sizes.TryGetValue(name, out var reported) ? reported : 0;
            entries.Add(CreateVendorEntry(name, size, fallbackFormat));
        }

        if (entries.Count == 0)
        {
            foreach (var component in result.Components)
            {
                if (string.IsNullOrWhiteSpace(component.Name) || !seen.Add(component.Name))
                {
                    continue;
                }

                if (entries.Count >= MaximumVendorEntries)
                {
                    isTruncated = true;
                    break;
                }

                entries.Add(CreateVendorEntry(component.Name, component.SizeBytes, fallbackFormat));
            }
        }

        return new(entries, isTruncated);
    }

    /// <summary>
    /// Builds one vendor entry: the row keeps the handler's own name, takes its format column from the file
    /// extension (or the handler's format field when there is none) and the size the handler reported.
    /// <para>构建单个厂商条目：行保留处理器自己的名称，格式列取自文件扩展名（没有扩展名时用处理器的格式字段），
    /// 大小取自处理器上报值。</para>
    /// </summary>
    /// <param name="name">Entry name as the handler reported it. <para>处理器上报的条目名。</para></param>
    /// <param name="sizeBytes">Entry size in bytes, or <c>0</c> when the handler did not report one.
    /// <para>条目字节大小；处理器未上报时为 <c>0</c>。</para></param>
    /// <param name="fallbackFormat">Format column used when the name carries no extension.
    /// <para>名称不带扩展名时使用的格式列。</para></param>
    /// <returns>The container entry. <para>容器条目。</para></returns>
    private static ContainerEntry CreateVendorEntry(string name, long sizeBytes, string fallbackFormat)
    {
        var display = Path.GetFileName(name.Replace('\\', '/'));
        var extension = Path.GetExtension(display);
        return new ContainerEntry(name,
            extension.Length > 1 ? extension[1..].ToLowerInvariant() : fallbackFormat,
            sizeBytes,
            FromPayload: false);
    }

    /// <summary>
    /// Result of reading a vendor package's entry list: the listed entries and whether the handler declared more
    /// than the per-container bound.
    /// <para>读取厂商包条目列表的结果：已列出的条目，以及处理器是否声明了超过单容器上限的条目。</para>
    /// </summary>
    /// <param name="Entries">The listed entries in display order. <para>按展示顺序排列的已列出条目。</para></param>
    /// <param name="IsTruncated">Whether further entries were dropped at the bound.
    /// <para>是否因触顶丢弃了后续条目。</para></param>
    private readonly record struct VendorListing(IReadOnlyList<ContainerEntry> Entries, bool IsTruncated);

    /// <summary>
    /// Analyzes an AMLogic ampack image: lists every payload item with its recorded size and a bounded probe
    /// of its first bytes, so the new-project list shows both the identity and the real content type of each
    /// entry. VERIFY records are omitted because they are 48-byte checksum texts rather than extractable
    /// images, and the format handler never extracts them.
    /// <para>分析 AMLogic ampack 镜像：列出每个负载条目的记录大小，并对其起始字节做有界探测，使新建项目列表
    /// 同时显示每个条目的身份与实际内容类型。VERIFY 记录被省略，因为它们是 48 字节校验文本而非可解包镜像，
    /// 格式处理器也从不提取它们。</para>
    /// </summary>
    /// <param name="filePath">The ampack image path. <para>ampack 镜像路径。</para></param>
    /// <returns>A <see cref="ContainerKind.Vendor"/> structure with the <c>ampack</c> label, or an empty
    /// structure when the image cannot be read or carries no payload item; a package declaring more items than
    /// the bound keeps its leading ones and reports truncation.
    /// <para>带 <c>ampack</c> 标签的 <see cref="ContainerKind.Vendor"/> 结构；镜像不可读或不含负载条目时为空结构；
    /// 声明条目超过上限时保留前若干条并上报截断。</para></returns>
    private static ContainerStructure AnalyzeAmlogic(string filePath)
    {
        AmlogicImageDescriptor descriptor;
        try
        {
            descriptor = AmlogicImageReader.ReadAsync(filePath).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ContainerStructure.Empty;
        }

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.RandomAccess);
        var entries = new List<ContainerEntry>();
        var isTruncated = false;
        foreach (var item in descriptor.Entries)
        {
            if (item.IsVerify)
            {
                continue;
            }

            if (entries.Count >= MaximumVendorEntries)
            {
                isTruncated = true;
                break;
            }

            entries.Add(new ContainerEntry(item.Name, item.MainType.ToLowerInvariant(), item.SizeBytes, FromPayload: false)
            {
                InnerFormat = ProbeAmlogicEntry(stream, item)
            });
        }

        return entries.Count == 0
            ? ContainerStructure.Empty
            : new ContainerStructure(ContainerKind.Vendor, entries)
            {
                VendorLabel = "ampack",
                IsTruncated = isTruncated
            };
    }

    /// <summary>
    /// Probes the leading bytes of one ampack item without extracting it; an item that lies beyond the
    /// available file bytes or cannot be read yields <see langword="null"/> and never fails the listing.
    /// <para>探测单个 ampack 条目的起始字节而不提取它；条目超出可用文件字节或无法读取时返回 <see langword="null"/>，
    /// 绝不让整个列表失败。</para>
    /// </summary>
    /// <param name="stream">The image stream positioned by this method. <para>由本方法定位的镜像流。</para></param>
    /// <param name="item">The payload item to probe. <para>待探测的负载条目。</para></param>
    /// <returns>The probed type label, or <see langword="null"/>. <para>探测到的类型标签；可能为 <see langword="null"/>。</para></returns>
    private static string? ProbeAmlogicEntry(Stream stream, AmlogicImageEntry item)
    {
        if (item.SizeBytes <= 0 || item.Offset < 0)
        {
            return null;
        }

        var available = Math.Min(item.SizeBytes, ContainerEntryFormatProbe.ProbeLength);
        if (item.Offset > stream.Length || available > stream.Length - item.Offset)
        {
            return null;
        }

        try
        {
            var buffer = new byte[(int)available];
            stream.Position = item.Offset;
            var read = 0;
            while (read < buffer.Length)
            {
                var count = stream.Read(buffer, read, buffer.Length - read);
                if (count <= 0)
                {
                    break;
                }

                read += count;
            }

            return ContainerEntryFormatProbe.Identify(buffer.AsSpan(0, read), item.Name);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or ObjectDisposedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves the short label shown on the container row: the compressed or vendor extension when the file
    /// names one, otherwise the handler's format name.
    /// <para>解析容器行上显示的短标签：文件名指出压缩或厂商扩展名时用它，否则用处理器格式名。</para>
    /// </summary>
    /// <param name="filePath">The package path. <para>包路径。</para></param>
    /// <param name="handler">The handler that accepted the file. <para>接受该文件的处理器。</para></param>
    /// <returns>The lower-case label. <para>小写标签。</para></returns>
    private static string ResolveVendorLabel(string filePath, IReadonlyFormatHandler handler)
    {
        var name = Path.GetFileName(filePath);
        var doubleExtension = Path.GetExtension(Path.GetFileNameWithoutExtension(name));
        if (doubleExtension.Length > 1)
        {
            var candidate = doubleExtension[1..].ToLowerInvariant();
            if (handler.FileExtensions.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        var extension = Path.GetExtension(name);
        return extension.Length > 1 ? extension[1..].ToLowerInvariant() : handler.FormatName;
    }
}