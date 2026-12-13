using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Core.Repacking;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Hash.Crc32Register;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Firmware.Formats.Amlogic;

/// <summary>AMLogic ampack header generations recognised by the parser and writer.
/// <para>解析器与写入器可识别的 AMLogic ampack 头部版本。</para></summary>
public enum AmlogicImageVersion : uint
{
    /// <summary>Version 1, with a 64-byte header and 128-byte item records. <para>版本 1：64 字节头部与 128 字节条目记录。</para></summary>
    V1 = 1,
    /// <summary>Version 2, with a 64-byte header and 576-byte item records. <para>版本 2：64 字节头部与 576 字节条目记录。</para></summary>
    V2 = 2
}

/// <summary>Groups the caller-supplied choices for creating an AMLogic ampack image.
/// <para>集中管理创建 AMLogic ampack 镜像时由调用方指定的选项。</para></summary>
internal sealed class AmlogicPackOptions
{
    /// <summary>The header generation to emit.
    /// <para>要写出的头部版本。</para></summary>
    /// <value><see cref="AmlogicImageVersion.V1"/> or <see cref="AmlogicImageVersion.V2"/>; the default is <see cref="AmlogicImageVersion.V2"/>.
    /// <para><see cref="AmlogicImageVersion.V1"/> 或 <see cref="AmlogicImageVersion.V2"/>；默认值为 <see cref="AmlogicImageVersion.V2"/>。</para></value>
    public AmlogicImageVersion Version { get; init; } = AmlogicImageVersion.V2;

    /// <summary>The byte alignment applied between payload items.
    /// <para>负载条目之间应用的字节对齐。</para></summary>
    /// <value><c>0</c> to use the version default (<c>4</c> for v1, <c>8</c> for v2), otherwise a non-zero multiple of four no larger than <c>4096</c>, matching what the parser accepts.
    /// <para><c>0</c> 表示使用版本默认值（v1 为 <c>4</c>，v2 为 <c>8</c>），否则为不大于 <c>4096</c> 的非零 4 的倍数，与解析器接受的范围一致。</para></value>
    public uint Alignment { get; init; }

    /// <summary>The payload entry names that receive SHA-1 VERIFY records.
    /// <para>需要写入 SHA-1 VERIFY 记录的负载条目名。</para></summary>
    /// <value>Case-insensitive file base names selected from the input directory, or <see langword="null"/> when no item is hash-recorded; every listed name must match an input file.
    /// <para>按不区分大小写从输入目录中选取的文件基名；为 <see langword="null"/> 时不记录任何条目的哈希；列出的每个名称都必须匹配某个输入文件。</para></value>
    public IReadOnlyCollection<string>? VerifiedEntries { get; init; }

    /// <summary>Whether the freshly written image is re-parsed and verified before the call returns.
    /// <para>是否在调用返回前重新解析并校验刚写出的镜像。</para></summary>
    /// <value><see langword="true"/> to run full CRC and SHA-1 verification on the output, <see langword="false"/> to skip it; the default is <see langword="true"/>.
    /// <para>为 <see langword="true"/> 时对输出执行完整 CRC 与 SHA-1 校验，为 <see langword="false"/> 时跳过；默认值为 <see langword="true"/>。</para></value>
    public bool VerifyOutput { get; init; } = true;

    /// <summary>Resolves the effective item alignment.<para>解析实际生效的条目对齐。</para></summary>
    /// <returns>The configured value, or the version default when it is <c>0</c>.
    /// <para>配置值；为 <c>0</c> 时返回版本默认值。</para></returns>
    internal uint EffectiveAlignment => Alignment == 0 ? AmlogicImageLayout.GetDefaultAlignment(Version) : Alignment;
}

/// <summary>Reads, validates, converts and creates AMLogic USB burning images.
/// <para>读取、校验、转换并创建 AMLogic USB 烧录镜像。</para></summary>
internal sealed class AmlogicFormatHandler : IFormatHandler, IRepackMetadataProvider
{
    /// <summary>The packing option key holding the recorded image version.<para>记录镜像版本的打包选项键。</para></summary>
    internal const string VersionOption = "Version";

    /// <summary>The packing option key holding the recorded item alignment.<para>记录条目对齐的打包选项键。</para></summary>
    internal const string AlignmentOption = "Alignment";

    /// <summary>The packing option key listing the entry names whose SHA-1 records are regenerated.
    /// <para>列出需要重新生成 SHA-1 记录的条目名的打包选项键。</para></summary>
    internal const string VerifiedEntriesOption = "VerifiedEntries";

    private const int MaximumMetadataEntries = 1024;

    /// <summary>The display name reported for this handler.
    /// <para>此处理器报告的可读格式名。</para></summary>
    /// <value>The fixed string <c>AMLogic ampack</c>.
    /// <para>固定字符串 <c>AMLogic ampack</c>。</para></value>
    public string FormatName => "AMLogic ampack";

