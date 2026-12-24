using System.Globalization;
using System.Text;
using UotanStudio.Core.Streams;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// One entry of an Amlogic flash plan: the image entry the run may write, load or verify.
/// <para>Amlogic 烧录计划的一个条目：本次运行可能写入、加载或校验的镜像条目。</para>
/// </summary>
/// <param name="Name">Identity name in <c>sub.main</c> form. <para>形如 <c>sub.main</c> 的身份名。</para></param>
/// <param name="MainType">Main type the image declares. <para>镜像声明的主类型。</para></param>
/// <param name="SubType">Sub type: the partition or boot-stage name. <para>子类型：分区或引导阶段名。</para></param>
/// <param name="Offset">Absolute byte offset of the payload the run reads; a backup reports the range it reuses.
/// <para>本次运行读取的负载绝对字节偏移；备份报告它所复用的区间。</para></param>
/// <param name="SizeBytes">Payload byte count the run transfers. <para>本次运行传输的负载字节数。</para></param>
/// <param name="IsVerify">Whether the entry is a SHA-1 <c>VERIFY</c> record. <para>该条目是否为 SHA-1 <c>VERIFY</c> 记录。</para></param>
/// <param name="Kind">Role the entry plays in a run. <para>条目在一次运行中的角色。</para></param>
public sealed record AmlogicFlashEntry(string Name, string MainType, string SubType, long Offset, long SizeBytes,
    bool IsVerify, AmlogicFlashEntryKind Kind)
{
    /// <summary>Gets or sets the file-type word the image declares. <para>获取或设置镜像声明的文件类型字。</para></summary>
    /// <value><c>0</c> plain, <c>0xFE</c> Android sparse, <c>0x1FE</c> UBI or <c>0x2FE</c> UBIFS.
    /// <para><c>0</c> 普通、<c>0xFE</c> Android 稀疏、<c>0x1FE</c> UBI 或 <c>0x2FE</c> UBIFS。</para></value>
    public uint FileType { get; init; }

    /// <summary>Gets the media type word the <c>download</c> command sends for this entry.
    /// <para>获取该条目的 <c>download</c> 命令所发送的介质类型字。</para></summary>
    /// <value><c>sparse</c> for an Android sparse payload, <c>ubifs</c> for a UBIFS payload and <c>normal</c> for
    /// everything else. <para>Android 稀疏负载为 <c>sparse</c>，UBIFS 负载为 <c>ubifs</c>，其余为 <c>normal</c>。</para></value>
    public string StorageFormat => FileType switch
    {
        AmlogicConstants.SparseFileType => AmlogicConstants.SparseFormat,
        AmlogicConstants.UbifsFileType => AmlogicConstants.UbifsFormat,
        _ => AmlogicConstants.NormalFormat
    };
}

/// <summary>
/// The RAM addresses and platform id a GXL <c>platform.conf</c> entry declares.
/// <para>GXL <c>platform.conf</c> 条目声明的 RAM 地址与平台编号。</para>
/// </summary>
/// <param name="Platform">Declared platform id. <para>声明的平台编号。</para></param>
/// <param name="DdrLoad">DDR stage load address. <para>DDR 阶段加载地址。</para></param>
/// <param name="DdrRun">DDR stage run address. <para>DDR 阶段运行地址。</para></param>
/// <param name="UbootLoad">U-Boot stage load address. <para>U-Boot 阶段加载地址。</para></param>
/// <param name="UbootRun">U-Boot stage run address. <para>U-Boot 阶段运行地址。</para></param>
/// <param name="Bl2ParaAddress">BL2 parameter block address. <para>BL2 参数块地址。</para></param>
internal sealed record AmlogicPlatformConfig(uint? Platform, uint? DdrLoad, uint? DdrRun, uint? UbootLoad,
    uint? UbootRun, uint? Bl2ParaAddress);

