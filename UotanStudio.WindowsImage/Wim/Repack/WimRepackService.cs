using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UotanStudio.Core.IO;
using UotanStudio.Hash.Digests;

namespace UotanStudio.WindowsImage.Wim.Repack;

/// <summary>
/// Captures verified WIM resources and writes deduplicated, uncompressed WIM containers with atomic replacement.
/// <para>捕获经过校验的 WIM 资源，并以原子替换方式写入去重后的未压缩 WIM 容器。</para>
/// </summary>
/// <remarks>
/// Compressed input resources are read through the existing <see cref="WimContainer"/> reader, including its supported
/// chunk framing. Compressed output, solid resources, split containers and ESD solid chunks are rejected explicitly.
/// <para>压缩输入资源通过现有 <see cref="WimContainer"/> 读取器（含其支持的块 framing）读取。压缩输出、solid 资源、
/// 分片容器与 ESD solid chunk 会被显式拒绝。</para>
/// </remarks>
public static class WimRepackService
{
    private const int HeaderSize = 208;
    private const int FileHeaderSize = 512;
    private const int ResourceEntrySize = 50;
    private const int BufferSize = 64 * 1024;
    private const int MaxManifestCharacters = 4 * 1024 * 1024;
    private const byte MetadataFlag = 0x02;
    private const byte CompressedFlag = 0x04;
    private const byte SolidFlag = 0x10;
    private const uint HeaderCompressionFlag = 0x00000002;
    private const uint HeaderWriteInProgressFlag = 0x00000040;
    private const uint HeaderResourceOnlyFlag = 0x00000010;
    private const uint HeaderMetadataOnlyFlag = 0x00000020;
    private const uint HeaderCompressionFormatMask = 0x000F0000;
    private const uint HeaderFlagsToClear = HeaderCompressionFlag | HeaderWriteInProgressFlag | HeaderResourceOnlyFlag | HeaderMetadataOnlyFlag | HeaderCompressionFormatMask;

