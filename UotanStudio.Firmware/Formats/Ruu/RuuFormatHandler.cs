using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Paths;

namespace UotanStudio.Firmware.Formats.Ruu;

/// <summary>
/// Detection, metadata reading and unpacking for HTC RUU ROM ZIP containers.
/// <para>HTC RUU ROM ZIP 容器的检测、元数据读取与解包入口。</para>
/// </summary>
internal sealed class RuuFormatHandler : IReadonlyFormatHandler
{
    /// <summary>Maximum number of inner ZIP entries listed by a metadata read.
    /// <para>元数据读取最多列出的内层 ZIP 条目数。</para></summary>
    private const int MaximumListedEntries = 4096;

    /// <summary>Largest payload staged into the temporary directory for listing; a bigger container keeps its
    /// metadata but reports no entry list. <para>为列条目而暂存到临时目录的最大负载；更大的容器只保留元数据，
    /// 不列出条目。</para></summary>
    private const long MaximumStagedPayloadBytes = 8L * 1024 * 1024 * 1024;

    /// <summary>Display name and registration key.</summary>
    /// <para>显示名称与注册键。</para>
    public string FormatName => "HTC RUU ROM Package";

    /// <summary>Extensions claimed before content inspection.</summary>
    /// <para>内容检查前声明认领的扩展名。</para>
    public IReadOnlyList<string> FileExtensions => ["ruu"];

