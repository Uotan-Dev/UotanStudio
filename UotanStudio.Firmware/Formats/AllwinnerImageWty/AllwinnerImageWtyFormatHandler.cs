using UotanStudio.Core;

namespace UotanStudio.Firmware.Formats.AllwinnerImageWty;

/// <summary>
/// Detection, metadata reading and unpacking entry point for Allwinner IMAGEWTY boot containers.
/// <para>Allwinner IMAGEWTY 启动容器的检测、元数据读取与解包入口。</para>
/// </summary>
internal sealed class AllwinnerImageWtyFormatHandler : IReadonlyFormatHandler
{
    /// <summary>Display name of the IMAGEWTY container format.
    /// <para>IMAGEWTY 容器格式的显示名称。</para></summary>
    /// <value>The constant <c>Allwinner IMAGEWTY Image</c>, also the <see cref="FormatDetector"/> registration key.
    /// <para>常量 <c>Allwinner IMAGEWTY Image</c>，同时作为 <see cref="FormatDetector"/> 的注册键。</para></value>
    public string FormatName => "Allwinner IMAGEWTY Image";

    /// <summary>Extensions this handler claims before content inspection.
    /// <para>在内容检查之前本处理器声明认领的扩展名。</para></summary>
    /// <value><c>img</c> and <c>bin</c>; the plaintext <c>IMAGEWTY</c> magic still decides acceptance, so
    /// RC6-encrypted containers are detected only through <see cref="ReadMetadataAsync"/>.
    /// <para><c>img</c> 与 <c>bin</c>；是否接受仍由明文 <c>IMAGEWTY</c> 魔数决定，因此 RC6 加密容器只能经
    /// <see cref="ReadMetadataAsync"/> 识别。</para></value>
    public IReadOnlyList<string> FileExtensions => ["img", "bin"];

    /// <summary>
    /// Determines whether the file starts with the plaintext <c>IMAGEWTY</c> magic.
    /// <para>判断文件是否以明文 <c>IMAGEWTY</c> 魔数开头。</para>
    /// </summary>
    /// <param name="filePath">Candidate file path. <para>候选文件路径。</para></param>
    /// <returns><see langword="true"/> when the first eight bytes spell <c>IMAGEWTY</c>.
    /// <para>前八字节为 <c>IMAGEWTY</c> 时为 <see langword="true"/>。</para></returns>
    public bool CanHandle(string filePath)
    {
        return HeaderProbe.ProbeMagic(filePath, 8, 0, "IMAGEWTY"u8);
    }