    /// <summary>The lowercase extensions this handler advertises.
    /// <para>此处理器声明的小写扩展名列表。</para></summary>
    /// <value><c>img</c>, <c>aml</c> and <c>ampack</c>; detection itself relies on the magic word at byte offset 8, not on the extension.
    /// <para><c>img</c>、<c>aml</c> 与 <c>ampack</c>；识别本身依赖偏移 8 字节处的魔数，而非扩展名。</para></value>
    public IReadOnlyList<string> FileExtensions => ["img", "aml", "ampack"];

    /// <summary>Probes the file for the AMLogic magic word at byte offset 8.
    /// <para>探测文件偏移 8 字节处是否为 AMLogic 魔数。</para></summary>
    /// <param name="filePath">Path to test; missing or unreadable paths return <see langword="false"/>. <para>待测试的路径；不存在或不可读的路径返回 <see langword="false"/>。</para></param>
    /// <returns><see langword="true"/> when the file is at least 12 bytes and its little-endian uint32 at offset 8 equals <c>0x27B51956</c>; <see langword="false"/> for anything else, including read errors.
    /// <para>文件至少 12 字节且偏移 8 处的小端 uint32 等于 <c>0x27B51956</c> 时返回 <see langword="true"/>；其余情况（包括读取错误）返回 <see langword="false"/>。</para></returns>
    public bool CanHandle(string filePath)
    {
        return HeaderProbe.ProbeMagic(filePath, 12, 8, AmlogicImageLayout.Magic);
    }

    /// <summary>Parses the image header and item table and reports their contents without verifying hashes.
    /// <para>解析镜像头部与条目表并报告其内容，不校验哈希。</para></summary>
    /// <param name="filePath">The AMLogic image to inspect. <para>要检查的 AMLogic 镜像。</para></param>
    /// <param name="cancellationToken">Cancels the parse; cancellation is rethrown, never converted to a failure result. <para>取消解析；取消异常会重新抛出，绝不转换为失败结果。</para></param>
    /// <returns>On success, the payload entry names in <c>Entries</c>, one component per payload item with its size, and header plus per-entry facts in <c>Metadata</c> (magic offset/value, version, alignment, item count, length, CRC-32, header and record sizes, payload and VERIFY counts, and per-entry sub type, main type, file type, offset, size, verify flag, VERIFY-record marker and backup identity); on parse errors, a failure result carrying the exception message.
    /// <para>成功时在 <c>Entries</c> 中返回负载条目名、为每个负载条目返回带大小的组件，并在 <c>Metadata</c> 中返回头部与逐条目事实（魔数偏移/取值、版本、对齐、条目数、长度、CRC-32、头部与记录大小、负载与 VERIFY 数量，以及逐条目的子类型、主类型、文件类型、偏移、大小、校验标记、VERIFY 记录标记与备份身份）；解析出错时返回携带异常信息的失败结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public async Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var image = await AmlogicImageParser.ParseAsync(filePath, cancellationToken).ConfigureAwait(false);
            var payload = image.Items.Where(item => !item.IsVerify).ToArray();
            var verifyCount = image.Items.Count - payload.Length;
            var payloadNames = payload.Select(item => item.Name).ToArray();
            var components = payload
                .Select(item => FirmwareComponent.Of(item.Name, item.Size)).ToArray();
            var metadata = new Dictionary<string, string>
            {
                ["MagicOffset"] = AmlogicImageLayout.HeaderMagicOffset.ToString(CultureInfo.InvariantCulture),
                ["Magic"] = $"0x{AmlogicImageLayout.Magic:X8}",
                ["Version"] = ((uint)image.Version).ToString(CultureInfo.InvariantCulture),
                ["Alignment"] = image.Alignment.ToString(CultureInfo.InvariantCulture),
                ["ItemCount"] = image.Items.Count.ToString(CultureInfo.InvariantCulture),
                ["Length"] = image.Length.ToString(CultureInfo.InvariantCulture),
                ["Crc32"] = $"0x{image.Crc32:X8}",
                ["CrcOffset"] = AmlogicImageLayout.CrcCoveredOffset.ToString(CultureInfo.InvariantCulture),
                ["HeaderSize"] = AmlogicImageLayout.HeaderSize.ToString(CultureInfo.InvariantCulture),
                ["ItemRecordSize"] = AmlogicImageLayout.GetItemRecordSize(image.Version).ToString(CultureInfo.InvariantCulture),
                ["PayloadItemCount"] = payloadNames.Length.ToString(CultureInfo.InvariantCulture),
                ["VerifyRecordCount"] = verifyCount.ToString(CultureInfo.InvariantCulture),
                ["DeclaredLength"] = image.DeclaredSize.ToString(CultureInfo.InvariantCulture)
            };