/// <summary>
/// The flash plan of one Amlogic ampack image: the boot entries that are loaded into RAM, the storage partitions
/// and device-tree blobs that are written through the media channel, and the SHA-1 records that verify them.
/// <para>一个 Amlogic ampack 镜像的烧录计划：载入 RAM 的引导条目、经媒体通道写入的存储分区与设备树 blob，以及校验它们的 SHA-1 记录。</para>
/// </summary>
/// <remarks>
/// The plan only describes the host-side image; it owns no device session and no open file. Every payload read
/// opens the image for shared reading and is bounded by the entry range, so a plan can be built, kept and executed
/// later without holding a handle or a lock. A backup record is a real target that reuses another record bytes, so
/// it is written like any other partition over the range it reuses rather than being dropped.
/// <para>计划只描述主机侧镜像，不持有设备会话或已打开文件。每次负载读取都以共享读方式打开镜像并按条目区间设界，因此计划可先
/// 构建、长期保留后再执行，而不占用句柄或锁。备份记录是复用另一记录字节的真实目标，因此它按所复用的区间像其它分区一样被写入，
/// 而不是被丢弃。</para>
/// </remarks>
public sealed class AmlogicFlashPlan
{
    /// <summary>Largest prefix read to classify a boot blob; both content signatures live inside it.
    /// <para>用于分类引导数据块所读取的最大前缀；两个内容签名都落在其中。</para></summary>
    private const int SignaturePrefixBytes = 32;
    private const int MaximumPlatformConfigBytes = 64 * 1024;

    private readonly IReadOnlyList<AmlogicFlashEntry> _entries;
    private readonly Dictionary<string, (long Offset, long Length)> _payloadRanges;
    private readonly Dictionary<string, AmlogicFlashEntry> _verifyBySubType;

    private AmlogicFlashPlan(string imagePath, uint version, uint alignment, uint crc32, long length,
        IReadOnlyList<AmlogicFlashEntry> entries, IReadOnlyList<AmlogicFlashEntry> writableEntries,
        IReadOnlyList<string> ignoredEntries, IReadOnlyList<string> backupEntries,
        Dictionary<string, (long Offset, long Length)> payloadRanges,
        Dictionary<string, AmlogicFlashEntry> verifyBySubType, AmlogicPlatformConfig? platformConfig)
    {
        ImagePath = imagePath;
        Version = version;
        Alignment = alignment;
        Crc32 = crc32;
        Length = length;
        _entries = entries;
        WritableEntries = writableEntries;
        IgnoredEntries = ignoredEntries;
        BackupEntries = backupEntries;
        _payloadRanges = payloadRanges;
        _verifyBySubType = verifyBySubType;
        PlatformConfig = platformConfig;
        BootEntries = [.. writableEntries.Where(static entry => entry.Kind == AmlogicFlashEntryKind.Bootloader)];
    }

    /// <summary>Gets the image path the plan reads from. <para>获取计划读取的镜像路径。</para></summary>
    public string ImagePath { get; }

    /// <summary>Gets the header generation of the image. <para>获取镜像的头部版本。</para></summary>
    public uint Version { get; }

    /// <summary>Gets the entry alignment the header declares. <para>获取头部声明的条目对齐。</para></summary>
    public uint Alignment { get; }

    /// <summary>Gets the CRC-32 the header stores; <see cref="VerifyIntegrityAsync"/> recomputes it.
    /// <para>获取头部存储的 CRC-32；<see cref="VerifyIntegrityAsync"/> 会重算它。</para></summary>
    public uint Crc32 { get; }

    /// <summary>Gets the image length in bytes. <para>获取镜像字节长度。</para></summary>
    public long Length { get; }

    /// <summary>Gets every classified entry in image order, including <c>VERIFY</c> records.
    /// <para>获取按镜像顺序排列的全部已分类条目，包含 <c>VERIFY</c> 记录。</para></summary>
    public IReadOnlyList<AmlogicFlashEntry> Entries => _entries;

    /// <summary>Gets the boot entries the run may load into RAM. <para>获取运行可载入 RAM 的引导条目。</para></summary>
    public IReadOnlyList<AmlogicFlashEntry> BootEntries { get; }