    /// <summary>
    /// Reads and verifies every resource of one WIM, then writes a deduplicated uncompressed copy to the destination.
    /// <para>读取并校验一个 WIM 的每个资源，然后把去重后的未压缩副本写入目标路径。</para>
    /// </summary>
    /// <param name="sourcePath">The source WIM path. <para>源 WIM 路径。</para></param>
    /// <param name="destinationPath">The destination WIM path. <para>目标 WIM 路径。</para></param>
    /// <param name="options">Bounds and image selection; <see langword="null"/> uses defaults. <para>边界与映像选择；<see langword="null"/> 表示使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels reading, writing and verification. <para>取消读取、写入与校验。</para></param>
    /// <returns>The final output geometry. <para>最终输出的几何信息。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>. <para>必需参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">The requested form is unsupported. <para>请求的形态不受支持。</para></exception>
    /// <exception cref="InvalidDataException">A source resource is corrupt or has a wrong hash. <para>源资源损坏或哈希不符。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    public static async Task<WimRepackResult> RepackAsync(string sourcePath, string destinationPath, WimRepackOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        return await RepackCoreAsync([sourcePath], destinationPath, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and verifies several WIMs and writes one combined, deduplicated uncompressed WIM.
    /// <para>读取并校验多个 WIM，然后写出一个合并、去重后的未压缩 WIM。</para>
    /// </summary>
    /// <param name="sourcePaths">The source WIM paths in manifest order. <para>按清单顺序排列的源 WIM 路径。</para></param>
    /// <param name="destinationPath">The destination WIM path. <para>目标 WIM 路径。</para></param>
    /// <param name="options">Bounds and image selection; <see langword="null"/> uses defaults. <para>边界与映像选择；<see langword="null"/> 表示使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels reading, writing and verification. <para>取消读取、写入与校验。</para></param>
    /// <returns>The final output geometry. <para>最终输出的几何信息。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>. <para>必需参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">The requested form is unsupported. <para>请求的形态不受支持。</para></exception>
    /// <exception cref="InvalidDataException">A source resource is corrupt or has a wrong hash. <para>源资源损坏或哈希不符。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    public static async Task<WimRepackResult> MergeAsync(IReadOnlyList<string> sourcePaths, string destinationPath, WimRepackOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return await RepackCoreAsync(sourcePaths, destinationPath, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Captures verified resource layouts from one or more WIMs without writing an output file.
    /// <para>从一个或多个 WIM 捕获经过校验的资源布局，且不写输出文件。</para>
    /// </summary>
    /// <param name="sourcePaths">The source WIM paths in manifest order. <para>按清单顺序排列的源 WIM 路径。</para></param>
    /// <param name="options">Bounds and image selection; <see langword="null"/> uses defaults. <para>边界与映像选择；<see langword="null"/> 表示使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels reading and verification. <para>取消读取与校验。</para></param>
    /// <returns>A plan containing the output geometry and deduplicated resources. <para>包含输出几何与去重资源的计划。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>. <para>必需参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">The requested form is unsupported. <para>请求的形态不受支持。</para></exception>
    /// <exception cref="InvalidDataException">A source resource is corrupt or has a wrong hash. <para>源资源损坏或哈希不符。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    public static async Task<WimCapturePlan> CaptureAsync(IReadOnlyList<string> sourcePaths, WimRepackOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        var settings = ValidateOptions(options, sourcePaths.Count);
        return await CaptureCoreAsync(sourcePaths, settings, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a captured WIM plan to a temporary file in the destination directory and replaces the destination atomically.
    /// <para>把捕获的 WIM 计划写入目标目录中的临时文件，并以原子方式替换目标文件。</para>
    /// </summary>
    /// <param name="plan">A plan returned by <see cref="CaptureAsync"/>. <para>由 <see cref="CaptureAsync"/> 返回的计划。</para></param>
    /// <param name="destinationPath">The destination WIM path. <para>目标 WIM 路径。</para></param>
    /// <param name="options">Write-time bounds; <see langword="null"/> uses defaults. <para>写入期边界；<see langword="null"/> 表示使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels writing and verification. <para>取消写入与校验。</para></param>
    /// <returns>The final output geometry. <para>最终输出的几何信息。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>. <para>必需参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">The requested form is unsupported. <para>请求的形态不受支持。</para></exception>
    /// <exception cref="IOException">The destination could not be replaced. <para>无法替换目标文件。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    public static async Task<WimRepackResult> WriteAsync(WimCapturePlan plan, string destinationPath, WimRepackOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(destinationPath);
        var settings = ValidateOptions(options, plan.SourcePaths.Count);
        if ((plan.OutputCompression != WimOutputCompression.None) || (settings.OutputCompression != WimOutputCompression.None))
        {
            throw new NotSupportedException("Compressed WIM output is not available; use WimOutputCompression.None.");
        }

        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("The WIM destination directory does not exist.");
        }

        var suffix = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var fileName = Path.GetFileName(fullPath);
        var tempPath = Path.Combine(directory, $".{fileName}.{suffix}.tmp");
        var backupPath = Path.Combine(directory, $".{fileName}.{suffix}.bak");
        var hasBackup = false;
        try
        {
            if (File.Exists(fullPath))
            {
                await CopyFileAsync(fullPath, backupPath, cancellationToken).ConfigureAwait(false);
                hasBackup = true;
            }

            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            {
                await output.WriteAsync(BuildHeader(plan), cancellationToken).ConfigureAwait(false);
                await output.WriteAsync(BuildResourceTable(plan), cancellationToken).ConfigureAwait(false);
                await output.WriteAsync(plan.XmlBytes, cancellationToken).ConfigureAwait(false);
                await PadToAsync(output, plan.DataOffset, cancellationToken).ConfigureAwait(false);
                await WriteResourcesAsync(plan, output, cancellationToken).ConfigureAwait(false);
                await PadToAsync(output, plan.OutputLength, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }

            if (settings.VerifyOutput)
            {
                await VerifyOutputAsync(tempPath, plan, cancellationToken).ConfigureAwait(false);
            }

            AtomicPublish.Publish(tempPath, fullPath);
            return new WimRepackResult
            {
                OutputPath = fullPath,
                InputResourceCount = checked((int)plan.InputResourceCount),
                OutputResourceCount = plan.Resources.Count,
                ImageCount = plan.ImageCount,
                BootIndex = plan.BootIndex,
                OutputLength = plan.OutputLength,
            };
        }
        catch
        {
            TryDelete(tempPath);
            if (hasBackup)
            {
                TryRestore(backupPath, fullPath);
            }

            throw;
        }
        finally
        {
            TryDelete(backupPath);
        }
    }