            AppendEntryFacts(image, metadata);
            return FirmwareOpResult.Ok(
                $"AMLogic ampack v{(uint)image.Version} metadata confirmed ({payloadNames.Length} payload items, {verifyCount} VERIFY records).",
                entries: payloadNames,
                metadata: metadata,
                components: components);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }

    /// <summary>Verifies the whole image, then copies the selected payload items out as independent files.
    /// <para>先校验整个镜像，再把选中的负载条目作为独立文件复制出来。</para></summary>
    /// <param name="filePath">The AMLogic image to unpack. <para>要解包的 AMLogic 镜像。</para></param>
    /// <param name="outputDirectory">Directory receiving the extracted files. <para>接收解出文件的目录。</para></param>
    /// <param name="options">Extraction knobs; <see langword="null"/> uses the defaults. Selected entry names must all exist, per-item sizes must fit <c>MaximumOutputBytes</c>, and existing outputs are refused when <c>Overwrite</c> is disabled. The container CRC-32 is always verified before any file is written; <c>VerifyChecksums</c> additionally verifies every SHA-1 VERIFY record. Repack metadata is published through <see cref="RepackMetadata"/>. <para>解包选项；为 <see langword="null"/> 时使用默认值。选中的条目名必须全部存在，单条目大小必须不超过 <c>MaximumOutputBytes</c>，且 <c>Overwrite</c> 关闭时已存在的输出会使操作失败。写出任何文件之前始终校验容器 CRC-32；<c>VerifyChecksums</c> 还会校验每条 SHA-1 VERIFY 记录。重打包元数据经 <see cref="RepackMetadata"/> 发布。</para></param>
    /// <param name="cancellationToken">Cancels between and during item copies; cancellation is rethrown, never converted to a failure result. <para>在条目复制之间与复制期间取消；取消异常会重新抛出，绝不转换为失败结果。</para></param>
    /// <returns>On success, the extracted entry names after CRC-32 and the requested SHA-1 validation; on any validation, selection or I/O error, a failure result carrying the exception message. Each file is written atomically, and a validation failure happens before any output exists.
    /// <para>成功时返回在 CRC-32 与所请求的 SHA-1 校验之后已解出的条目名；任何校验、筛选或 I/O 错误都会返回携带异常信息的失败结果。每个文件以原子方式写入，校验失败发生在任何输出存在之前。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public Task<FirmwareOpResult> UnpackAsync(
        string filePath,
        string outputDirectory,
        UnpackOptions? options = null,
        CancellationToken cancellationToken = default)
        => RepackMetadata.UnpackAsync(this, filePath, outputDirectory, options, cancellationToken,
            () => UnpackCoreAsync(filePath, outputDirectory, options, cancellationToken));

    private async Task<FirmwareOpResult> UnpackCoreAsync(
        string filePath,
        string outputDirectory,
        UnpackOptions? options,
        CancellationToken cancellationToken)
    {
        options ??= new UnpackOptions();
        try
        {
            var image = await AmlogicImageParser.ParseAsync(filePath, cancellationToken).ConfigureAwait(false);
            await AmlogicImageParser.VerifyAsync(filePath, image, options.VerifyChecksums, cancellationToken).ConfigureAwait(false);
            var verifyRecordCount = image.Items.Count(item => item.IsVerify);

            var selected = options.CreateSelectedEntrySet();
            var payloadItems = image.Items.Where(item => !item.IsVerify &&
                (selected is null || selected.Contains(item.Name))).ToArray();
            if (selected is not null)
            {
                var missing = selected
                    .Except(payloadItems.Select(item => item.Name), StringComparer.OrdinalIgnoreCase).ToArray();
                if (missing.Length > 0)
                {
                    throw new InvalidDataException($"AMLogic entries were not found: {string.Join(", ", missing)}.");
                }
            }

            var outputs = payloadItems.Select(item =>
            {
                if (item.Size > options.MaximumOutputBytes)
                {
                    throw new InvalidDataException($"AMLogic item '{item.Name}' exceeds the output budget.");
                }

                return (Item: item, Path: ResolveOutputPath(outputDirectory, item.Name));
            }).ToArray();

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var output in outputs)
            {
                if (!names.Add(output.Item.Name))
                {
                    throw new InvalidDataException($"AMLogic image carries two payload items named '{output.Item.Name}'.");
                }
            }

            if (!options.Overwrite && outputs.Any(output => File.Exists(output.Path)))
            {
                throw new IOException("One or more AMLogic output files already exist and overwrite is disabled.");
            }

            await using var input = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            foreach (var output in outputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await FileExtraction.WriteAtomicAsync(output.Path, async target =>
                {
                    input.Position = output.Item.Offset;
                    await AmlogicImageParser.CopyExactlyAsync(input, target, output.Item.Size, hash: null, cancellationToken).ConfigureAwait(false);
                }, options.Overwrite, cancellationToken).ConfigureAwait(false);
            }

            return FirmwareOpResult.Ok(
                $"Extracted {outputs.Length} AMLogic items after CRC and VERIFY validation.",
                entries: outputs.Select(output => output.Item.Name).ToArray(),
                metadata: new Dictionary<string, string>
                {
                    ["Version"] = ((uint)image.Version).ToString(CultureInfo.InvariantCulture),
                    ["Alignment"] = image.Alignment.ToString(CultureInfo.InvariantCulture),
                    ["Crc32"] = $"0x{image.Crc32:X8}",
                    ["PayloadItemCount"] = payloadItems.Length.ToString(CultureInfo.InvariantCulture),
                    ["VerifyRecordCount"] = verifyRecordCount.ToString(CultureInfo.InvariantCulture),
                    ["ChecksumsVerified"] = options.VerifyChecksums.ToString()
                },
                components: payloadItems.Select(item => FirmwareComponent.Of(item.Name, item.Size)).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }

    /// <summary>Creates an AMLogic image from a directory, honoring the packing options recorded by a previous unpack.
    /// <para>从目录创建 AMLogic 镜像，并沿用此前解包记录下来的打包选项。</para></summary>
    /// <param name="inputPath">Directory whose files become image items. <para>其内文件将成为镜像条目的目录。</para></param>
    /// <param name="outputPath">Image file to write; an existing file is replaced atomically. <para>要写出的镜像文件；已有文件会被原子替换。</para></param>
    /// <param name="cancellationToken">Cancellation token forwarded to the options overload. <para>传递给带选项重载的取消令牌。</para></param>
    /// <returns>The pack result of the options overload invoked with the recorded options, or the defaults when the directory carries no matching metadata. <para>以记录的选项（没有匹配元数据时用默认值）调用带选项重载的打包结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public Task<FirmwareOpResult> PackAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
        => PackAsync(inputPath, outputPath, ResolveRecordedOptions(inputPath), cancellationToken);

    /// <summary>Creates an AMLogic image from a directory of <c>sub.main</c>-named files, emitting VERIFY records on request.
    /// <para>从包含 <c>sub.main</c> 命名文件的目录创建 AMLogic 镜像，并按需写入 VERIFY 记录。</para></summary>
    /// <param name="inputPath">Directory whose top-level files become items, ordered by ordinal name; <c>image.cfg</c> and repack metadata files are excluded and every other file must carry a <c>sub.main</c> name. <para>其顶层文件将成为条目的目录，按序数名称排序；排除 <c>image.cfg</c> 与重打包元数据文件，其余每个文件都必须使用 <c>sub.main</c> 命名。</para></param>
    /// <param name="outputPath">Image file to write; the image is published atomically and, when <paramref name="options"/> asks for it, re-verified before the call reports success. <para>要写出的镜像文件；镜像以原子方式发布，且当 <paramref name="options"/> 要求时会在成功返回前重新校验。</para></param>
    /// <param name="options">Version, alignment, verified-entry and output-verification choices; must not be null. <c>Alignment</c> <c>0</c> uses the version default, otherwise it must be a non-zero multiple of four no larger than <c>4096</c>. <para>版本、对齐、VERIFY 条目与输出校验选择；不能为 null。<c>Alignment</c> 为 <c>0</c> 时使用版本默认值，否则必须是不大于 <c>4096</c> 的非零 4 的倍数。</para></param>
    /// <param name="cancellationToken">Cancels planning and copying; cancellation is rethrown, never converted to a failure result. <para>取消规划与复制；取消异常会重新抛出，绝不转换为失败结果。</para></param>
    /// <returns>On success, the packed item names with a version and alignment summary; on an invalid input directory, missing verified entry, size or count limit violation, or I/O error, a failure result carrying the exception message.
    /// <para>成功时返回打包条目名以及版本与对齐摘要；输入目录无效、VERIFY 条目缺失、大小或数量越限、I/O 错误时返回携带异常信息的失败结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public async Task<FirmwareOpResult> PackAsync(
        string inputPath,
        string outputPath,
        AmlogicPackOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Directory.Exists(inputPath))
        {
            return FirmwareOpResult.Fail("AMLogic pack input must be a directory.");
        }

        try
        {
            ValidatePackOptions(options);
            HashSet<string> verified = options.VerifiedEntries is null
                ? []
                : new(options.VerifiedEntries, StringComparer.OrdinalIgnoreCase);
            var sources = Directory.EnumerateFiles(inputPath, "*", SearchOption.TopDirectoryOnly)
                .Where(path => !IsExcludedInput(path))
                .Order(StringComparer.Ordinal)
                .Select(path => CreateFileSource(path, verified.Contains(Path.GetFileName(path))))
                .ToArray();
            if (sources.Length == 0)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic pack input contains no items."), FirmwareErrorCodes.UnsupportedFormat);
            }

            var unknownVerified = verified
                .Except(sources.Select(source => source.Name), StringComparer.OrdinalIgnoreCase).ToArray();
            if (unknownVerified.Length > 0)
            {
                throw new InvalidDataException($"AMLogic verified entries were not found: {string.Join(", ", unknownVerified)}.");
            }

            await WriteImageAsync(sources, outputPath, options, cancellationToken).ConfigureAwait(false);
            if (options.VerifyOutput)
            {
                var verification = await VerifyAsync(outputPath, verifyPartitionHashes: true, cancellationToken).ConfigureAwait(false);
                if (!verification.Success)
                {
                    throw new InvalidDataException(verification.Summary);
                }
            }

            return FirmwareOpResult.Ok(
                $"Packed {sources.Length} AMLogic items as v{(uint)options.Version} with {options.EffectiveAlignment}-byte alignment.",
                entries: sources.Select(source => source.Name).ToArray(),
                components: sources.Select(source => FirmwareComponent.Of(source.Name, source.Size)).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }

    /// <summary>Rewrites a verified AMLogic image under the target version, alignment and verified-entry choices.
    /// <para>按目标版本、对齐与 VERIFY 条目选择，重新写出一个已通过校验的 AMLogic 镜像。</para></summary>
    /// <param name="inputPath">Source image, fully parsed, CRC-32 checked and SHA-1 verified before anything is written. <para>源镜像；写出任何内容之前会完整解析并做 CRC-32 与 SHA-1 校验。</para></param>
    /// <param name="outputPath">Destination image written atomically; VERIFY records are regenerated for payload items whose sub type is covered in the source, and each item keeps its recorded file type. <para>原子写出的目标镜像；源中已被 VERIFY 记录覆盖的子类型会重新生成 VERIFY 记录，每个条目保留其记录的文件类型。</para></param>
    /// <param name="options">Target version and alignment; <c>Version</c> must be v1 or v2, and <c>Alignment</c> must be <c>0</c> or a non-zero multiple of four no larger than <c>4096</c>. <c>VerifiedEntries</c> and <c>VerifyOutput</c> are not consulted here — the regenerated VERIFY records follow the source image's own VERIFY items. <para>目标版本与对齐；<c>Version</c> 只能为 v1 或 v2，<c>Alignment</c> 只能为 <c>0</c> 或不大于 <c>4096</c> 的非零 4 的倍数。<c>VerifiedEntries</c> 与 <c>VerifyOutput</c> 在此不参与——重新生成的 VERIFY 记录跟随源镜像自身的 VERIFY 条目。</para></param>
    /// <param name="cancellationToken">Cancels parsing, verification and writing; cancellation is rethrown, never converted to a failure result. <para>取消解析、校验与写出；取消异常会重新抛出，绝不转换为失败结果。</para></param>
    /// <returns>On success, the converted item names with source and target version summary; on any validation or I/O error, a failure result carrying the exception message.
    /// <para>成功时返回转换后的条目名及源/目标版本摘要；校验或 I/O 出错时返回携带异常信息的失败结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public async Task<FirmwareOpResult> ConvertAsync(
        string inputPath,
        string outputPath,
        AmlogicPackOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            ValidatePackOptions(options);
            var image = await AmlogicImageParser.ParseAsync(inputPath, cancellationToken).ConfigureAwait(false);
            await AmlogicImageParser.VerifyAsync(inputPath, image, verifyPartitionHashes: true, cancellationToken).ConfigureAwait(false);
            var verifiedSubTypes = image.Items.Where(item => item.IsVerify)
                .Select(item => item.SubType).ToHashSet(StringComparer.Ordinal);
            var sources = image.Items.Where(item => !item.IsVerify)
                .Select(item => new AmlogicSource(inputPath, item.Offset, item.Size, item.MainType, item.SubType,
                    verifiedSubTypes.Contains(item.SubType), item.FileType))
                .ToArray();
            await WriteImageAsync(sources, outputPath, options, cancellationToken).ConfigureAwait(false);
            return FirmwareOpResult.Ok(
                $"Converted AMLogic v{(uint)image.Version} to v{(uint)options.Version} with {options.EffectiveAlignment}-byte alignment.",
                entries: sources.Select(source => source.Name).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }

    /// <summary>Runs the full image verification, including the per-item SHA-1 records.
    /// <para>执行完整镜像校验，包含每条目 SHA-1 记录。</para></summary>
    /// <param name="filePath">The AMLogic image to verify. <para>要校验的 AMLogic 镜像。</para></param>
    /// <param name="cancellationToken">Cancellation token forwarded to the two-flag overload. <para>传递给带开关重载的取消令牌。</para></param>
    /// <returns>The result of <c>VerifyAsync(filePath, verifyPartitionHashes: true, …)</c>. <para>即 <c>VerifyAsync(filePath, verifyPartitionHashes: true, …)</c> 的结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled. <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public Task<FirmwareOpResult> VerifyAsync(string filePath, CancellationToken cancellationToken = default)
        => VerifyAsync(filePath, verifyPartitionHashes: true, cancellationToken);

    /// <summary>Validates the AMLogic container geometry, CRC-32 and, on request, the VERIFY SHA-1 digests.
    /// <para>校验 AMLogic 容器的几何结构、CRC-32，并按要求校验 VERIFY SHA-1 摘要。</para></summary>
    /// <param name="filePath">The AMLogic image to verify. <para>要校验的 AMLogic 镜像。</para></param>
    /// <param name="verifyPartitionHashes">When <see langword="true"/>, each 48-byte VERIFY item must identify exactly one payload item and its <c>sha1sum</c> digest must match the payload bytes. <para>为 <see langword="true"/> 时，每个 48 字节的 VERIFY 条目必须恰好对应一个负载条目，且其 <c>sha1sum</c> 摘要必须与负载字节匹配。</para></param>
    /// <param name="cancellationToken">Cancels between and during table, CRC and hash passes; cancellation is rethrown, never converted to a failure result. <para>在表、CRC 与哈希各遍之间及期间取消；取消异常会重新抛出，绝不转换为失败结果。</para></param>
    /// <returns>On success, a summary naming the version and item count; on a size, magic, alignment, overlap, bounds, CRC or SHA-1 mismatch, a failure result carrying the exception message.
    /// <para>成功时返回注明版本与条目数的摘要；长度、魔数、对齐、重叠、边界、CRC 或 SHA-1 不匹配时返回携带异常信息的失败结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public async Task<FirmwareOpResult> VerifyAsync(
        string filePath,
        bool verifyPartitionHashes,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var image = await AmlogicImageParser.ParseAsync(filePath, cancellationToken).ConfigureAwait(false);
            await AmlogicImageParser.VerifyAsync(filePath, image, verifyPartitionHashes, cancellationToken).ConfigureAwait(false);
            var hashSummary = verifyPartitionHashes ? " and partition SHA-1 records" : string.Empty;
            return FirmwareOpResult.Ok($"AMLogic v{(uint)image.Version} CRC{hashSummary} verified for {image.Items.Count} items.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }

    void IRepackMetadataProvider.ConfigureRepackMetadata(RepackMetadata metadata, string sourcePath, string outputDirectory)
    {
        metadata.CanPackDirectory = true;
        metadata.PackingNotes = " Inspect and edit packingOptions: Version (1 or 2), Alignment (0 for the version default, otherwise a multiple of 4 up to 4096) and VerifiedEntries (comma-separated sub.main names whose SHA-1 records are regenerated). Input files must keep their sub.main names; image.cfg and metadata files are excluded. Backup identities and UBI/UBIFS item types are not reconstructed by a directory repack.";
        var image = AmlogicImageParser.Parse(sourcePath);
        metadata.PackingOptions[VersionOption] = ((uint)image.Version).ToString(CultureInfo.InvariantCulture);
        metadata.PackingOptions[AlignmentOption] = image.Alignment.ToString(CultureInfo.InvariantCulture);
        var verifiedSubTypes = image.Items.Where(item => item.IsVerify)
            .Select(item => item.SubType).ToHashSet(StringComparer.Ordinal);
        var verifiedNames = image.Items
            .Where(item => !item.IsVerify && verifiedSubTypes.Contains(item.SubType))
            .Select(item => item.Name).ToArray();
        metadata.PackingOptions[VerifiedEntriesOption] = string.Join(',', verifiedNames);
    }

    bool IRepackMetadataProvider.SupportsMetadataOnlyUnpack => true;

    private static void AppendEntryFacts(AmlogicImage image, Dictionary<string, string> metadata)
    {
        var limit = Math.Min(image.Items.Count, MaximumMetadataEntries);
        for (var index = 0; index < limit; index++)
        {
            var item = image.Items[index];
            var prefix = $"Entry[{index}].";
            metadata[prefix + "SubType"] = item.SubType;
            metadata[prefix + "MainType"] = item.MainType;
            metadata[prefix + "FileType"] = $"0x{item.FileType:X}";
            metadata[prefix + "Offset"] = item.Offset.ToString(CultureInfo.InvariantCulture);
            metadata[prefix + "SizeBytes"] = item.Size.ToString(CultureInfo.InvariantCulture);
            metadata[prefix + "IsVerifyRecord"] = item.IsVerify.ToString();
            metadata[prefix + "HasVerifyRecord"] = item.HasVerifyRecord.ToString();
            metadata[prefix + "VerifyFlag"] = item.VerifyFlag.ToString(CultureInfo.InvariantCulture);
            if (item.IsBackup)
            {
                metadata[prefix + "BackupItemId"] = item.BackupId.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (limit < image.Items.Count)
        {
            metadata["EntryFactsTruncated"] = bool.TrueString;
        }
    }

    private static AmlogicPackOptions ResolveRecordedOptions(string inputPath)
    {
        RepackMetadata? recorded;
        try
        {
            recorded = RepackMetadata.Read(inputPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new AmlogicPackOptions();
        }

        if (recorded is null || !string.Equals(recorded.FormatName, "AMLogic ampack", StringComparison.Ordinal))
        {
            return new AmlogicPackOptions();
        }

        var options = new Dictionary<string, string>(recorded.PackingOptions, StringComparer.Ordinal);
        if (RepackMetadata.PackingOverrides is { } overrides)
        {
            foreach (var pair in overrides)
            {
                options[pair.Key] = pair.Value;
            }
        }

        var version = options.TryGetValue(VersionOption, out var versionText)
            && uint.TryParse(versionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedVersion)
            && parsedVersion == (uint)AmlogicImageVersion.V1
            ? AmlogicImageVersion.V1
            : AmlogicImageVersion.V2;
        var alignment = options.TryGetValue(AlignmentOption, out var alignmentText)
            && uint.TryParse(alignmentText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedAlignment)
            && parsedAlignment != 0
            && parsedAlignment % 4 == 0
            && parsedAlignment <= AmlogicImageLayout.MaximumAlignment
            ? parsedAlignment
            : 0u;
        IReadOnlyCollection<string>? verified = options.TryGetValue(VerifiedEntriesOption, out var verifiedText)
            ? verifiedText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : null;
        return new AmlogicPackOptions
        {
            Version = version,
            Alignment = alignment,
            VerifiedEntries = verified,
        };
    }

    private static bool IsExcludedInput(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("image.cfg", StringComparison.OrdinalIgnoreCase) || RepackMetadata.IsMetadataFile(path);
    }

    private static AmlogicSource CreateFileSource(string path, bool verify)
    {
        var name = Path.GetFileName(path);
        var separator = name.LastIndexOf('.');
        if (separator <= 0 || separator == name.Length - 1)
        {
            throw new InvalidDataException($"AMLogic item '{name}' must use sub.main naming.");
        }

        return new AmlogicSource(path, 0, new FileInfo(path).Length, name[(separator + 1)..], name[..separator],
            verify, DetectFileType(path));
    }

    private static uint DetectFileType(string path)
    {
        Span<byte> magic = stackalloc byte[4];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var read = stream.Read(magic);
        return read == magic.Length && BinaryPrimitives.ReadUInt32LittleEndian(magic) == SparseFormat.SparseHeaderMagic
            ? SparseFileType
            : NormalFileType;
    }

    private static readonly uint NormalFileType = 0;
    private static readonly uint SparseFileType = 0xFE;

    private static void ValidateSource(AmlogicSource source, AmlogicImageVersion version)
    {
        if (source.Size < 0 || source.Size > AmlogicImageLayout.MaximumItemBytes)
        {
            throw new InvalidDataException($"AMLogic item '{source.Name}' exceeds the size limit.");
        }

        var capacity = AmlogicImageLayout.GetTypeLength(version);
        AmlogicImageParser.ValidateName(source.MainType, capacity, "main type");
        AmlogicImageParser.ValidateName(source.SubType, capacity, "sub type");
    }

    private static void ValidatePackOptions(AmlogicPackOptions options)
    {
        if (options.Version is not AmlogicImageVersion.V1 and not AmlogicImageVersion.V2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "AMLogic version must be v1 or v2.");
        }

        if (options.Alignment != 0
            && (options.Alignment % 4 != 0 || options.Alignment > AmlogicImageLayout.MaximumAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                "AMLogic alignment must be 0 or a non-zero multiple of 4 no larger than 4096 bytes.");
        }
    }

    private static async Task WriteImageAsync(
        IReadOnlyList<AmlogicSource> sources,
        string outputPath,
        AmlogicPackOptions options,
        CancellationToken cancellationToken)
    {
        if (sources.Count == 0 || sources.Count > AmlogicImageLayout.MaximumItems)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic input item count is outside the limit."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var verifyCount = sources.Count(source => source.Verify);
        var itemCount = checked(sources.Count + verifyCount);
        if (itemCount > AmlogicImageLayout.MaximumItems)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic input item count is outside the limit after VERIFY records are added."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var version = options.Version;
        var alignment = options.EffectiveAlignment;
        var recordSize = AmlogicImageLayout.GetItemRecordSize(version);
        var position = AmlogicImageLayout.Align(AmlogicImageLayout.ItemTableOffset + (long)itemCount * recordSize, alignment);
        var planned = new List<PlannedItem>(itemCount);
        foreach (var source in sources)
        {
            ValidateSource(source, version);
            position = AmlogicImageLayout.Align(position, alignment);
            var payloadVerifyFlag = version == AmlogicImageVersion.V2 && source.Verify ? 1u : 0u;
            planned.Add(new PlannedItem(source, position, source.Size, false, payloadVerifyFlag, source.FileType));
            position = checked(position + source.Size);
            if (source.Verify)
            {
                planned.Add(new PlannedItem(source, position, AmlogicImageLayout.VerifyRecordSize, true,
                    version == AmlogicImageVersion.V1 ? 1u : 0u, 0));
                position = checked(position + AmlogicImageLayout.VerifyRecordSize);
            }
        }

        var imageLength = position;
        var crcState = new Crc32State();
        await FileExtraction.WriteAtomicAsync(outputPath, async output =>
        {
            var header = new byte[AmlogicImageLayout.HeaderSize];
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderVersionOffset), (uint)version);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderMagicOffset), AmlogicImageLayout.Magic);
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderLengthOffset), checked((ulong)imageLength));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderAlignmentOffset), alignment);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderItemCountOffset), checked((uint)itemCount));
            await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            crcState.Append(header.AsSpan(AmlogicImageLayout.CrcCoveredOffset));

            for (var index = 0; index < planned.Count; index++)
            {
                var record = CreateItemRecord(version, planned[index], index);
                await output.WriteAsync(record, cancellationToken).ConfigureAwait(false);
                crcState.Append(record);
            }

            var cursor = checked(AmlogicImageLayout.ItemTableOffset + (long)planned.Count * recordSize);
            var hashes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var item in planned)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item.Offset > cursor)
                {
                    var gap = checked((int)(item.Offset - cursor));
                    await output.WriteAsync(ZeroChunk.AsMemory(0, gap), cancellationToken).ConfigureAwait(false);
                    crcState.Append(ZeroChunk.AsSpan(0, gap));
                    cursor = item.Offset;
                }

                if (item.IsVerify)
                {
                    var digest = hashes[item.Source.SubType];
                    var text = Encoding.ASCII.GetBytes($"sha1sum {Convert.ToHexStringLower(digest)}");
                    var record = new byte[AmlogicImageLayout.VerifyRecordSize];
                    text.CopyTo(record, 0);
                    await output.WriteAsync(record, cancellationToken).ConfigureAwait(false);
                    crcState.Append(record);
                    cursor = checked(cursor + record.Length);
                    continue;
                }

                await using var input = new FileStream(item.Source.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                input.Position = item.Source.SourceOffset;
                using var sha1 = item.Source.Verify ? Sha1.CreateAccumulator() : null;
                await CopyWithCrcAsync(input, output, item.Size, sha1, crcState, cancellationToken).ConfigureAwait(false);
                cursor = checked(cursor + item.Size);
                if (sha1 is not null)
                {
                    hashes[item.Source.SubType] = sha1.GetHashAndReset();
                }
            }

            if (cursor != imageLength)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic image layout does not account for the full image length."), FirmwareErrorCodes.UnsupportedFormat);
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            output.Position = 0;
            var crcBytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(crcBytes, crcState.Value);
            await output.WriteAsync(crcBytes, cancellationToken).ConfigureAwait(false);
        }, overwrite: true, cancellationToken).ConfigureAwait(false);
    }

    private static byte[] CreateItemRecord(AmlogicImageVersion version, PlannedItem item, int id)
    {
        var typeLength = AmlogicImageLayout.GetTypeLength(version);
        var record = new byte[AmlogicImageLayout.GetItemRecordSize(version)];
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(AmlogicImageLayout.ItemIdOffset), checked((uint)id));
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(AmlogicImageLayout.ItemFileTypeOffset), item.FileType);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(AmlogicImageLayout.ItemOffsetOffset), checked((ulong)item.Offset));
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(AmlogicImageLayout.ItemSizeOffset), checked((ulong)item.Size));
        WriteName(record.AsSpan(AmlogicImageLayout.ItemMainTypeOffset, typeLength), item.IsVerify ? "VERIFY" : item.Source.MainType);
        WriteName(record.AsSpan(AmlogicImageLayout.ItemMainTypeOffset + typeLength, typeLength), item.Source.SubType);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(AmlogicImageLayout.GetVerifyOffset(version)), item.VerifyFlag);
        return record;
    }

    private static void WriteName(Span<byte> destination, string value)
    {
        destination.Clear();
        var count = Encoding.UTF8.GetBytes(value, destination);
        if (count >= destination.Length)
        {
            throw new InvalidDataException($"AMLogic type name '{value}' is too long.");
        }
    }

    private static readonly byte[] ZeroChunk = new byte[128 * 1024];

    private sealed class Crc32State
    {
        public uint Value { get; private set; } = AmlogicImageLayout.CrcSeed;

        public void Append(ReadOnlySpan<byte> data) => Value = Crc32Register.Compute(data, Value);
    }

    private static async Task CopyWithCrcAsync(Stream input, Stream output, long length, DigestAccumulator? hash,
        Crc32State crcState, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (length > 0)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("AMLogic item data is truncated.");
                }

                hash?.Append(buffer.AsSpan(0, read));
                crcState.Append(buffer.AsSpan(0, read));
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                length -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static readonly SearchValues<char> ForbiddenEntryNameChars =
        SearchValues.Create(['\0', '/', '\\', ':', '*', '?', '"', '<', '>', '|']);

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static string ResolveOutputPath(string outputDirectory, string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName) || entryName.AsSpan().ContainsAny(ForbiddenEntryNameChars))
        {
            throw new InvalidDataException($"AMLogic entry name '{entryName}' is not a safe file name.");
        }

        if (entryName.Any(char.IsControl) || entryName[0] is ' ' or '.' || entryName[^1] is ' ' or '.')
        {
            throw new InvalidDataException($"AMLogic entry name '{entryName}' is not a safe file name.");
        }

        var stem = entryName.Split('.')[0];
        if (ReservedDeviceNames.Contains(stem))
        {
            throw new InvalidDataException($"AMLogic entry name '{entryName}' is a reserved device name.");
        }

        return FileExtraction.ResolvePath(outputDirectory, entryName);
    }

    private sealed record AmlogicSource(string Path, long SourceOffset, long Size, string MainType, string SubType,
        bool Verify, uint FileType)
    {
        public string Name => $"{SubType}.{MainType}";
    }

    private sealed record PlannedItem(AmlogicSource Source, long Offset, long Size, bool IsVerify, uint VerifyFlag,
        uint FileType);
}