    /// <summary>Gets the entries a run may write: boot entries and storage partitions, in image order.
    /// <para>获取运行可写入的条目：引导条目与存储分区，按镜像顺序排列。</para></summary>
    public IReadOnlyList<AmlogicFlashEntry> WritableEntries { get; }

    /// <summary>Gets the entry names the plan does not act on, such as the SD-card burning helper entries.
    /// <para>获取计划不处理的条目名，例如 SD 卡烧录辅助条目。</para></summary>
    public IReadOnlyList<string> IgnoredEntries { get; }

    /// <summary>
    /// Gets the entries that reuse another entry bytes. They stay writable targets; their reported range is the
    /// range they reuse. <para>获取复用其他条目字节的条目。它们仍是可写目标，其上报区间即所复用的区间。</para>
    /// </summary>
    public IReadOnlyList<string> BackupEntries { get; }

    /// <summary>Gets the GXL platform configuration values, or <see langword="null"/> when the image carries none.
    /// <para>获取 GXL 平台配置值；镜像未携带时为 <see langword="null"/>。</para></summary>
    internal AmlogicPlatformConfig? PlatformConfig { get; }

    /// <summary>Gets whether the caller confirmed that this plan may write the device.
    /// <para>获取调用方是否已确认本计划可以写入设备。</para></summary>
    public bool IsWriteConfirmed { get; private set; }