    private static async Task<WimRepackResult> RepackCoreAsync(IReadOnlyList<string> sourcePaths, string destinationPath, WimRepackOptions? options, CancellationToken cancellationToken)
    {
        var settings = ValidateOptions(options, sourcePaths.Count);
        var plan = await CaptureCoreAsync(sourcePaths, settings, cancellationToken).ConfigureAwait(false);
        return await WriteAsync(plan, destinationPath, settings, cancellationToken).ConfigureAwait(false);
    }

    private static WimRepackOptions ValidateOptions(WimRepackOptions? options, int sourceCount)
    {
        var settings = options ?? new WimRepackOptions();
        if (settings.OutputCompression != WimOutputCompression.None)
        {
            throw new NotSupportedException("Compressed WIM output is not available; use WimOutputCompression.None.");
        }

        if ((sourceCount < 1) || (settings.BootSourceIndex < 0) || (settings.BootSourceIndex >= sourceCount))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "At least one source is required and BootSourceIndex must name one of them.");
        }

        if ((settings.MaxResourceBytes <= 0) || (settings.MaxResourceEntries <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Resource bounds must be positive.");
        }

        return settings;
    }

    private static async Task<WimCapturePlan> CaptureCoreAsync(IReadOnlyList<string> sourcePaths, WimRepackOptions options, CancellationToken cancellationToken)
    {
        List<SourceSnapshot> snapshots = [];
        try
        {
            for (var sourceIndex = 0; sourceIndex < sourcePaths.Count; sourceIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rawPath = sourcePaths[sourceIndex];
                ArgumentException.ThrowIfNullOrWhiteSpace(rawPath);
                var path = Path.GetFullPath(rawPath);
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (file.Length < FileHeaderSize)
                {
                    throw new InvalidDataException("The WIM source is shorter than its fixed header.");
                }

                var rawHeader = new byte[FileHeaderSize];
                file.ReadExactly(rawHeader);
                if (!rawHeader.AsSpan(0, 5).SequenceEqual("MSWIM"u8))
                {
                    throw new InvalidDataException("The WIM signature is invalid.");
                }

                var partNumber = BinaryPrimitives.ReadUInt16LittleEndian(rawHeader.AsSpan(40, 2));
                var totalParts = BinaryPrimitives.ReadUInt16LittleEndian(rawHeader.AsSpan(42, 2));
                if ((partNumber != 1) || (totalParts != 1))
                {
                    throw new NotSupportedException("Split WIM containers are not supported by the repack writer.");
                }

                file.Position = 0;
                var container = WimContainer.Open(file, isEsd: false, leaveOpen: true);
                var snapshot = await ReadSnapshotAsync(path, container, rawHeader, partNumber, totalParts, file.Length, sourceIndex, options, snapshots, cancellationToken).ConfigureAwait(false);
                snapshots.Add(snapshot);
            }

            var first = snapshots[0];
            var imageCount = snapshots.Sum(static snapshot => snapshot.Images.Count);
            if (imageCount > options.MaxResourceEntries)
            {
                throw new InvalidDataException("The combined WIM image count is outside the supported range.");
            }

            byte[] xmlBytes;
            int bootIndex;
            if (snapshots.Count == 1)
            {
                xmlBytes = first.XmlBytes;
                bootIndex = (int)first.Header.BootIndex;
            }
            else
            {
                var merged = MergeDocuments(snapshots, options.BootSourceIndex, out bootIndex);
                xmlBytes = SerializeManifest(merged);
            }

            if (xmlBytes.Length > options.MaxResourceBytes)
            {
                throw new InvalidDataException("The rebuilt WIM manifest exceeds the configured size limit.");
            }

            var bootSource = snapshots[options.BootSourceIndex];
            var bootMetadataHash = bootSource.Header.BootIndex == 0 ? null : bootSource.BootMetadataHash;
            var resources = BuildResourcePlan(snapshots, options, cancellationToken, out var inputResourceCount);
            long tableOffset = FileHeaderSize;
            long xmlOffset;
            long dataOffset;
            try
            {
                xmlOffset = checked(tableOffset + (resources.Count * ResourceEntrySize));
                dataOffset = Align8(checked(xmlOffset + xmlBytes.Length));
                var cursor = dataOffset;
                foreach (var resource in resources)
                {
                    resource.Offset = cursor;
                    cursor = checked(cursor + resource.Entry.Size);
                }

                var outputLength = Math.Max(cursor, FileHeaderSize);
                return new WimCapturePlan
                {
                    SourcePaths = snapshots.Select(static snapshot => snapshot.SourcePath).ToArray(),
                    Resources = resources,
                    XmlBytes = xmlBytes,
                    GuidBytes = first.GuidBytes,
                    Version = first.Version,
                    Flags = first.Flags,
                    PartNumber = first.PartNumber,
                    TotalParts = first.TotalParts,
                    ImageCount = imageCount,
                    BootIndex = bootIndex,
                    BootMetadataHash = bootMetadataHash,
                    TableOffset = tableOffset,
                    XmlOffset = xmlOffset,
                    DataOffset = dataOffset,
                    OutputLength = outputLength,
                    InputResourceCount = inputResourceCount,
                    OutputCompression = options.OutputCompression,
                };
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException("The rebuilt WIM offsets overflow the 64-bit range.", ex);
            }
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                await snapshot.Container.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<SourceSnapshot> ReadSnapshotAsync(
        string path,
        WimContainer container,
        byte[] rawHeader,
        ushort partNumber,
        ushort totalParts,
        long inputLength,
        int sourceIndex,
        WimRepackOptions options,
        IReadOnlyList<SourceSnapshot> previous,
        CancellationToken cancellationToken)
    {
        var header = container.ReadHeader();
        if ((sourceIndex > 0) && (header.Version != previous[0].Version))
        {
            throw new NotSupportedException("All source WIMs must share the same version.");
        }

        var table = container.ReadResourceTable();
        if (table.Count > options.MaxResourceEntries)
        {
            throw new InvalidDataException("The WIM resource table exceeds the configured entry limit.");
        }

        var manifest = container.Manifest;
        var document = ParseManifest(manifest);
        var images = document.Root?.Elements().Where(IsImage).ToList();
        if (images is null)
        {
            throw new InvalidDataException("The WIM manifest has no root element.");
        }

        if ((header.ImageCount != images.Count) || (header.BootIndex > images.Count))
        {
            throw new InvalidDataException("The WIM manifest image count or boot index does not match its header.");
        }

        var metadataEntries = table.Where(static resource => (resource.Flags & MetadataFlag) != 0).ToList();
        byte[]? bootMetadataHash = null;
        if (header.BootIndex > 0)
        {
            var ordinal = (int)header.BootIndex - 1;
            if (ordinal >= metadataEntries.Count)
            {
                throw new InvalidDataException("The WIM boot image has no matching metadata resource.");
            }

            bootMetadataHash = metadataEntries[ordinal].Hash.ToArray();
        }

        var xmlBytes = await ReadXmlBytesAsync(container, header, document, cancellationToken).ConfigureAwait(false);
        List<(WimResourceInfo Entry, byte[] Hash)> verified = [];
        foreach (var resource in table)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((resource.Flags & SolidFlag) != 0)
            {
                throw new NotSupportedException("Solid WIM resources are not supported by the repack writer.");
            }

            if ((resource.Size < 0) || (resource.Size > options.MaxResourceBytes))
            {
                throw new InvalidDataException("A WIM resource is outside the configured byte limit.");
            }

            if ((resource.Offset < 0) || (resource.Offset > inputLength) || (resource.Size > inputLength - resource.Offset))
            {
                throw new InvalidDataException("A WIM resource is outside the input bounds.");
            }

            verified.Add((resource, await VerifyAndHashAsync(container, resource, cancellationToken).ConfigureAwait(false)));
        }

        return new SourceSnapshot(path, container, header, document, images, xmlBytes, bootMetadataHash, verified)
        {
            GuidBytes = rawHeader.AsSpan(24, 16).ToArray(),
            Version = header.Version,
            Flags = header.Flags,
            PartNumber = partNumber,
            TotalParts = totalParts,
        };
    }

    private static async Task<byte[]> ReadXmlBytesAsync(WimContainer container, WimHeaderInfo header, XDocument document, CancellationToken cancellationToken)
    {
        if (header.XmlData.IsCompressed)
        {
            return SerializeManifest(document);
        }

        await using var stream = container.OpenUncompressedResource(header.XmlData);
        using var memory = new MemoryStream();
        var buffer = new byte[BufferSize];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total = checked(total + read);
            if (total > WimRepackOptions.DefaultMaxResourceBytes)
            {
                throw new InvalidDataException("The WIM XML manifest exceeds the configured byte limit.");
            }

            memory.Write(buffer.AsSpan(0, read));
        }

        if (total != header.XmlData.Size)
        {
            throw new InvalidDataException("The WIM XML manifest size does not match its header.");
        }

        return memory.ToArray();
    }

    private static async Task<byte[]> VerifyAndHashAsync(WimContainer container, WimResourceInfo resource, CancellationToken cancellationToken)
    {
        using var hasher = Sha1.CreateAccumulator();
        await using var stream = container.OpenResource(resource, cancellationToken);
        var buffer = new byte[BufferSize];
        long total = 0;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > resource.Size)
                {
                    throw new InvalidDataException("The WIM resource produced more bytes than its table entry declares.");
                }

                hasher.Append(buffer.AsSpan(0, read));
            }
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("The WIM resource is truncated.", ex);
        }

        if (total != resource.Size)
        {
            throw new InvalidDataException("The WIM resource is shorter than its table entry declares.");
        }

        var actual = hasher.GetHashAndReset();
        if (!actual.AsSpan().SequenceEqual(resource.Hash))
        {
            throw new InvalidDataException("The SHA-1 hash of a WIM resource does not match its table entry.");
        }

        return actual;
    }

    private static List<WimPlannedResource> BuildResourcePlan(IReadOnlyList<SourceSnapshot> snapshots, WimRepackOptions options, CancellationToken cancellationToken, out long inputResourceCount)
    {
        List<WimPlannedResource> resources = [];
        var unique = new Dictionary<(string Hash, byte Flags, ushort Part), WimPlannedResource>();
        inputResourceCount = 0;
        foreach (var snapshot in snapshots)
        {
            foreach (var (entry, hash) in snapshot.Verified)
            {
                cancellationToken.ThrowIfCancellationRequested();
                inputResourceCount++;
                if ((entry.Hash.Length != Sha1.HashSizeInBytes) || (hash.Length != Sha1.HashSizeInBytes))
                {
                    throw new InvalidDataException("A WIM resource hash must contain 20 bytes.");
                }

                var flags = (byte)(entry.Flags & ~CompressedFlag);
                if ((flags & MetadataFlag) != 0)
                {
                    resources.Add(CreatePlannedResource(snapshot.SourcePath, entry, hash, flags));
                    continue;
                }

                var key = (Convert.ToHexString(hash), flags, entry.PartNumber);
                if (unique.TryGetValue(key, out var existing))
                {
                    if (existing.Entry.Size != entry.Size)
                    {
                        throw new InvalidDataException("Two WIM resources share a hash but declare different sizes.");
                    }

                    existing.ReferenceCount = checked(existing.ReferenceCount + entry.ReferenceCount);
                    continue;
                }

                var planned = CreatePlannedResource(snapshot.SourcePath, entry, hash, flags);
                unique.Add(key, planned);
                resources.Add(planned);
            }
        }

        if (resources.Count > options.MaxResourceEntries)
        {
            throw new InvalidDataException("The rebuilt WIM resource table exceeds the configured entry limit.");
        }

        return resources;
    }

    private static WimPlannedResource CreatePlannedResource(string sourcePath, WimResourceInfo entry, byte[] hash, byte flags) => new()
    {
        SourcePath = sourcePath,
        Entry = entry,
        Hash = hash,
        Flags = flags,
        PartNumber = entry.PartNumber,
        ReferenceCount = entry.ReferenceCount,
    };

    private static XDocument MergeDocuments(IReadOnlyList<SourceSnapshot> snapshots, int bootSourceIndex, out int bootIndex)
    {
        bootIndex = 0;
        var output = new XDocument(snapshots[0].Document);
        var root = output.Root ?? throw new InvalidDataException("The WIM manifest has no root element.");
        foreach (var image in root.Elements().Where(IsImage).ToList())
        {
            image.Remove();
        }

        var nextIndex = 1;
        for (var sourceIndex = 0; sourceIndex < snapshots.Count; sourceIndex++)
        {
            var source = snapshots[sourceIndex];
            var ordinal = 1;
            foreach (var image in source.Images)
            {
                var clone = new XElement(image);
                clone.SetAttributeValue("INDEX", nextIndex.ToString(CultureInfo.InvariantCulture));
                root.Add(clone);
                if ((sourceIndex == bootSourceIndex) && (source.Header.BootIndex == ordinal))
                {
                    bootIndex = nextIndex;
                }

                nextIndex++;
                ordinal++;
            }
        }

        return output;
    }

    private static XDocument ParseManifest(string manifest)
    {
        if (manifest.Length > MaxManifestCharacters)
        {
            throw new InvalidDataException("The WIM manifest exceeds the configured XML size limit.");
        }

        using var text = new StringReader(manifest);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxManifestCharacters,
            MaxCharactersFromEntities = 1024,
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static byte[] SerializeManifest(XDocument document)
    {
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UnicodeEncoding(false, true),
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false,
        };
        using (var writer = XmlWriter.Create(stream, settings))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }

    private static bool IsImage(XElement element) => string.Equals(element.Name.LocalName, "IMAGE", StringComparison.OrdinalIgnoreCase);

    private static long Align8(long value) => checked((value + 7) & ~7L);

    private static byte[] BuildHeader(WimCapturePlan plan)
    {
        var header = new byte[FileHeaderSize];
        "MSWIM"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), plan.Version);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16, 4), plan.Flags & ~HeaderFlagsToClear);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20, 4), 0);
        plan.GuidBytes.CopyTo(header.AsSpan(24, 16));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(40, 2), plan.PartNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(42, 2), plan.TotalParts);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(44, 4), (uint)plan.ImageCount);
        WriteShortHeader(header.AsSpan(48, 24), plan.TableOffset, plan.Resources.Count * ResourceEntrySize, MetadataFlag);
        WriteShortHeader(header.AsSpan(72, 24), plan.XmlOffset, plan.XmlBytes.Length, MetadataFlag);
        if (plan.BootMetadataHash is not null)
        {
            var boot = plan.Resources.FirstOrDefault(resource => resource.IsMetadata && resource.Hash.AsSpan().SequenceEqual(plan.BootMetadataHash));
            if (boot is not null)
            {
                WriteShortHeader(header.AsSpan(96, 24), boot.Offset, boot.Entry.Size, MetadataFlag);
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(120, 4), (uint)plan.BootIndex);
        return header;
    }

    private static void WriteShortHeader(Span<byte> destination, long offset, long size, byte flags)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(destination, (ulong)size | ((ulong)flags << 56));
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..16], (ulong)offset);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..24], (ulong)size);
    }

    private static byte[] BuildResourceTable(WimCapturePlan plan)
    {
        var table = new byte[checked(plan.Resources.Count * ResourceEntrySize)];
        for (var index = 0; index < plan.Resources.Count; index++)
        {
            var resource = plan.Resources[index];
            var entry = table.AsSpan(index * ResourceEntrySize, ResourceEntrySize);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)resource.Entry.Size | ((ulong)resource.Flags << 56));
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..16], (ulong)resource.Offset);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..24], (ulong)resource.Entry.Size);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[24..26], resource.PartNumber);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[26..30], resource.ReferenceCount);
            resource.Hash.CopyTo(entry[30..50]);
        }

        return table;
    }

    private static async Task WriteResourcesAsync(WimCapturePlan plan, Stream output, CancellationToken cancellationToken)
    {
        var containers = new Dictionary<string, WimContainer>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var resource in plan.Resources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (output.Position != resource.Offset)
                {
                    throw new IOException("The WIM output stream is not at the planned resource offset.");
                }

                if (!containers.TryGetValue(resource.SourcePath, out var container))
                {
                    container = WimContainer.Open(resource.SourcePath);
                    containers.Add(resource.SourcePath, container);
                }

                using var hasher = Sha1.CreateAccumulator();
                await using var input = container.OpenResource(resource.Entry, cancellationToken);
                var buffer = new byte[BufferSize];
                long total = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                    if (total > resource.Entry.Size)
                    {
                        throw new InvalidDataException("The WIM resource produced more bytes than its table entry declares.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hasher.Append(buffer.AsSpan(0, read));
                }

                if (total != resource.Entry.Size)
                {
                    throw new InvalidDataException("The WIM resource is shorter than its table entry declares.");
                }

                var actual = hasher.GetHashAndReset();
                if (!actual.AsSpan().SequenceEqual(resource.Hash))
                {
                    throw new InvalidDataException("The WIM resource bytes changed while writing the rebuilt container.");
                }
            }
        }
        finally
        {
            foreach (var container in containers.Values)
            {
                await container.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task PadToAsync(Stream output, long target, CancellationToken cancellationToken)
    {
        if (output.Position > target)
        {
            throw new IOException("The WIM output stream advanced past its planned geometry.");
        }

        var buffer = new byte[BufferSize];
        while (output.Position < target)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = (int)Math.Min(buffer.Length, target - output.Position);
            Array.Clear(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task VerifyOutputAsync(string path, WimCapturePlan plan, CancellationToken cancellationToken)
    {
        await using var container = WimContainer.Open(path);
        var header = container.ReadHeader();
        if ((header.ImageCount != plan.ImageCount) || (header.BootIndex != plan.BootIndex))
        {
            throw new InvalidDataException("The rebuilt WIM header does not match its capture plan.");
        }

        var table = container.ReadResourceTable();
        if (table.Count != plan.Resources.Count)
        {
            throw new InvalidDataException("The rebuilt WIM resource table count does not match its capture plan.");
        }

        for (var index = 0; index < table.Count; index++)
        {
            var actual = table[index];
            var expected = plan.Resources[index];
            if ((actual.Offset != expected.Offset) || (actual.Size != expected.Entry.Size) || (actual.Flags != expected.Flags) || (actual.PartNumber != expected.PartNumber) || (actual.ReferenceCount != expected.ReferenceCount) || !actual.Hash.AsSpan().SequenceEqual(expected.Hash))
            {
                throw new InvalidDataException("The rebuilt WIM resource table entry does not match its capture plan.");
            }
        }

        var images = ParseManifest(container.Manifest).Root?.Elements().Where(IsImage).Count() ?? 0;
        if (images != plan.ImageCount)
        {
            throw new InvalidDataException("The rebuilt WIM manifest image count does not match its capture plan.");
        }

        for (var index = 0; index < plan.Resources.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expected = plan.Resources[index];
            using var hasher = Sha1.CreateAccumulator();
            await using var stream = container.OpenResource(table[index], cancellationToken);
            var buffer = new byte[BufferSize];
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > expected.Entry.Size)
                {
                    throw new InvalidDataException("The rebuilt WIM resource produced too many bytes.");
                }

                hasher.Append(buffer.AsSpan(0, read));
            }

            if ((total != expected.Entry.Size) || !hasher.GetHashAndReset().AsSpan().SequenceEqual(expected.Hash))
            {
                throw new InvalidDataException("The rebuilt WIM resource failed its hash verification.");
            }
        }
    }

    private static async Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize);
        var buffer = new byte[BufferSize];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        output.Flush(flushToDisk: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryRestore(string backupPath, string destinationPath)
    {
        try
        {
            if (File.Exists(backupPath))
            {
                File.Move(backupPath, destinationPath, overwrite: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class SourceSnapshot(
        string sourcePath,
        WimContainer container,
        WimHeaderInfo header,
        XDocument document,
        IReadOnlyList<XElement> images,
        byte[] xmlBytes,
        byte[]? bootMetadataHash,
        IReadOnlyList<(WimResourceInfo Entry, byte[] Hash)> verified)
    {
        public string SourcePath { get; } = sourcePath;
        public WimContainer Container { get; } = container;
        public WimHeaderInfo Header { get; } = header;
        public XDocument Document { get; } = document;
        public IReadOnlyList<XElement> Images { get; } = images;
        public byte[] XmlBytes { get; } = xmlBytes;
        public byte[]? BootMetadataHash { get; } = bootMetadataHash;
        public IReadOnlyList<(WimResourceInfo Entry, byte[] Hash)> Verified { get; } = verified;
        public byte[] GuidBytes { get; init; } = [];
        public uint Version { get; init; }
        public uint Flags { get; init; }
        public ushort PartNumber { get; init; }
        public ushort TotalParts { get; init; }
    }
}