    /// <summary>
    /// Accepts files carrying the Htc@egi$ header, the LaR@eZip header, or a ZIP magic at offset
    /// zero or after the 0x100 InstallShield signature prefix.
    /// <para>接受带 Htc@egi$ 头、LaR@eZip 头，或在偏移 0/0x100 签名前缀后带 ZIP 魔数的文件。</para>
    /// </summary>
    /// <param name="filePath">Candidate path.<para>候选路径。</para></param>
    /// <returns>True when this handler accepts the file.<para>接受该文件时为真。</para></returns>
    public bool CanHandle(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var header = RuuFormat.ReadHeader(stream);
            if (header is null)
            {
                return false;
            }

            // A ZIP at offset zero is accepted only for the .ruu extension: every firmware ZIP would otherwise
            // be claimed as an HTC container, hiding the format that actually owns it.
            return header.Kind != RuuContainerKind.PlainZip
                || Path.GetExtension(filePath).Equals(".ruu", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Reads container metadata and, for a ZIP-backed container, its inner ZIP entry names without
    /// extracting any payload.</summary>
    /// <para>读取容器元数据；ZIP 承载的容器同时列出内层 ZIP 条目名，不提取任何负载。</para>
    /// <param name="filePath">Container path.<para>容器路径。</para></param>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>Result carrying kind, offset, key fields and the bounded inner ZIP entry names; a plain or
    /// signature-prefixed ZIP is listed directly, an encrypted payload is decrypted into a temporary file under
    /// the host temp root and listed there, and a multi-volume <c>LaR@eZip</c> container reports no entries with
    /// the reason in its metadata.</returns>
    public async Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            var header = RuuFormat.ReadHeader(stream);
            if (header is null)
            {
                return FirmwareOpResult.Fail("Not an HTC RUU ROM container.");
            }

            var metadata = new Dictionary<string, string>
            {
                ["ContainerKind"] = header.Kind.ToString(),
                ["HeaderOffset"] = $"0x{header.HeaderOffset:X}",
                ["RangeCount"] = header.Ranges.Count.ToString()
            };
            if (header.Kind == RuuContainerKind.EncryptedZip)
            {
                metadata["KeymapIndex"] = $"0x{header.KeymapIndex:X}";
                metadata["Chunks"] = $"0x{header.Chunks:X}";
                metadata["ChunkSize"] = RuuFormat.ChunkSize((byte)header.Chunks).ToString();
                metadata["Mainver"] = header.Mainver;
            }

            List<string> entries;
            switch (header.Kind)
            {
                case RuuContainerKind.LargeZip:
                    entries = [];
                    metadata["EntryListing"] =
                        "LaR@eZip multi-volume containers expose no inner ZIP listing; extract the member ROM ZIP first.";
                    break;
                case RuuContainerKind.PlainZip:
                    entries = ListZipEntries(filePath, metadata, cancellationToken);
                    break;
                default:
                    entries = await ListStagedZipEntriesAsync(header, stream, metadata, cancellationToken)
                        .ConfigureAwait(false);
                    break;
            }

            metadata["EntryCount"] = entries.Count.ToString();
            return FirmwareOpResult.Ok(
                $"HTC RUU {header.Kind} (header at 0x{header.HeaderOffset:X})",
                entries: entries,
                metadata: metadata);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException or UnauthorizedAccessException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    /// <summary>
    /// Lists the file entries of one ZIP archive in bounded, cancellable order, recording in
    /// <paramref name="metadata"/> when the list was cut off at the per-read bound.
    /// <para>以有界、可取消的顺序列出一个 ZIP 归档的文件条目，并在列表触及单次读取上限时写入
    /// <paramref name="metadata"/>。</para>
    /// </summary>
    /// <param name="archivePath">ZIP archive to open read-only. <para>只读打开的 ZIP 归档。</para></param>
    /// <param name="metadata">Result metadata that receives the truncation note. <para>接收截断说明的结果元数据。</para></param>
    /// <param name="cancellationToken">Cancellation token checked between entries. <para>条目之间检查的取消令牌。</para></param>
    /// <returns>The listed entry names, excluding directory entries. <para>已列出的条目名，不含目录条目。</para></returns>
    private static List<string> ListZipEntries(string archivePath, IDictionary<string, string> metadata,
        CancellationToken cancellationToken)
    {
        var entries = new List<string>();
        using var archive = ZipContainer.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            if (entries.Count >= MaximumListedEntries)
            {
                metadata["EntryListing"] = $"The listing is truncated to the first {MaximumListedEntries} entries.";
                break;
            }

            entries.Add(entry.FullName);
        }

        return entries;
    }

    /// <summary>
    /// Materializes the ROM ZIP of a signature-prefixed or encrypted container into the host temp root, lists its
    /// entries and removes the staged directory again; the encrypted path needs a published key, and a container
    /// without one keeps its metadata but reports no entries.
    /// <para>把带签名前缀或加密的容器的 ROM ZIP 落到主机临时根下，列出其条目后再次删除暂存目录；加密路径需要
    /// 已公布的密钥，找不到密钥的容器只保留元数据并报告没有条目。</para>
    /// </summary>
    /// <param name="header">Parsed container header. <para>已解析的容器头。</para></param>
    /// <param name="input">Container stream positioned by this method. <para>由本方法定位的容器流。</para></param>
    /// <param name="metadata">Result metadata that receives the listing note. <para>接收列表说明的结果元数据。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The listed entry names. <para>已列出的条目名。</para></returns>
    private static async Task<List<string>> ListStagedZipEntriesAsync(RuuHeader header, FileStream input,
        IDictionary<string, string> metadata, CancellationToken cancellationToken)
    {
        var payloadStart = header.Kind == RuuContainerKind.SignedZip
            ? header.HeaderOffset + RuuFormat.SignaturePrefixLength
            : header.HeaderOffset;
        var payloadLength = input.Length - payloadStart;
        RuuFormat.ValidateRange(payloadStart, payloadLength, input.Length, "RUU payload");
        if (payloadLength > MaximumStagedPayloadBytes)
        {
            metadata["EntryListing"] =
                $"The payload exceeds the {MaximumStagedPayloadBytes}-byte listing budget, so no entries are listed.";
            return [];
        }

        var stage = Path.Combine(PathRoots.TempRoot, $"uotan-ruu-meta-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            var payloadPath = Path.Combine(stage, "rom.zip");
            if (header.Kind == RuuContainerKind.EncryptedZip)
            {
                var dataOffset = payloadStart + RuuFormat.HeaderLength;
                var encryptedLength = payloadLength - RuuFormat.HeaderLength;
                RuuFormat.ValidateRange(dataOffset, encryptedLength, input.Length, "RUU encrypted payload");
                var keys = RuuFormat.FindKeys(input, dataOffset, (byte)header.Chunks, RuuKeydata.Length / 0x60);
                if (keys is null)
                {
                    metadata["EntryListing"] =
                        "No published RUU key matched the encrypted payload, so no entries are listed.";
                    return [];
                }

                input.Position = dataOffset;
                await using var decrypted = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 81920, FileOptions.Asynchronous);
                RuuFormat.Decrypt(input, decrypted, encryptedLength, (byte)header.Chunks, keys, null,
                    cancellationToken);
                await decrypted.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                input.Position = payloadStart;
                await using var plain = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 81920, FileOptions.Asynchronous);
                await input.CopyToAsync(plain, cancellationToken).ConfigureAwait(false);
            }

            return ListZipEntries(payloadPath, metadata, cancellationToken);
        }
        finally
        {
            try
            {
                Directory.Delete(stage, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Decrypts when needed and extracts every ZIP entry into the output directory.</summary>
    /// <para>按需解密并将全部 ZIP 条目提取到输出目录。</para>
    /// <param name="filePath">Container path; never modified.<para>容器路径；不会被修改。</para></param>
    /// <param name="outputDirectory">Destination directory.<para>目标目录。</para></param>
    /// <param name="options">Extraction limits, selection and overwrite policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result listing written files and total bytes.</returns>
    public async Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
        UnpackOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new UnpackOptions();
        var selected = options.CreateSelectedEntrySet();
        var maximumOutputBytes = options.MaximumOutputBytes;
        var written = new List<string>();
        var components = new List<FirmwareComponent>();
        long totalBytes = 0;
        var stage = Path.Combine(PathRoots.TempRoot, $"uotan-ruu-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);

        try
        {
            await using var input = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            var header = RuuFormat.ReadHeader(input);
            if (header is null)
            {
                return FirmwareOpResult.Fail("Not an HTC RUU ROM container.");
            }

            if (header.Kind == RuuContainerKind.LargeZip)
            {
                return FirmwareOpResult.Fail("LaR@eZip multi-volume containers are not supported for unpacking; extract the member ROM ZIP first.");
            }

            var payloadStart = header.Kind == RuuContainerKind.SignedZip
                ? header.HeaderOffset + RuuFormat.SignaturePrefixLength
                : header.HeaderOffset;
            var payloadLength = input.Length - payloadStart;
            RuuFormat.ValidateRange(payloadStart, payloadLength, input.Length, "RUU payload");
            var payloadPath = Path.Combine(stage, "rom.zip");

            if (header.Kind == RuuContainerKind.EncryptedZip)
            {
                var dataOffset = payloadStart + RuuFormat.HeaderLength;
                var encryptedLength = payloadLength - RuuFormat.HeaderLength;
                RuuFormat.ValidateRange(dataOffset, encryptedLength, input.Length, "RUU encrypted payload");
                var keys = RuuFormat.FindKeys(input, dataOffset, (byte)header.Chunks, RuuKeydata.Length / 0x60);
                if (keys is null)
                {
                    return FirmwareOpResult.Fail("No published RUU key matched the encrypted payload; the device may be unsupported.");
                }

                input.Position = dataOffset;
                await using var decrypted = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
                RuuFormat.Decrypt(input, decrypted, encryptedLength, (byte)header.Chunks, keys,
                    null, cancellationToken);
                await decrypted.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                input.Position = payloadStart;
                await using var plain = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
                await input.CopyToAsync(plain, cancellationToken).ConfigureAwait(false);
            }

            await using (var archive = ZipContainer.OpenRead(payloadPath))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
                    {
                        FileExtraction.ResolvePath(outputDirectory, entry.FullName);
                        continue;
                    }

                    if (selected is not null && !selected.Contains(entry.FullName))
                    {
                        continue;
                    }

                    var target = FileExtraction.ResolvePath(outputDirectory, entry.FullName);
                    var length = entry.Length;
                    if (length < 0 || length > maximumOutputBytes - totalBytes)
                    {
                        throw new InvalidDataException(
                            $"RUU entry '{entry.FullName}' exceeds the remaining output budget ({maximumOutputBytes - totalBytes} bytes left).");
                    }

                    await FileExtraction.WriteAtomicAsync(target, output =>
                    {
                        ZipContainer.CopyEntryTo(entry, output, length, cancellationToken);
                        return Task.CompletedTask;
                    }, options.Overwrite, cancellationToken).ConfigureAwait(false);

                    totalBytes += length;
                    written.Add(entry.FullName);
                    components.Add(FirmwareComponent.Of(entry.FullName, length));
                    options.Progress?.Report(archive.Entries.Count == 0 ? 100 : written.Count * 100.0 / archive.Entries.Count, entry.FullName);
                }
            }

            return FirmwareOpResult.Ok(
                $"RUU unpacked to {outputDirectory} ({written.Count} files, {totalBytes} bytes)",
                entries: written, components: components);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException or UnauthorizedAccessException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
        finally
        {
            try
            {
                Directory.Delete(stage, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}