using System.Text;
using System.Xml;
using UotanStudio.Core;
using UotanStudio.Core.Streams;
using UotanStudio.Diagnostics;

namespace UotanStudio.Firmware.Formats.Mtk;

/// <summary>
/// Detection, metadata reading and unpacking entry point for MediaTek firmware descriptions:
/// YAML scatter manifests, legacy-attribute and v6 element XML scatter manifests and all-in-one
/// download-agent containers.
/// DA security images (DA sec) are intentionally out of scope.
/// <para>MediaTek 固件描述的检测、元数据读取与解包入口：YAML scatter 清单、legacy 属性与 v6 元素布局的
/// XML scatter 清单，以及 all-in-one 下载代理容器。DA sec 安全镜像刻意不在范围内。</para>
/// </summary>
internal sealed class MtkFormatHandler : IReadonlyFormatHandler
{
    private const long MaximumManifestBytes = 16L * 1024 * 1024;
    private const long MaximumProbeBytes = 64L * 1024 * 1024;
    private const int ManifestProbeChunkBytes = 64 * 1024;
    private const string ScatterYamlMarker = "MTK_PLATFORM_CFG";
    private const string ScatterXmlMarker = "<scatter";
    private const string ScatterV6XmlMarker = "<storage_type";
    private const int MarkerOverlap = 15;

    /// <summary>Display name of the MediaTek description formats.
    /// <para>MediaTek 描述格式的显示名称。</para></summary>
    /// <value>The constant <c>MediaTek Firmware (Scatter/DA)</c>, also the <see cref="FormatDetector"/> registration key.
    /// <para>常量 <c>MediaTek Firmware (Scatter/DA)</c>，同时作为 <see cref="FormatDetector"/> 的注册键。</para></value>
    public string FormatName => "MediaTek Firmware (Scatter/DA)";

    /// <summary>Extensions this handler claims before content inspection.
    /// <para>在内容检查之前本处理器声明认领的扩展名。</para></summary>
    /// <value><c>scatter</c>, <c>xml</c> and <c>bin</c>; the scatter YAML/XML markers and the
    /// <c>MTK_DOWNLOAD_AGENT</c> magic still decide acceptance. Plain <c>txt</c> is deliberately not
    /// claimed: it is a generic text extension and claiming it would misroute ordinary text documents
    /// away from the text editor.
    /// <para><c>scatter</c>、<c>xml</c> 与 <c>bin</c>；是否接受仍由 scatter YAML/XML 标记与
    /// <c>MTK_DOWNLOAD_AGENT</c> 魔数决定。刻意不认领 <c>txt</c>：它是通用文本扩展名，认领后会
    /// 把普通文本文档错误地路由出文本编辑器。</para></value>
    public IReadOnlyList<string> FileExtensions => ["scatter", "xml", "bin"];