    /// <summary>
    /// Loads one ampack image and builds its flash plan. The container is validated before any entry is listed:
    /// the version, alignment and item bounds must hold, and every payload range must stay inside the file.
    /// <para>加载一个 ampack 镜像并构建烧录计划。列出任何条目之前先校验容器：版本、对齐与条目边界必须成立，
    /// 每个负载区间必须留在文件内。</para>
    /// </summary>
    /// <param name="imagePath">Path of the ampack image. <para>ampack 镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The built plan. <para>构建出的计划。</para></returns>
    /// <exception cref="FileNotFoundException">The image does not exist. <para>镜像不存在。</para></exception>
    /// <exception cref="InvalidDataException">The image version, alignment, entry table or payload bounds are
    /// invalid, or the image carries no entry a run could act on. <para>镜像版本、对齐、条目表或负载边界无效，
    /// 或镜像没有任何运行可处理的条目。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled. <para>令牌被取消。</para></exception>
    public static async Task<AmlogicFlashPlan> LoadAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException($"The Amlogic image '{imagePath}' does not exist.", imagePath);
        }

        var image = await AmlogicImageSource.ReadAsync(imagePath, cancellationToken).ConfigureAwait(false);
        if (image.Version is not (1u or 2u))
        {
            throw new InvalidDataException($"The Amlogic image '{imagePath}' uses unsupported version {image.Version}.");
        }

        if (image.Alignment == 0 || image.Alignment % 4 != 0)
        {
            throw new InvalidDataException(
                $"The Amlogic image '{imagePath}' declares alignment {image.Alignment}, which is not a multiple of 4.");
        }

        var byId = new Dictionary<int, AmlogicImageItem>();
        foreach (var item in image.Entries)
        {
            byId.TryAdd(item.Id, item);
        }

        var entries = new List<AmlogicFlashEntry>(image.Entries.Count);
        var writable = new List<AmlogicFlashEntry>();
        var ignored = new List<string>();
        var backups = new List<string>();
        var payloadRanges = new Dictionary<string, (long Offset, long Length)>(StringComparer.Ordinal);
        var verifyBySubType = new Dictionary<string, AmlogicFlashEntry>(StringComparer.Ordinal);
        foreach (var item in image.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kind = ClassifyKind(item);
            if (kind is null)
            {
                ignored.Add(item.Name);
                continue;
            }

            var range = ResolveRange(item, byId);
            if (range.Offset < 0 || range.Length < 0 || range.Offset > image.Length - range.Length)
            {
                throw new InvalidDataException(
                    $"The Amlogic image '{imagePath}' entry '{item.Name}' points outside the file.");
            }

            if (kind != AmlogicFlashEntryKind.Verify && range.Offset % image.Alignment != 0)
            {
                throw new InvalidDataException(
                    $"The Amlogic image '{imagePath}' entry '{item.Name}' is not {image.Alignment}-byte aligned.");
            }

            var entry = new AmlogicFlashEntry(item.Name, item.MainType, item.SubType, range.Offset, range.Length,
                kind == AmlogicFlashEntryKind.Verify, kind.Value)
            {
                FileType = item.FileType
            };
            entries.Add(entry);
            if (kind == AmlogicFlashEntryKind.Verify)
            {
                verifyBySubType.TryAdd(item.SubType, entry);
                continue;
            }

            if (item.IsBackup)
            {
                backups.Add(item.Name);
            }

            payloadRanges[item.Name] = range;
            writable.Add(entry);
        }

        if (writable.Count == 0)
        {
            throw new InvalidDataException(
                $"The Amlogic image '{imagePath}' carries no boot or partition entry a flash run could act on.");
        }

        AmlogicPlatformConfig? platformConfig = null;
        foreach (var item in image.Entries)
        {
            if (!string.Equals(item.MainType, AmlogicConstants.ConfMainType, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(item.SubType, AmlogicConstants.PlatformSubType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var range = ResolveRange(item, byId);
            if (range.Offset < 0 || range.Length < 0 || range.Length > MaximumPlatformConfigBytes
                || range.Offset > image.Length - range.Length)
            {
                throw new InvalidDataException(
                    $"The Amlogic image '{imagePath}' platform configuration entry points outside the file.");
            }

            platformConfig = ParsePlatformConfig(await ReadPlatformConfigAsync(imagePath, range, cancellationToken)
                .ConfigureAwait(false));
            break;
        }

        return new AmlogicFlashPlan(Path.GetFullPath(imagePath), image.Version, image.Alignment, image.Crc32,
            image.Length, entries, writable, ignored, backups, payloadRanges, verifyBySubType, platformConfig);
    }

    private static async Task<string> ReadPlatformConfigAsync(string imagePath, (long Offset, long Length) range,
        CancellationToken cancellationToken)
    {
        var bytes = new byte[range.Length];
        await using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 0x1000,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        stream.Position = range.Offset;
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private static AmlogicPlatformConfig ParsePlatformConfig(string text)
    {
        uint? platform = null;
        uint? ddrLoad = null;
        uint? ddrRun = null;
        uint? ubootLoad = null;
        uint? ubootRun = null;
        uint? bl2ParaAddress = null;
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';'))
            {
                continue;
            }

            var separator = line.IndexOf(':');
            var equals = line.IndexOf('=');
            if (separator < 0 || (equals >= 0 && equals < separator))
            {
                separator = equals;
            }

            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (!TryParsePlatformNumber(value, out var number))
            {
                continue;
            }

            switch (key.ToLowerInvariant())
            {
                case "platform":
                    platform = number;
                    break;
                case "ddrload":
                    ddrLoad = number;
                    break;
                case "ddrrun":
                    ddrRun = number;
                    break;
                case "ubootload":
                    ubootLoad = number;
                    break;
                case "ubootrun":
                    ubootRun = number;
                    break;
                case "bl2paraaddr":
                    bl2ParaAddress = number;
                    break;
            }
        }

        return new AmlogicPlatformConfig(platform, ddrLoad, ddrRun, ubootLoad, ubootRun, bl2ParaAddress);
    }

    private static bool TryParsePlatformNumber(string text, out uint value)
    {
        value = 0;
        var span = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.AsSpan(2) : text.AsSpan();
        return span.Length > 0
            && uint.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Arms this plan for writing. Writing to device storage is destructive, so a run refuses an unarmed plan
    /// before a single byte reaches the wire.
    /// <para>把本计划置为可写。写入设备存储是破坏性操作，因此运行会在任何字节上线前拒绝未置为可写的计划。</para>
    /// </summary>
    /// <param name="confirmationPhrase">Must equal <see cref="AmlogicFlashOptions.RequiredConfirmation"/>.
    /// <para>必须等于 <see cref="AmlogicFlashOptions.RequiredConfirmation"/>。</para></param>
    /// <returns>This plan, so the call can be chained. <para>本计划，便于链式调用。</para></returns>
    /// <exception cref="InvalidOperationException">The phrase is not the required confirmation.
    /// <para>短语不是所需的确认短语。</para></exception>
    public AmlogicFlashPlan ConfirmWrites(string confirmationPhrase = AmlogicFlashOptions.RequiredConfirmation)
    {
        if (!string.Equals(confirmationPhrase, AmlogicFlashOptions.RequiredConfirmation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Confirming writes requires the exact phrase '{AmlogicFlashOptions.RequiredConfirmation}'.");
        }

        IsWriteConfirmed = true;
        return this;
    }

    /// <summary>
    /// Recomputes the whole-image CRC-32 and compares it with the stored value, so a corrupted image is refused
    /// before a flash run writes anything.
    /// <para>重算整镜像 CRC-32 并与存储值比较，使损坏镜像在烧录写入任何内容之前被拒绝。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the pass. <para>取消本次校验。</para></param>
    /// <returns>A task that completes when the CRC-32 matches. <para>CRC-32 匹配后完成的任务。</para></returns>
    /// <exception cref="InvalidDataException">The image is truncated or corrupted. <para>镜像被截断或损坏。</para></exception>
    internal Task VerifyIntegrityAsync(CancellationToken cancellationToken)
        => AmlogicImageSource.VerifyAsync(ImagePath, cancellationToken);

    /// <summary>
    /// Resolves the SHA-1 record that verifies one payload entry.
    /// <para>解析校验某个负载条目的 SHA-1 记录。</para>
    /// </summary>
    /// <param name="entry">Payload entry to verify. <para>待校验的负载条目。</para></param>
    /// <returns>The record, or <see langword="null"/> when the image carries none for that sub type.
    /// <para>该校验记录；镜像未携带对应子类型的记录时为 <see langword="null"/>。</para></returns>
    internal AmlogicFlashEntry? FindVerifyRecord(AmlogicFlashEntry entry)
        => _verifyBySubType.GetValueOrDefault(entry.SubType);

    /// <summary>
    /// Opens one entry payload as a bounded read stream over the image.
    /// <para>把某个条目的负载作为镜像上的有界读取流打开。</para>
    /// </summary>
    /// <param name="entry">Entry whose payload is read. <para>要读取负载的条目。</para></param>
    /// <returns>The bounded payload view; disposing it closes the image handle.
    /// <para>有界负载视图；释放它会关闭镜像句柄。</para></returns>
    internal Stream OpenPayload(AmlogicFlashEntry entry)
    {
        var range = RangeOf(entry);
        var file = new FileStream(ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 0x10000,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        try
        {
            return new BoundedReadStream(file, range.Offset, range.Length);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads a payload entry first bytes, which is how the boot blobs are told apart by their own content.
    /// <para>读取某个负载条目的前几个字节；引导数据块正是按自身内容区分的。</para>
    /// </summary>
    /// <param name="entry">Entry to sniff. <para>待探测的条目。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The prefix, at most 32 bytes and never past the entry. <para>前缀，最多 32 字节且不会越出条目。</para></returns>
    internal async Task<byte[]> ReadSignaturePrefixAsync(AmlogicFlashEntry entry, CancellationToken cancellationToken)
    {
        var range = RangeOf(entry);
        var length = (int)Math.Min(SignaturePrefixBytes, range.Length);
        var prefix = new byte[length];
        await using var payload = OpenPayload(entry);
        await payload.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
        return prefix;
    }

    /// <summary>
    /// Reads a <c>VERIFY</c> record ASCII text, which is the argument the device <c>verify</c> command takes.
    /// <para>读取 <c>VERIFY</c> 记录的 ASCII 文本；它是设备 <c>verify</c> 命令所接受的参数。</para>
    /// </summary>
    /// <param name="record">The record entry. <para>记录条目。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The trimmed digest line. <para>去空白后的摘要行。</para></returns>
    /// <exception cref="InvalidDataException">The record is empty or has no printable digest line.
    /// <para>记录为空或没有可打印的摘要行。</para></exception>
    internal async Task<string> ReadVerifyTextAsync(AmlogicFlashEntry record, CancellationToken cancellationToken)
    {
        var text = new byte[record.SizeBytes];
        await using var payload = OpenPayload(record);
        await payload.ReadExactlyAsync(text, cancellationToken).ConfigureAwait(false);
        var line = AmlogicFrames.DecodeText(text);
        return line.Length > 0
            ? line
            : throw new InvalidDataException($"The VERIFY record '{record.Name}' carries no digest line.");
    }

    /// <summary>
    /// Opens the boot FIP the AMLC handshake needs. Boot entries that share one byte range are one blob, so a
    /// U-Boot entry that reuses the DDR range makes that single blob the FIP; distinct ranges are concatenated with
    /// the DDR stage first. Blobs are told apart by their own content (`@AML` inside the DDR blob, `AMLC` at the start
    /// of the U-Boot blob), never by a file name.
    /// <para>打开 AMLC 握手所需的引导 FIP。共享同一字节区间的引导条目是一个数据块，因此复用 DDR 区间的 U-Boot 条目使该单一
    /// 数据块成为 FIP；不同区间则拼接，DDR 阶段在前。数据块按自身内容区分（DDR 数据块内的 <c>@AML</c>、U-Boot 数据块开头的
    /// <c>AMLC</c>），绝不依据文件名。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the classification reads. <para>取消分类读取。</para></param>
    /// <returns>The concatenated view. <para>拼接视图。</para></returns>
    /// <exception cref="InvalidOperationException">The image carries no boot blob, or more distinct boot blobs than the
    /// handshake can load. <para>镜像没有引导数据块，或携带的独立引导数据块多于握手可加载的数量。</para></exception>
    internal async Task<Stream> OpenBootFipAsync(CancellationToken cancellationToken)
    {
        var blobs = new List<(AmlogicFlashEntry Entry, (long Offset, long Length) Range)>();
        foreach (var entry in BootEntries)
        {
            var range = RangeOf(entry);
            if (range.Length <= 0 || blobs.Any(blob => blob.Range == range))
            {
                continue;
            }

            blobs.Add((entry, range));
        }

        if (blobs.Count == 0)
        {
            throw new InvalidOperationException(
                $"The Amlogic image '{ImagePath}' carries no boot blob with data to load.");
        }

        var ordered = new List<(long Offset, long Length)>();
        if (blobs.Count == 1)
        {
            ordered.Add(blobs[0].Range);
        }
        else if (blobs.Count == 2)
        {
            var firstPrefix = await ReadSignaturePrefixAsync(blobs[0].Entry, cancellationToken)
                .ConfigureAwait(false);
            var secondPrefix = await ReadSignaturePrefixAsync(blobs[1].Entry, cancellationToken)
                .ConfigureAwait(false);
            var firstIsDdr = IsDdrBlob(firstPrefix);
            var secondIsDdr = IsDdrBlob(secondPrefix);
            if (secondIsDdr && !firstIsDdr)
            {
                ordered.Add(blobs[1].Range);
                ordered.Add(blobs[0].Range);
            }
            else
            {
                ordered.Add(blobs[0].Range);
                ordered.Add(blobs[1].Range);
            }
        }
        else
        {
            throw new InvalidOperationException(
                $"The Amlogic image '{ImagePath}' carries {blobs.Count} distinct boot blobs, but the AMLC "
                + "handshake loads one DDR blob followed by one U-Boot blob.");
        }

        var file = new FileStream(ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 0x10000,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        return new AmlogicConcatStream(file, ordered);
    }

    private static (long Offset, long Length) ResolveRange(AmlogicImageItem item,
        IReadOnlyDictionary<int, AmlogicImageItem> byId)
    {
        if (item.IsBackup && byId.TryGetValue(item.BackupId, out var source)
            && (item.SizeBytes == 0 || item.Offset == 0))
        {
            return (source.Offset, source.SizeBytes);
        }

        return (item.Offset, item.SizeBytes);
    }

    private (long Offset, long Length) RangeOf(AmlogicFlashEntry entry)
        => _payloadRanges.TryGetValue(entry.Name, out var range) ? range : (entry.Offset, entry.SizeBytes);

    private static bool IsDdrBlob(ReadOnlySpan<byte> prefix)
        => prefix.Length >= AmlogicConstants.DdrSignatureOffset + AmlogicConstants.DdrSignature.Length
            && prefix[AmlogicConstants.DdrSignatureOffset..].StartsWith(AmlogicConstants.DdrSignature);

    private static AmlogicFlashEntryKind? ClassifyKind(AmlogicImageItem item)
    {
        if (item.IsVerify || string.Equals(item.MainType, AmlogicConstants.VerifyMainType,
                StringComparison.OrdinalIgnoreCase))
        {
            return AmlogicFlashEntryKind.Verify;
        }

        if (string.Equals(item.MainType, AmlogicConstants.UsbMainType, StringComparison.OrdinalIgnoreCase))
        {
            return AmlogicFlashEntryKind.Bootloader;
        }

        return string.Equals(item.MainType, AmlogicConstants.PartitionMainType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.MainType, AmlogicConstants.DtbMainType, StringComparison.OrdinalIgnoreCase)
            ? AmlogicFlashEntryKind.Storage
            : null;
    }
}

/// <summary>
/// Read-only view over consecutive byte ranges of one file, used to present the boot blobs as the single FIP the
/// AMLC handshake asks for without copying them.
/// <para>同一文件上连续字节区间的只读视图；用于在不复制的前提下把引导数据块呈现为 AMLC 握手所需的单一 FIP。</para>
/// </summary>
internal sealed class AmlogicConcatStream : Stream
{
    private readonly Stream _inner;
    private readonly (long Offset, long Length)[] _ranges;
    private long _position;

    /// <summary>Initializes the view over one file and its ranges. <para>在一个文件及其区间之上初始化视图。</para></summary>
    /// <param name="inner">Readable, seekable file stream the view reads through.
    /// <para>视图读取所用的可读且可定位文件流。</para></param>
    /// <param name="ranges">Consecutive byte ranges in presentation order. <para>按呈现顺序排列的连续字节区间。</para></param>
    public AmlogicConcatStream(Stream inner, IReadOnlyList<(long Offset, long Length)> ranges)
    {
        _inner = inner;
        _ranges = [.. ranges];
        Length = _ranges.Sum(static range => range.Length);
    }

    /// <inheritdoc/>
    public override bool CanRead => true;
    /// <inheritdoc/>
    public override bool CanSeek => true;
    /// <inheritdoc/>
    public override bool CanWrite => false;
    /// <inheritdoc/>
    public override long Length { get; }

    /// <inheritdoc/>
    public override long Position
    {
        get => _position;
        set => _position = value >= 0 && value <= Length
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        var remaining = Length - _position;
        if (remaining <= 0 || buffer.IsEmpty)
        {
            return 0;
        }

        var requested = (int)Math.Min(buffer.Length, remaining);
        var written = 0;
        var position = _position;
        foreach (var range in _ranges)
        {
            if (position >= range.Length)
            {
                position -= range.Length;
                continue;
            }

            var available = (int)Math.Min(range.Length - position, requested - written);
            if (available <= 0)
            {
                break;
            }

            _inner.Position = range.Offset + position;
            var read = _inner.Read(buffer.Slice(written, available));
            written += read;
            _position += read;
            position = 0;
            if (read < available || written == requested)
            {
                break;
            }
        }

        return written;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        Position = target;
        return _position;
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}