    /// <summary>
    /// Reads IMAGEWTY header and entry metadata without extracting payloads.
    /// <para>读取 IMAGEWTY 头与条目的元数据，不提取负载。</para>
    /// </summary>
    /// <param name="filePath">Container to inspect. <para>待检查的容器。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>Outcome carrying the version words, USB ids, encryption flag, the exact output name of every
    /// extractable entry and the same names as components, so a listed row is also the extraction key and the
    /// produced file name. <para>结果对象携带版本字、USB id、加密标志、每个可提取条目的真实输出名，并以同样的名称
    /// 上报组件，使列表行、提取选择键与产物名保持一致。</para></returns>
    public async Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = File.OpenRead(filePath);
            var header = AllwinnerImageWtyFormat.Read(stream, cancellationToken);
            var extractable = DescribeExtractableEntries(header);
            return FirmwareOpResult.Ok(
                $"IMAGEWTY {(int)header.Version:X}: {header.Entries.Count} files",
                entries: [.. extractable.Select(item => item.Name)],
                metadata: new Dictionary<string, string>
                {
                    ["Version"] = $"{(int)header.Version:X}",
                    ["ContainerVersion"] = $"0x{header.ContainerVersion:X}",
                    ["ImageSize"] = header.ImageSize.ToString(),
                    ["Alignment"] = header.Alignment.ToString(),
                    ["Attribute"] = $"0x{header.Attribute:X}",
                    ["Vid"] = $"0x{header.Vid:X4}",
                    ["Pid"] = $"0x{header.Pid:X4}",
                    ["HardwareId"] = $"0x{header.HardwareId:X}",
                    ["FirmwareId"] = $"0x{header.FirmwareId:X}",
                    ["FileCount"] = header.FileCount.ToString(),
                    ["TableOffset"] = header.TableOffset.ToString(),
                    ["Encrypted"] = header.IsEncrypted ? "true" : "false"
                },
                components: [.. extractable.Select(item => FirmwareComponent.Of(item.Name, item.Length))]);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    /// <summary>Extracts the container payloads into the output directory; zero-length entries are skipped and encrypted payloads are RC6-decrypted first.
    /// <para>将容器负载提取到输出目录；长度为 0 的条目会被跳过，加密负载先经 RC6 解密。</para></summary>
    /// <param name="filePath">Container to unpack; never modified.<para>待解包的容器；不会被修改。</para></param>
    /// <param name="outputDirectory">Destination directory, created when absent.
    /// <para>目标目录，不存在时创建。</para></param>
    /// <param name="options">Entry selection and overwrite policy; selection accepts either the declared entry
    /// name or the output file name and compares case-insensitively. <see langword="null"/> extracts everything.
    /// <para>条目选择与覆盖策略；选择同时接受声明的条目名或输出文件名，并按忽略大小写比较。传
    /// <see langword="null"/> 时全部解出。</para></param>
    /// <param name="cancellationToken">Cancels extraction.<para>取消解包。</para></param>
    /// <returns>Outcome listing the written files with sizes.<para>结果对象列出已写入的文件及其大小。</para></returns>
    /// <exception cref="OperationCanceledException">The token was canceled.
    /// <para>令牌被取消。</para></exception>
    public async Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
        UnpackOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new UnpackOptions();
        var selected = options.CreateSelectedEntrySet();
        var written = new List<string>();
        var components = new List<FirmwareComponent>();
        try
        {
            Directory.CreateDirectory(outputDirectory);
            await using var stream = File.OpenRead(filePath);
            var header = AllwinnerImageWtyFormat.Read(stream, cancellationToken);
            foreach (var (entry, name, length) in DescribeExtractableEntries(header))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (selected is not null && !selected.Contains(entry.Name) && !selected.Contains(name))
                {
                    continue;
                }

                var destination = Path.Combine(outputDirectory, name);
                if (!options.Overwrite && File.Exists(destination))
                {
                    throw new IOException($"Output already exists: {destination}");
                }

                await using (var output = File.Create(destination))
                {
                    AllwinnerImageWtyFormat.ExtractEntry(stream, entry, output, header.IsEncrypted, cancellationToken);
                }

                written.Add(name);
                components.Add(FirmwareComponent.Of(name, length));
            }

            return FirmwareOpResult.Ok($"Extracted {written.Count} files to {outputDirectory}",
                entries: written, components: components);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    /// <summary>
    /// Resolves the exact output name of every extractable entry with the same sanitization, duplicate suffix and
    /// zero-length filter the unpack step applies, so listing and extraction never disagree.
    /// <para>按解包步骤相同的规范化、重名后缀与零长度过滤，解析每个可提取条目的真实输出名，
    /// 使列表与提取始终一致。</para>
    /// </summary>
    /// <param name="header">Container header whose entries are resolved. <para>待解析条目的容器头。</para></param>
    /// <returns>The entry with its output name and effective payload length, in table order.
    /// <para>按表顺序排列的条目、其输出名与有效负载长度。</para></returns>
    private static List<(ImageWtyEntry Entry, string Name, long Length)> DescribeExtractableEntries(ImageWtyHeader header)
    {
        var extractable = new List<(ImageWtyEntry Entry, string Name, long Length)>(header.Entries.Count);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < header.Entries.Count; index++)
        {
            var entry = header.Entries[index];
            var length = AllwinnerImageWtyFormat.EffectiveLength(entry);
            if (length == 0)
            {
                continue;
            }

            var name = AllwinnerImageWtyFormat.SafeEntryFileName(entry, index);
            if (!used.Add(name))
            {
                name = $"{index}_{name}";
                used.Add(name);
            }

            extractable.Add((entry, name, length));
        }

        return extractable;
    }
}