    /// <summary>
    /// Determines whether the file is a MediaTek scatter manifest or download-agent container.
    /// <para>判断文件是 MediaTek scatter 清单还是下载代理容器。</para>
    /// </summary>
    /// <param name="filePath">Candidate file path. <para>候选文件路径。</para></param>
    /// <returns><see langword="true"/> when the content matches one of the supported MediaTek kinds;
    /// probe failures never throw here.
    /// <para>内容命中受支持的 MediaTek 种类之一时为 <see langword="true"/>；探测失败时此方法不抛出异常。</para></returns>
    public bool CanHandle(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            return Classify(filePath) != MtkKind.None;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reads scatter partitions or download-agent directory metadata, including the chip/platform
    /// declaration when present.
    /// <para>读取 scatter 分区或下载代理目录元数据，存在时包含芯片/平台声明。</para>
    /// </summary>
    /// <param name="filePath">Manifest or container to inspect. <para>待检查的清单或容器。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>Outcome describing the detected kind, chip token and entry list.
    /// <para>结果对象说明检测到的种类、芯片标记与条目列表。</para></returns>
    /// <exception cref="OperationCanceledException">The token was canceled.
    /// <para>令牌被取消。</para></exception>
    public async Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            switch (Classify(filePath))
            {
                case MtkKind.Da:
                    {
                        await using var stream = File.OpenRead(filePath);
                        var container = MtkDaContainerReader.Read(stream, MtkDaDirectoryLayout.Auto, cancellationToken);
                        var codes = container.Entries
                            .Select(entry => $"0x{entry.HardwareCode:X4}/0x{entry.HardwareSubCode:X4}")
                            .ToArray();
                        return FirmwareOpResult.Ok(
                            $"MediaTek DA container ({container.Layout}): {codes.Length} agents",
                            entries: [.. codes],
                            metadata: new Dictionary<string, string>
                            {
                                ["Kind"] = "DA",
                                ["Layout"] = container.Layout.ToString(),
                                ["HeaderIndicatesV6"] = container.HeaderIndicatesV6.ToString(),
                                ["HardwareCodes"] = string.Join(", ", codes)
                            });
                    }

                case MtkKind.ScatterYaml:
                    {
                        await using var stream = File.OpenRead(filePath);
                        var document = await Task.Run(() => MtkScatterReader.Read(stream, cancellationToken), cancellationToken);
                        var partitions = document.Storages.SelectMany(storage => storage.Partitions)
                            .Where(partition => !string.Equals(partition.FileName, "NONE", StringComparison.Ordinal))
                            .Select(partition => $"{partition.Name} {partition.FileName}")
                            .ToArray();
                        return FirmwareOpResult.Ok(
                            $"MediaTek scatter ({document.Platform} / {document.Project}): {partitions.Length} images",
                            entries: partitions,
                            metadata: new Dictionary<string, string>
                            {
                                ["Kind"] = "ScatterYaml",
                                ["Chip"] = document.Platform,
                                ["Project"] = document.Project,
                                ["ConfigVersion"] = document.ConfigVersion
                            });
                    }

                case MtkKind.ScatterXml:
                    {
                        var (chip, project, images) = ReadXmlScatter(filePath, cancellationToken);
                        return FirmwareOpResult.Ok(
                            $"MediaTek XML scatter ({chip}): {images.Count} images",
                            entries: images,
                            metadata: new Dictionary<string, string>
                            {
                                ["Kind"] = "ScatterXml",
                                ["Chip"] = chip,
                                ["Project"] = project
                            });
                    }

                default:
                    return FirmwareOpResult.Fail("The file is not a MediaTek scatter manifest or DA container.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or XmlException or OverflowException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    /// <summary>Unpacks the description: DA containers release their region payloads, scatter manifests are copied so image files referenced beside them can be resolved by callers.
    /// <para>解包描述文件：DA 容器释出各区域负载；scatter 清单被复制，供调用方解析其旁边引用的镜像文件。</para></summary>
    /// <param name="filePath">Manifest or container to unpack; never modified.
    /// <para>待解包的清单或容器；不会被修改。</para></param>
    /// <param name="outputDirectory">Destination directory, created when absent.
    /// <para>目标目录，不存在时创建。</para></param>
    /// <param name="options">Overwrite policy and progress sink; <see langword="null"/> uses defaults.
    /// <para>覆盖策略与进度回调；传 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels the extraction.<para>取消解包。</para></param>
    /// <returns>Outcome listing the written files with sizes.<para>结果对象列出已写入的文件及其大小。</para></returns>
    /// <exception cref="OperationCanceledException">The token was canceled.
    /// <para>令牌被取消。</para></exception>
    public async Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
        UnpackOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new UnpackOptions();
        var written = new List<string>();
        var components = new List<FirmwareComponent>();
        try
        {
            Directory.CreateDirectory(outputDirectory);
            var kind = Classify(filePath);
            switch (kind)
            {
                case MtkKind.Da:
                    {
                        await using var stream = File.OpenRead(filePath);
                        var container = MtkDaContainerReader.Read(stream, MtkDaDirectoryLayout.Auto, cancellationToken);
                        var index = 0;
                        foreach (var entry in container.Entries)
                        {
                            foreach (var region in entry.Regions)
                            {
                                if (region.Length == 0)
                                {
                                    continue;
                                }

                                cancellationToken.ThrowIfCancellationRequested();
                                var name = $"da_{index:X2}_{entry.HardwareCode:X4}_{region.FileOffset:X8}.bin";
                                var destination = Path.Combine(outputDirectory, name);
                                if (!options.Overwrite && File.Exists(destination))
                                {
                                    throw new IOException($"Output already exists: {destination}");
                                }

                                await using (var output = File.Create(destination))
                                using (var range = new BoundedReadStream(stream, region.FileOffset, region.Length, leaveOpen: true))
                                {
                                    StreamCopy.CopyExactly(range, output, region.Length, cancellationToken);
                                }

                                written.Add(name);
                                components.Add(FirmwareComponent.Of(name, region.Length));
                                index++;
                            }
                        }

                        break;
                    }

                case MtkKind.ScatterYaml:
                case MtkKind.ScatterXml:
                    {
                        var name = Path.GetFileName(filePath);
                        if (string.IsNullOrEmpty(name))
                        {
                            name = "scatter.txt";
                        }

                        var destination = Path.Combine(outputDirectory, name);
                        if (!options.Overwrite && File.Exists(destination))
                        {
                            throw new IOException($"Output already exists: {destination}");
                        }

                        await using (var source = File.OpenRead(filePath))
                        await using (var output = File.Create(destination))
                        {
                            StreamCopy.CopyExactly(source, output, source.Length, cancellationToken);
                        }

                        written.Add(name);
                        components.Add(FirmwareComponent.Of(name, new FileInfo(destination).Length));
                        break;
                    }

                default:
                    return FirmwareOpResult.Fail("The file is not a MediaTek scatter manifest or DA container.");
            }

            return FirmwareOpResult.Ok($"Extracted {written.Count} files to {outputDirectory}",
                entries: written, components: components);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or XmlException or OverflowException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    private enum MtkKind
    {
        None,
        ScatterYaml,
        ScatterXml,
        Da
    }

    private static MtkKind Classify(string filePath)
    {
        var information = new FileInfo(filePath);
        if (!information.Exists || information.Length > Math.Max(MaximumManifestBytes, 512L * 1024 * 1024))
        {
            return MtkKind.None;
        }

        using var stream = File.OpenRead(filePath);
        if (stream.Length >= 108)
        {
            Span<byte> daHeader = stackalloc byte[108];
            stream.ReadExactly(daHeader);
            if (daHeader.StartsWith("MTK_DOWNLOAD_AGENT"u8)
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(daHeader[100..]) == 0x22668899)
            {
                return MtkKind.Da;
            }
        }

        if (Path.GetExtension(filePath).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            return MtkKind.None;
        }

        var probeLength = (int)Math.Min(stream.Length, MaximumProbeBytes);
        stream.Position = 0;
        return FindManifestKind(stream, probeLength);
    }

    private static MtkKind FindManifestKind(Stream stream, int byteLimit)
    {
        if (byteLimit <= 0)
        {
            return MtkKind.None;
        }

        var bytes = new byte[ManifestProbeChunkBytes];
        var carry = new char[MarkerOverlap];
        var window = new char[MarkerOverlap + Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        var carryLength = 0;
        var remaining = byteLimit;
        while (remaining > 0)
        {
            var read = stream.Read(bytes, 0, Math.Min(bytes.Length, remaining));
            if (read <= 0)
            {
                break;
            }

            remaining -= read;
            carry.AsSpan(0, carryLength).CopyTo(window);
            var charCount = decoder.GetChars(bytes, 0, read, window, carryLength, flush: remaining == 0);
            var total = carryLength + charCount;
            var detected = DetectMarker(window.AsSpan(0, total));
            if (detected != MtkKind.None)
            {
                return detected;
            }

            var tail = Math.Min(MarkerOverlap, total);
            window.AsSpan(total - tail, tail).CopyTo(carry);
            carryLength = tail;
        }

        carry.AsSpan(0, carryLength).CopyTo(window);
        var trailing = decoder.GetChars(bytes, 0, 0, window, carryLength, flush: true);
        return DetectMarker(window.AsSpan(0, carryLength + trailing));
    }

    private static MtkKind DetectMarker(ReadOnlySpan<char> text)
    {
        if (text.IndexOf(ScatterYamlMarker, StringComparison.Ordinal) >= 0)
        {
            return MtkKind.ScatterYaml;
        }

        if (text.IndexOf(ScatterXmlMarker, StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf(ScatterV6XmlMarker, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return MtkKind.ScatterXml;
        }

        return MtkKind.None;
    }

    private static (string Chip, string Project, List<string> Images) ReadXmlScatter(string filePath,
        CancellationToken cancellationToken)
    {
        var information = new FileInfo(filePath);
        if (information.Length > MaximumManifestBytes)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The XML scatter manifest exceeds the supported size limit."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var chip = "";
        var project = "";
        var images = new List<string>();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumManifestBytes * 2,
            MaxCharactersFromEntities = 0
        };
        using var stream = File.OpenRead(filePath);
        using var reader = XmlReader.Create(stream, settings);
        var partition = new Dictionary<string, string>(StringComparer.Ordinal);
        var partitionDepth = -1;
        var fieldName = "";
        var fieldDepth = -1;
        var fieldText = new StringBuilder();
        var platformDepth = -1;
        var platformText = new StringBuilder();
        var sawV6Storage = false;
        var sawPartitionIndex = false;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                if (fieldName.Length > 0 && reader.Depth > fieldDepth)
                {
                    fieldText.Append(reader.Value);
                }
                else if (platformDepth >= 0 && reader.Depth > platformDepth)
                {
                    platformText.Append(reader.Value);
                }

                continue;
            }

            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (fieldName.Length > 0 && reader.Depth == fieldDepth)
                {
                    partition[fieldName] = fieldText.ToString().Trim();
                    fieldName = "";
                }
                else if (platformDepth >= 0 && reader.Depth == platformDepth)
                {
                    if (string.IsNullOrEmpty(chip) && platformText.Length > 0)
                    {
                        chip = platformText.ToString().Trim();
                    }

                    platformDepth = -1;
                }
                else if (partitionDepth >= 0 && reader.Depth == partitionDepth)
                {
                    AddXmlPartition(images, partition);
                    partition = new Dictionary<string, string>(StringComparer.Ordinal);
                    partitionDepth = -1;
                }

                continue;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            switch (reader.LocalName)
            {
                case "platform":
                    if (reader["platform"] is { Length: > 0 } platformAttribute)
                    {
                        chip = platformAttribute.Trim();
                    }

                    if (reader["name"] is { Length: > 0 } projectAttribute)
                    {
                        project = projectAttribute.Trim();
                    }

                    if (string.IsNullOrEmpty(reader["platform"]) && !reader.IsEmptyElement)
                    {
                        if (platformDepth < 0)
                        {
                            platformText.Clear();
                        }

                        platformDepth = reader.Depth;
                    }

                    break;
                case "image":
                    {
                        var file = reader["file_name"] ?? "";
                        if (!string.IsNullOrEmpty(file) && !string.Equals(file, "NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            images.Add(file);
                        }

                        break;
                    }
                case "storage_type":
                    sawV6Storage = true;
                    break;
                case "partition_index":
                    sawPartitionIndex = true;
                    if (reader.IsEmptyElement)
                    {
                        throw ErrorCodeTag.Tag(
                            new InvalidDataException("A scatter XML partition_index lacks its required child fields."),
                            FirmwareErrorCodes.UnsupportedFormat);
                    }

                    partition = new Dictionary<string, string>(StringComparer.Ordinal);
                    partitionDepth = reader.Depth;
                    break;
                default:
                    if (partitionDepth >= 0 && reader.Depth == partitionDepth + 1 && fieldName.Length == 0)
                    {
                        if (reader.IsEmptyElement)
                        {
                            partition[reader.LocalName] = "";
                        }
                        else
                        {
                            fieldName = reader.LocalName;
                            fieldDepth = reader.Depth;
                            fieldText.Clear();
                        }
                    }

                    break;
            }
        }

        if (sawV6Storage && !sawPartitionIndex)
        {
            throw ErrorCodeTag.Tag(
                new InvalidDataException("A scatter XML storage_type declares no partition_index entries."),
                FirmwareErrorCodes.UnsupportedFormat);
        }

        return (chip, project, images);
    }

    private static void AddXmlPartition(List<string> images, Dictionary<string, string> partition)
    {
        foreach (var required in new[] { "is_download", "partition_name", "physical_start_addr", "file_name", "operation_type" })
        {
            if (!partition.ContainsKey(required))
            {
                throw ErrorCodeTag.Tag(
                    new InvalidDataException($"A scatter XML partition_index lacks the required {required} field."),
                    FirmwareErrorCodes.UnsupportedFormat);
            }
        }

        if (!string.Equals(partition["is_download"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var file = partition["file_name"];
        if (!string.IsNullOrEmpty(file) && !string.Equals(file, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            images.Add(file);
        }
    }
}