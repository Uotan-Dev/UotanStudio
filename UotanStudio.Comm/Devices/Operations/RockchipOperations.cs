using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using UotanStudio.Comm.Protocols.Bootrom;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// One synchronous progress entry an RKDL operation reports: the phase label, the completed unit count, the expected
/// total and a stable English status text. Entries are reported in order on the thread that performs the device work,
/// so a consumer never observes them out of order or dispatched onto another thread.
/// <para>RKDL 操作上报的一条同步进度：阶段标签、已完成单位数、预期总量与稳定的英文状态文本。条目在执行设备工作的线程上按序
/// 上报，因此消费方不会看到乱序或由其它线程派发的条目。</para>
/// </summary>
/// <param name="Phase">The phase label: <c>loader</c>, <c>maintenance</c>, <c>storage</c>, <c>partition</c>,
/// <c>read</c>, <c>write</c> or <c>erase</c>. <para>阶段标签：<c>loader</c>、<c>maintenance</c>、<c>storage</c>、
/// <c>partition</c>、<c>read</c>、<c>write</c> 或 <c>erase</c>。</para></param>
/// <param name="Completed">The completed unit count in the phase's own unit: bytes, sectors, media or boot-progress
/// units. <para>已完成单位数，取该阶段自身的单位：字节、扇区、介质或引导进度单位。</para></param>
/// <param name="Total">The expected total in the unit of <paramref name="Completed"/>, or <c>0</c> when the operation
/// cannot know it before the device work reaches that phase. <para>与 <paramref name="Completed"/> 同单位的预期总量；
/// 设备工作到达该阶段之前无法预知时为 <c>0</c>。</para></param>
/// <param name="Message">The stable English status text; it never carries localized interface text.
/// <para>稳定的英文状态文本；绝不携带本地化界面文案。</para></param>
public readonly record struct RockchipProgress(string Phase, long Completed, long Total, string Message)
{
    /// <summary>
    /// Gets the completion percent implied by <see cref="Completed"/> and <see cref="Total"/>.
    /// <para>获取由 <see cref="Completed"/> 与 <see cref="Total"/> 得出的完成百分比。</para>
    /// </summary>
    /// <value><c>0</c> through <c>100</c>, or <c>0</c> when <see cref="Total"/> is unknown or nothing completed yet.
    /// <para>取值 <c>0</c> 到 <c>100</c>；<see cref="Total"/> 未知或尚未完成任何单位时为 <c>0</c>。</para></value>
    public int Percent => ComputePercent(Completed, Total);

    private static int ComputePercent(long completed, long total)
        => total <= 0 || completed <= 0 ? 0 : (int)Math.Clamp((completed * 100L) / total, 0L, 100L);
}

/// <summary>
/// Forwards RKDL progress to a callback on the thread that reports it, so a caller can bridge the entries into its own
/// progress type without the asynchronous dispatch <see cref="Progress{T}"/> performs.
/// <para>在触发上报的线程上把 RKDL 进度转发给回调，使调用方可以把条目桥接到自己的进度类型，而不经过
/// <see cref="Progress{T}"/> 的异步派发。</para>
/// </summary>
public sealed class RockchipProgressRelay : IProgress<RockchipProgress>
{
    private readonly Action<RockchipProgress> _report;

    /// <summary>Initializes the relay over the callback that receives every entry.
    /// <para>用接收每条进度的回调初始化中继。</para>
    /// </summary>
    /// <param name="report">Callback invoked synchronously for every reported entry.
    /// <para>每条进度都会同步调用的回调。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.
    /// <para><paramref name="report"/> 为 <see langword="null"/>。</para></exception>
    public RockchipProgressRelay(Action<RockchipProgress> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        _report = report;
    }

    /// <summary>Forwards one entry to the callback on the calling thread.
    /// <para>在调用线程上把一条进度转发给回调。</para>
    /// </summary>
    /// <param name="value">The entry to forward. <para>要转发的条目。</para></param>
    public void Report(RockchipProgress value) => _report(value);
}

/// <summary>
/// The flash geometry one medium reported: capacity, erase block, NAND page, ECC strength, flash vendor and the chip
/// selects the device reported, with every sector count expressed in the protocol's 512-byte sectors.
/// <para>某个介质上报的闪存几何：容量、擦除块、NAND 页、ECC 强度、闪存厂商与设备上报的片选，所有扇区计数都以协议的
/// 512 字节扇区表示。</para>
/// </summary>
/// <param name="SectorCount">The sector count <c>READ_FLASH_INFO</c> reported; <c>0</c> when the medium reported no
/// usable capacity. <para><c>READ_FLASH_INFO</c> 上报的扇区数；介质未上报可用容量时为 <c>0</c>。</para></param>
/// <param name="SectorSize">The protocol LBA granularity in bytes, always <see cref="RkdlConstants.SectorSize"/>.
/// <para>协议 LBA 粒度（字节），恒为 <see cref="RkdlConstants.SectorSize"/>。</para></param>
/// <param name="SizeBytes">The capacity implied by <paramref name="SectorCount"/> and
/// <paramref name="SectorSize"/>. <para>由 <paramref name="SectorCount"/> 与 <paramref name="SectorSize"/> 推得的容量。</para></param>
/// <param name="BlockSizeSectors">The erase block size in sectors (<c>usBlockSize</c>); <c>0</c> when the device
/// reported no block geometry. <para>以扇区计的擦除块大小（<c>usBlockSize</c>）；设备未上报块几何时为 <c>0</c>。</para></param>
/// <param name="BlockSizeBytes">The erase block size in bytes, or <c>0</c> without block geometry.
/// <para>以字节计的擦除块大小；没有块几何时为 <c>0</c>。</para></param>
/// <param name="BlockCount">The number of erase blocks the medium holds, or <c>0</c> without block geometry.
/// <para>介质包含的擦除块数；没有块几何时为 <c>0</c>。</para></param>
/// <param name="PageSizeSectors">The NAND page size in sectors (<c>bPageSize</c>); <c>0</c> for media without a NAND
/// page. <para>以扇区计的 NAND 页大小（<c>bPageSize</c>）；没有 NAND 页的介质为 <c>0</c>。</para></param>
/// <param name="PageSizeBytes">The NAND page size in bytes. <para>以字节计的 NAND 页大小。</para></param>
/// <param name="EccBits">The ECC bit count per sector (<c>bECCBits</c>).
/// <para>每扇区的 ECC 位数（<c>bECCBits</c>）。</para></param>
/// <param name="ManufacturerCode">The flash manufacturer index (<c>bManufCode</c>).
/// <para>闪存厂商下标（<c>bManufCode</c>）。</para></param>
/// <param name="ManufacturerName">The manufacturer name decoded from <paramref name="ManufacturerCode"/>, or
/// <c>UNKNOWN</c> above the eight indices the protocol names.
/// <para>由 <paramref name="ManufacturerCode"/> 解码的厂商名称；超过协议命名的八个下标时为 <c>UNKNOWN</c>。</para></param>
/// <param name="FlashChips">The populated chip-select indices decoded from the reported bitmask, lowest first.
/// <para>由上报位掩码解码出的在位片选下标，由低到高。</para></param>
public sealed record RockchipStorageGeometry(
    long SectorCount,
    int SectorSize,
    long SizeBytes,
    int BlockSizeSectors,
    long BlockSizeBytes,
    long BlockCount,
    int PageSizeSectors,
    int PageSizeBytes,
    int EccBits,
    int ManufacturerCode,
    string ManufacturerName,
    IReadOnlyList<int> FlashChips)
{
    /// <summary>
    /// Gets whether the medium reported a usable capacity, which is what makes it worth listing or addressing.
    /// <para>获取介质是否上报了可用容量，即它是否值得列出或被寻址。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="SectorCount"/> is positive.
    /// <para><see cref="SectorCount"/> 为正时返回 <see langword="true"/>。</para></value>
    public bool IsUsable => SectorCount > 0;

    /// <summary>
    /// Projects the session's decoded flash info onto this record.
    /// <para>把会话解码出的闪存信息投影到本记录。</para>
    /// </summary>
    /// <param name="info">The decoded <c>READ_FLASH_INFO</c> answer, whose verbatim bytes stay on the session's own
    /// record. <para>解码后的 <c>READ_FLASH_INFO</c> 应答；逐字节原始内容仍保留在会话自己的记录上。</para></param>
    /// <returns>The same geometry with the page size and capacity also expressed in bytes.
    /// <para>同一几何，并把页大小与容量同时以字节表示。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="info"/> is <see langword="null"/>.
    /// <para><paramref name="info"/> 为 <see langword="null"/>。</para></exception>
    public static RockchipStorageGeometry From(RkFlashInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new RockchipStorageGeometry(info.SectorCount, info.SectorSize, info.Size, info.BlockSizeSectors,
            info.BlockSizeBytes, info.BlockCount, info.PageSizeSectors, info.PageSizeSectors * info.SectorSize,
            info.EccBits, info.ManufacturerCode, info.ManufacturerName, info.FlashChips);
    }

    /// <summary>
    /// Renders the geometry as one stable English line per value: the capacity when the device declared sectors, then
    /// the erase block, page size and flash vendor it declared together with the block geometry.
    /// <para>把几何渲染为一项一行稳定的英文：设备声明了扇区时给出容量，随后是它随块几何一并声明的擦除块、页大小与闪存厂商。</para>
    /// </summary>
    /// <returns>The lines in that order; empty when the medium reported neither a capacity nor block geometry.
    /// <para>按该顺序排列的行；介质既未上报容量也未上报块几何时为空。</para></returns>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>(4);
        if (SectorCount > 0)
        {
            lines.Add($"Capacity={SizeBytes} bytes ({SectorCount} sectors x {SectorSize} B)");
        }

        if (BlockSizeSectors > 0)
        {
            lines.Add($"EraseBlock={BlockSizeBytes / 1024} KiB");
            lines.Add($"PageSize={PageSizeBytes} B");
            lines.Add($"FlashVendor={ManufacturerName}");
        }

        return lines;
    }
}

/// <summary>
/// One medium a probe found: its selector ordinal, its vendor name, the wire bit <c>CHANGE_STORAGE</c> carried and the
/// geometry it reported after the read-back mask proved the switch.
/// <para>探测找到的一个介质：选择框序号、厂商名称、<c>CHANGE_STORAGE</c> 携带的线上位，以及读回掩码证明切换成功后它上报的几何。</para>
/// </summary>
/// <param name="Ordinal">The position in the vendor selector table (<see cref="RkdlStorage.Names"/>).
/// <para>在厂商选择表（<see cref="RkdlStorage.Names"/>）中的位置。</para></param>
/// <param name="Medium">The vendor medium name, such as <c>EMMC</c>.
/// <para>厂商介质名，如 <c>EMMC</c>。</para></param>
/// <param name="WireBit">The bit <c>CHANGE_STORAGE</c> carried for this medium, taken from
/// <see cref="RkdlStorage.WireBits"/>. <para>该介质在 <c>CHANGE_STORAGE</c> 中携带的位，取自
/// <see cref="RkdlStorage.WireBits"/>。</para></param>
/// <param name="Mask">The <c>READ_STORAGE</c> mask the device answered after the switch, always
/// <c>1 &lt;&lt; WireBit</c> for a medium that made it into this record.
/// <para>切换后设备应答的 <c>READ_STORAGE</c> 掩码；能进入本记录的介质恒为 <c>1 &lt;&lt; WireBit</c>。</para></param>
/// <param name="Geometry">The geometry the medium reported. <para>该介质上报的几何。</para></param>
public sealed record RockchipMediumGeometry(int Ordinal, string Medium, int WireBit, uint Mask,
    RockchipStorageGeometry Geometry);

/// <summary>
/// The outcome of probing every medium the vendor table offers: the medium the device started on, the media that
/// proved present, the English notes for the media that did not, and whether the device was switched back.
/// <para>探测厂商表全部介质的结果：设备出发时的介质、被证明存在的介质、未成立介质的英文记录，以及设备是否已切回。</para>
/// </summary>
/// <param name="InitialMask">The <c>READ_STORAGE</c> mask the device answered before the probe switched anything.
/// <para>探测切换任何介质之前设备应答的 <c>READ_STORAGE</c> 掩码。</para></param>
/// <param name="InitialOrdinal">The selector ordinal <paramref name="InitialMask"/> names, or <c>-1</c> when it names
/// no single medium of the vendor table. <para><paramref name="InitialMask"/> 指明的选择框序号；不指向厂商表中单一介质时为
/// <c>-1</c>。</para></param>
/// <param name="InitialMedium">The stable name of <paramref name="InitialMask"/>, or its raw hexadecimal text when the
/// mask names no single medium. <para><paramref name="InitialMask"/> 的稳定名称；掩码不指向单一介质时为其原始十六进制文本。</para></param>
/// <param name="Media">The media that reported geometry, in selector order; the caller puts
/// <paramref name="InitialOrdinal"/> first when it renders the current medium first.
/// <para>上报了几何的介质，按选择框顺序排列；调用方若要先渲染当前介质，把 <paramref name="InitialOrdinal"/> 提到最前即可。</para></param>
/// <param name="Notes">Stable English notes for media whose switch or geometry read failed, and for media that
/// answered but reported no capacity; empty when every medium was served. A medium the read-back mask does not prove
/// is skipped without a note, because that is the ordinary answer of an absent medium.
/// <para>对切换或几何读取失败的介质，以及已应答却未上报容量的介质给出的稳定英文记录；每个介质都被服务时为空。读回掩码未
/// 证明的介质会被静默跳过，因为那是缺失介质的正常应答。</para></param>
/// <param name="Restored">Whether the device was switched back to <paramref name="InitialOrdinal"/> and the read-back
/// mask verified it. <para>设备是否已切回 <paramref name="InitialOrdinal"/> 且读回掩码验证通过。</para></param>
/// <param name="RestoreError">The stable English reason the device was not switched back, or
/// <see langword="null"/> after a verified restore. <para>未能切回的稳定英文原因；已验证切回时为
/// <see langword="null"/>。</para></param>
public sealed record RockchipStorageProbe(uint InitialMask, int InitialOrdinal, string InitialMedium,
    IReadOnlyList<RockchipMediumGeometry> Media, IReadOnlyList<string> Notes, bool Restored, string? RestoreError);

/// <summary>
/// The storage state the device answers right now: the mask, the medium it names and that medium's geometry.
/// <para>设备当前应答的存储状态：掩码、掩码指明的介质与该介质的几何。</para>
/// </summary>
/// <param name="Mask">The raw <c>READ_STORAGE</c> bitmask. <para>原始的 <c>READ_STORAGE</c> 位掩码。</para></param>
/// <param name="Ordinal">The selector ordinal the mask names, or <c>-1</c> when it names no single medium.
/// <para>掩码指明的选择框序号；不指向单一介质时为 <c>-1</c>。</para></param>
/// <param name="Medium">The medium name, such as <c>EMMC</c>, or the raw mask text when it names no single medium.
/// <para>介质名（如 <c>EMMC</c>）；不指向单一介质时为原始掩码文本。</para></param>
/// <param name="Geometry">The geometry the medium reported. <para>该介质上报的几何。</para></param>
public sealed record RockchipStorageState(uint Mask, int Ordinal, string Medium, RockchipStorageGeometry Geometry)
{
    /// <summary>
    /// Gets whether <see cref="Mask"/> names exactly one medium of the vendor table.
    /// <para>获取 <see cref="Mask"/> 是否精确指明厂商表中的一个介质。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="Ordinal"/> is not negative.
    /// <para><see cref="Ordinal"/> 非负时返回 <see langword="true"/>。</para></value>
    public bool IsNamed => Ordinal >= 0;
}

/// <summary>
/// The verified result of one storage switch: the bit that was sent, the mask it should have produced, and the mask the
/// device answered.
/// <para>一次存储切换的验证结果：发送的位、它应产生的掩码，以及设备应答的掩码。</para>
/// </summary>
/// <param name="WireBit">The bit <c>CHANGE_STORAGE</c> carried. <para><c>CHANGE_STORAGE</c> 携带的位。</para></param>
/// <param name="ExpectedMask">The mask a served medium answers, <c>1 &lt;&lt; WireBit</c>.
/// <para>被服务的介质会应答的掩码，即 <c>1 &lt;&lt; WireBit</c>。</para></param>
/// <param name="Mask">The <c>READ_STORAGE</c> mask the device answered after the switch.
/// <para>切换后设备应答的 <c>READ_STORAGE</c> 掩码。</para></param>
/// <param name="Ordinal">The selector ordinal <paramref name="Mask"/> names, or <c>-1</c> when it names no single
/// medium. <para><paramref name="Mask"/> 指明的选择框序号；不指向单一介质时为 <c>-1</c>。</para></param>
/// <param name="Medium">The medium name of <paramref name="Mask"/>, or its raw mask text.
/// <para><paramref name="Mask"/> 对应的介质名，或原始掩码文本。</para></param>
/// <param name="Verified">Whether <paramref name="Mask"/> equals <paramref name="ExpectedMask"/>, which is the only
/// proof the device actually serves the medium it acknowledged.
/// <para><paramref name="Mask"/> 是否等于 <paramref name="ExpectedMask"/>；这是设备真正服务所应答介质的唯一证明。</para></param>
public sealed record RockchipStorageSwitch(int WireBit, uint ExpectedMask, uint Mask, int Ordinal, string Medium,
    bool Verified);

/// <summary>
/// The information commands <c>Mask ROM</c> and a loader both answer, plus the storage probe a loader additionally
/// makes possible.
/// <para><c>Mask ROM</c> 与 loader 都能应答的信息类命令，以及只有 loader 才能完成的存储探测。</para>
/// </summary>
/// <param name="Stage">The stage the device's USB descriptor reports. <para>设备 USB 描述符报告的阶段。</para></param>
/// <param name="Capability">The decoded <c>READ_CAPABILITY</c> word, whose raw bytes stay verbatim on
/// <see cref="RkCapability.Raw"/>. <para>解码后的 <c>READ_CAPABILITY</c> 能力字，其原始字节保留在
/// <see cref="RkCapability.Raw"/> 中。</para></param>
/// <param name="ChipId">The chip ID <c>READ_CHIP_INFO</c> reported in wire order.
/// <para><c>READ_CHIP_INFO</c> 按线上顺序报告的芯片 ID。</para></param>
/// <param name="ChipTag">The four-character ASCII tag exactly as the device sent it, such as <c>8853</c> for
/// <c>RK3588</c>. <para>设备原样发送的四字符 ASCII 标签，例如 <c>RK3588</c> 的 <c>8853</c>。</para></param>
/// <param name="ChipName">The display model name decoded from <paramref name="ChipId"/>.
/// <para>由 <paramref name="ChipId"/> 解码出的显示型号。</para></param>
/// <param name="ChipRevision">The chip revision the device reported.
/// <para>设备报告的芯片版本。</para></param>
/// <param name="FlashId">The raw <c>READ_FLASH_ID</c> bytes, at least five long.
/// <para>原始的 <c>READ_FLASH_ID</c> 字节，至少 5 字节。</para></param>
/// <param name="FlashIdHex">The upper-case hexadecimal spelling of <paramref name="FlashId"/>.
/// <para><paramref name="FlashId"/> 的大写十六进制文本。</para></param>
/// <param name="IsEmmc">Whether <paramref name="FlashId"/> starts with the marker that identifies an eMMC medium, the
/// test that selects the whole-media erase strategy. <para><paramref name="FlashId"/> 是否以 eMMC 介质标识开头；整介质
/// 擦除策略正是据此选择。</para></param>
/// <param name="Storages">The storage probe, or <see langword="null"/> when the device answered no storage command
/// because no loader runs yet. <para>存储探测结果；设备因尚未运行 loader 而不应答存储命令时为
/// <see langword="null"/>。</para></param>
/// <param name="StorageError">The stable English reason no storage command was answered, or <see langword="null"/>
/// when the probe ran. <para>未应答任何存储命令的稳定英文原因；探测已执行时为 <see langword="null"/>。</para></param>
public sealed record RockchipDeviceInfo(RkdlDeviceMode Stage, RkCapability Capability, uint ChipId, string ChipTag,
    string ChipName, uint ChipRevision, byte[] FlashId, string FlashIdHex, bool IsEmmc,
    RockchipStorageProbe? Storages, string? StorageError)
{
    /// <summary>
    /// Gets the storage mask the probe read, or <see langword="null"/> when no storage command was answered.
    /// <para>获取探测读到的存储掩码；未应答任何存储命令时为 <see langword="null"/>。</para>
    /// </summary>
    /// <value>The mask <see cref="RockchipStorageProbe.InitialMask"/> carries.
    /// <para><see cref="RockchipStorageProbe.InitialMask"/> 携带的掩码。</para></value>
    public uint? StorageMask => Storages?.InitialMask;

    /// <summary>
    /// Gets whether the device answered the storage commands, that is whether a loader runs.
    /// <para>获取设备是否应答存储命令，即是否有 loader 在运行。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="Storages"/> is present.
    /// <para><see cref="Storages"/> 存在时返回 <see langword="true"/>。</para></value>
    public bool HasStorage => Storages is not null;

    /// <summary>
    /// Renders the whole answer as stable English lines in the device-capability style: the capability word and its
    /// named bits, the chip model, the flash ID and then one line per reported medium geometry.
    /// <para>按设备能力样式把整个应答渲染为稳定的英文行：能力字与其命名位、芯片型号、flash ID，以及每个上报介质的几何各一行。</para>
    /// </summary>
    /// <returns>The lines in that order. <para>按该顺序排列的行。</para></returns>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>(12);
        lines.Add($"Capability=0x{Convert.ToHexString(Capability.Raw)}");
        lines.AddRange(Capability.Describe());
        lines.Add($"Chip={ChipName}");
        lines.Add($"FlashId=0x{FlashIdHex}");
        if (Storages is null)
        {
            if (StorageError is { } storageError)
            {
                lines.Add($"Storage={storageError}");
            }

            return lines;
        }

        lines.Add($"Storage={Storages.InitialMedium}");
        foreach (var medium in Storages.Media)
        {
            foreach (var geometryLine in medium.Geometry.Describe())
            {
                lines.Add($"Storage[{medium.Medium}]: {geometryLine}");
            }
        }

        foreach (var note in Storages.Notes)
        {
            lines.Add($"Storage: {note}");
        }

        return lines;
    }
}

/// <summary>
/// The table a medium's partitions were decoded from.
/// <para>介质分区所依据的分区表来源。</para>
/// </summary>
public enum RockchipPartitionSource
{
    /// <summary>The medium carries neither a readable GPT nor a parseable parameter block.
    /// <para>介质既没有可读 GPT，也没有可解析的 parameter 块。</para></summary>
    None = 0,

    /// <summary>The GPT at LBA 0..33 supplied the partitions. <para>由 LBA 0..33 的 GPT 提供分区。</para></summary>
    Gpt = 1,

    /// <summary>The vendor parameter block at LBA 0x2000 supplied the partitions.
    /// <para>由 LBA 0x2000 的厂商 parameter 块提供分区。</para></summary>
    Parameter = 2,
}

/// <summary>
/// One partition row read from a medium: the name the table records, and its start and size in the protocol's
/// 512-byte sectors.
/// <para>从某个介质读到的一条分区行：表内记录的名称，以及以协议 512 字节扇区表示的起始位置与大小。</para>
/// </summary>
/// <param name="Name">The partition name; a parameter entry keeps its trailing <c>:grow</c> marker as recorded.
/// <para>分区名；parameter 条目保留其记录的尾部 <c>:grow</c> 标记。</para></param>
/// <param name="OffsetSectors">The first sector of the partition, clamped to the largest value whose byte offset still
/// fits a signed 64-bit address. <para>分区起始扇区；若字节偏移会超出有符号 64 位地址，则收敛到仍能容纳的最大值。</para></param>
/// <param name="SizeSectors">The sector count of the partition, clamped like <paramref name="OffsetSectors"/>; a
/// parameter grow entry reports the vendor all-ones sentinel. <para>分区扇区数，收敛方式与
/// <paramref name="OffsetSectors"/> 相同；parameter 的 grow 条目上报厂商的全一哨兵值。</para></param>
public sealed record RockchipPartitionEntry(string Name, long OffsetSectors, long SizeSectors)
{
    /// <summary>Gets the first byte of the partition. <para>获取分区首字节。</para></summary>
    /// <value><see cref="OffsetSectors"/> scaled by the 512-byte protocol sector.
    /// <para><see cref="OffsetSectors"/> 按 512 字节协议扇区缩放的结果。</para></value>
    public long OffsetBytes => OffsetSectors * RkdlConstants.SectorSize;

    /// <summary>Gets the size of the partition in bytes. <para>获取分区字节数。</para></summary>
    /// <value><see cref="SizeSectors"/> scaled by the 512-byte protocol sector.
    /// <para><see cref="SizeSectors"/> 按 512 字节协议扇区缩放的结果。</para></value>
    public long SizeBytes => SizeSectors * RkdlConstants.SectorSize;
}

/// <summary>
/// The GPT evidence the session reported for one medium, kept apart from the rows because it only exists when the GPT
/// answered.
/// <para>会话为某个介质上报的 GPT 证据；它只在 GPT 应答时存在，因此与分区行分开保留。</para>
/// </summary>
/// <param name="TotalSectors">The media sector count <c>READ_FLASH_INFO</c> reported for that medium.
/// <para><c>READ_FLASH_INFO</c> 为该介质上报的扇区数。</para></param>
/// <param name="HeaderCrcValid">Whether the primary header CRC-32 matches its stored value.
/// <para>主表头 CRC-32 是否与存储值相符。</para></param>
/// <param name="EntriesCrcValid">Whether the entry-array CRC-32 matches its stored value.
/// <para>条目数组 CRC-32 是否与存储值相符。</para></param>
public sealed record RockchipGptEvidence(long TotalSectors, bool HeaderCrcValid, bool EntriesCrcValid);

/// <summary>
/// The partition table one medium yielded, together with the evidence and the stable English note that describe where
/// it came from. <para>某个介质给出的分区表，连同描述其来源的证据与稳定英文记录。</para>
/// </summary>
/// <param name="Ordinal">The position of the medium in the vendor selector table.
/// <para>该介质在厂商选择表中的位置。</para></param>
/// <param name="Medium">The vendor medium name. <para>厂商介质名。</para></param>
/// <param name="WireBit">The bit <c>CHANGE_STORAGE</c> carried for the medium.
/// <para>该介质在 <c>CHANGE_STORAGE</c> 中携带的位。</para></param>
/// <param name="Source">The table the rows were decoded from. <para>分区行所依据的分区表。</para></param>
/// <param name="Geometry">The geometry the medium reported. <para>该介质上报的几何。</para></param>
/// <param name="Gpt">The GPT evidence, or <see langword="null"/> when no GPT answered.
/// <para>GPT 证据；没有 GPT 应答时为 <see langword="null"/>。</para></param>
/// <param name="Partitions">The partition rows in table order; empty when the medium carries no table.
/// <para>按表内顺序排列的分区行；介质没有分区表时为空。</para></param>
/// <param name="Detail">A stable English note about the source: the fallback reason, or <see langword="null"/> when the
/// GPT supplied the table. <para>关于来源的稳定英文记录：回退原因；GPT 直接提供分区表时为 <see langword="null"/>。</para></param>
public sealed record RockchipMediumPartitions(int Ordinal, string Medium, int WireBit,
    RockchipPartitionSource Source, RockchipStorageGeometry Geometry, RockchipGptEvidence? Gpt,
    IReadOnlyList<RockchipPartitionEntry> Partitions, string? Detail);

/// <summary>
/// The partition sweep across every medium the loader can reach: the medium the device started on, one table per
/// medium that answered, the English notes for the media that did not, and whether the device was switched back.
/// <para>跨 loader 能到达的每个介质的分区遍历：设备出发时的介质、每个应答介质的分区表、未应答介质的英文记录，以及设备是否
/// 已切回。</para>
/// </summary>
/// <param name="InitialMask">The <c>READ_STORAGE</c> mask the sweep started from.
/// <para>遍历开始时设备应答的 <c>READ_STORAGE</c> 掩码。</para></param>
/// <param name="InitialOrdinal">The selector ordinal that mask names, or <c>-1</c>.
/// <para>该掩码指明的选择框序号；无法命名时为 <c>-1</c>。</para></param>
/// <param name="InitialMedium">The stable name of the start mask, or its raw mask text.
/// <para>起始掩码的稳定名称，或原始掩码文本。</para></param>
/// <param name="Media">The tables that were read, in selector order.
/// <para>已读取的分区表，按选择框顺序排列。</para></param>
/// <param name="Notes">Stable English notes for media that failed before a table could be read; empty when every
/// reached medium answered. <para>在读到分区表之前就失败的介质的稳定英文记录；每个到达的介质都应答时为空。</para></param>
/// <param name="Restored">Whether the device was switched back to <paramref name="InitialOrdinal"/> and the read-back
/// mask verified it. <para>设备是否已切回 <paramref name="InitialOrdinal"/> 且读回掩码验证通过。</para></param>
/// <param name="RestoreError">The stable English reason the device was not switched back, or
/// <see langword="null"/> after a verified restore. <para>未能切回的稳定英文原因；已验证切回时为
/// <see langword="null"/>。</para></param>
public sealed record RockchipPartitionReport(uint InitialMask, int InitialOrdinal, string InitialMedium,
    IReadOnlyList<RockchipMediumPartitions> Media, IReadOnlyList<string> Notes, bool Restored, string? RestoreError)
{
    /// <summary>
    /// Gets the total number of partition rows across every medium that answered.
    /// <para>获取所有应答介质的分区行总数。</para>
    /// </summary>
    /// <value>The sum of <see cref="RockchipMediumPartitions.Partitions"/> counts.
    /// <para><see cref="RockchipMediumPartitions.Partitions"/> 计数之和。</para></value>
    public int PartitionCount
    {
        get
        {
            var total = 0;
            foreach (var medium in Media)
            {
                total += medium.Partitions.Count;
            }

            return total;
        }
    }
}

/// <summary>
/// Rockchip RKDL operations orchestrated inside Comm: the host names the device verb it wants and Comm owns the
/// command sequencing, the storage switches, the read-back mask verification, the file staging and the progress it
/// reports, so no raw protocol call site is left in the host. Every entry takes the session the caller's lease opened
/// and never opens, settles or releases a device of its own.
/// <para>在 Comm 内部编排的瑞芯微 RKDL 操作：宿主只点名要执行的设备动作，命令编排、存储切换、读回掩码校验、文件暂存与
/// 进度上报都由 Comm 持有，宿主不再保留任何原始协议调用点。每个入口都接收调用方租约打开的会话，绝不自行打开、稳定持有或
/// 释放设备。</para>
/// </summary>
public static class RockchipOperations
{
    /// <summary>
    /// Reads only the chip identity: one read-only command, with no capability query and no storage probe, so a caller
    /// that needs nothing but the model never pays the multi-medium switching cost of the full device-info read.
    /// <para>只读取芯片身份：一条只读命令，不查询能力也不探测存储，因此只需要型号的调用方不必承担完整设备信息读取的
    /// 多介质切换代价。</para>
    /// </summary>
    /// <param name="session">The RKDL session to read from. <para>要读取的 RKDL 会话。</para></param>
    /// <param name="cancellationToken">Cancels before the command starts. <para>在命令开始前取消。</para></param>
    /// <returns>The chip identity the device reported. <para>设备上报的芯片身份。</para></returns>
    public static Task<RkChipInfo> ReadChipIdentityAsync(RkdlSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(session.ReadChipInfo, cancellationToken);
    }

    /// <summary>Reads only the chip model name, without the capability query and storage probe.
    /// <para>只读取芯片型号名称，不查询能力也不探测存储。</para></summary>
    /// <param name="session">The RKDL session to read from. <para>要读取的 RKDL 会话。</para></param>
    /// <param name="cancellationToken">Cancels before the command starts. <para>在命令开始前取消。</para></param>
    /// <returns>The model name, or an empty string when the device reported none.
    /// <para>型号名称；设备未上报时为空字符串。</para></returns>
    public static async Task<string> ReadChipNameAsync(RkdlSession session,
        CancellationToken cancellationToken = default)
    {
        var chip = await ReadChipIdentityAsync(session, cancellationToken).ConfigureAwait(false);
        return chip.ChipName;
    }

    /// <summary>
    /// Reports whether the endpoint answered as a Rockchip device and whether its loader answers the readiness
    /// probe, which is the two-question liveness check callers use before offering loader actions.
    /// <para>报告端点是否以 Rockchip 设备应答，以及其 loader 是否应答就绪探测——这正是调用方在提供 loader 动作之前使用的
    /// 两问存活检查。</para>
    /// </summary>
    /// <param name="session">The RKDL session to probe. <para>要探测的 RKDL 会话。</para></param>
    /// <param name="cancellationToken">Cancels before the probe starts. <para>在探测开始前取消。</para></param>
    /// <returns><see langword="true"/> when both questions answer yes.
    /// <para>两个问题都回答是时为 <see langword="true"/>。</para></returns>
    public static Task<bool> IsReadyAsync(RkdlSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => session.IsRockchipDevice() && session.TestDeviceReady(out _, out _), cancellationToken);
    }

    /// <summary>
    /// Sends one DEVICE_RESET to a device already running the RKDL loader, which is how the host reboots it.
    /// <para>向已运行 RKDL loader 的设备发出一条 DEVICE_RESET，宿主用它重启设备。</para>
    /// </summary>
    /// <param name="session">The RKDL session to reset. <para>要复位的 RKDL 会话。</para></param>
    /// <param name="cancellationToken">Cancels before the command starts. <para>在命令开始前取消。</para></param>
    /// <returns>The device's reset acknowledgement code. <para>设备的复位确认码。</para></returns>
    public static Task<int> ResetDeviceAsync(RkdlSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => session.ResetDevice(), cancellationToken);
    }

    /// <summary>
    /// Downloads the RKDL loader image and returns the transition offer the device layer uses to re-observe the
    /// re-enumerated endpoint. <para>下载 RKDL loader 镜像，并返回设备层用来重新观测重枚举端点的转换提议。</para>
    /// </summary>
    /// <param name="session">The maskrom or loader session that receives the image.
    /// <para>接收该镜像的 maskrom 或 loader 会话。</para></param>
    /// <param name="loaderImage">The loader image bytes. <para>loader 镜像字节。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消该传输。</para></param>
    /// <returns>The transition offer describing the expected re-enumeration.
    /// <para>描述预期重枚举的转换提议。</para></returns>
    public static async Task<RkdlLoaderTransitionOffer> DownloadLoaderAsync(RkdlSession session,
        ReadOnlyMemory<byte> loaderImage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await session.DownloadBootLoaderAsync(loaderImage.ToArray(), cancellationToken).ConfigureAwait(false);
        return session.CreateLoaderTransitionOffer();
    }
    /// <summary>
    /// The exact confirmation phrase every destructive operation requires: the firmware-side maintenance sub codes of
    /// <see cref="RkdlSession"/> accept nothing else, and the erase entries here refuse before any byte reaches the
    /// device. <para>每个破坏性操作要求的精确确认短语：<see cref="RkdlSession"/> 的固件侧维护子码只接受该短语，本文件中的
    /// 擦除入口在任何字节到达设备之前即拒绝。</para>
    /// </summary>
    public const string WipeConfirmationPhrase = "WIPE";

    /// <summary>
    /// The completion budget, in milliseconds, one firmware-side maintenance operation is granted by default.
    /// <para>一次固件侧维护操作默认获得的完成预算（毫秒）。</para>
    /// </summary>
    public const int DefaultMaintenanceTimeoutMs = 120_000;

    /// <summary>The flash LBA the vendor tools persist the wrapped parameter block at. <para>厂商工具持久化封装 parameter 块的闪存 LBA。</para></summary>
    private const int ParameterBlockLba = 0x2000;

    /// <summary>The sector count read back from the parameter LBA, the window the vendor loader allocates.
    /// <para>从 parameter LBA 回读的扇区数，即厂商 loader 分配的窗口。</para></summary>
    private const int ParameterBlockSectors = 512;

    /// <summary>The little-endian <c>PARM</c> container magic. <para>小端 <c>PARM</c> 容器魔数。</para></summary>
    private const uint ParameterContainerMagic = 0x4D524150;

    /// <summary>The container header length: the magic plus the payload-length field.
    /// <para>容器头部长度：魔数加负载长度字段。</para></summary>
    private const int ParameterContainerHeaderLength = 8;

    /// <summary>The largest parameter payload the parser accepts, so a crafted block cannot pin the parse.
    /// <para>解析器接受的负载上限，使伪造的数据块无法拖住解析。</para></summary>
    private const int MaxParameterTextBytes = 64 * 1024;

    /// <summary>The largest number of partition rows one parameter block may yield.
    /// <para>一个 parameter 块最多能给出的分区行数。</para></summary>
    private const int MaxParameterPartitions = 256;

    /// <summary>The largest length one <c>size@offset(name)</c> segment may have.
    /// <para>一个 <c>size@offset(name)</c> 片段的最大长度。</para></summary>
    private const int MaxParameterEntryLength = 1024;

    /// <summary>The vendor grow sentinel a trailing <c>-</c> size is stored as.
    /// <para>尾随 <c>-</c> 大小存储的厂商 grow 哨兵值。</para></summary>
    private const long GrowSectorCount = 0xFFFFFFFF;

    /// <summary>The highest storage wire bit a switch may name; higher values would shift the mask out of its width.
    /// <para>切换可指名的最高存储线上位；更高的取值会让掩码位移超出其位宽。</para></summary>
    private const int MaxWireBit = 31;

    /// <summary>
    /// Reboots the device back into mask ROM mode through <c>DEVICE_RESET</c> with the mask-ROM sub code, which is how
    /// the vendor tool returns a loader device to the boot ROM.
    /// <para>通过携带 mask ROM 子码的 <c>DEVICE_RESET</c> 让设备重启回 Mask ROM 模式，厂商工具正是这样把 loader 设备送回
    /// boot ROM。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="cancellationToken">Checked before the command is written; it does not interrupt the in-flight bulk
    /// transfer. <para>在写出命令之前检查；不会打断进行中的批量传输。</para></param>
    /// <returns>A task completing when the device acknowledged the reset. <para>设备确认复位后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The device answered a failure status.
    /// <para>设备应答了失败状态。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task RebootMaskRomAsync(RkdlSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(session.RebootMaskRom, cancellationToken);
    }

    /// <summary>
    /// Reads the information commands mask ROM answers as well as a loader does — the capability word, the chip
    /// identity and the flash ID — and then probes the storage media a loader exposes, so one call fills the status
    /// line and the read-only information panel.
    /// <para>读取 Mask ROM 与 loader 都能应答的信息类命令——能力字、芯片身份与 flash ID——随后探测 loader 才提供的存储
    /// 介质，因此一次调用即可填满状态行与只读信息面板。</para>
    /// </summary>
    /// <remarks>
    /// The storage commands are a loader answer, so a device that answers none of them is reported through
    /// <see cref="RockchipDeviceInfo.Storages"/> and <see cref="RockchipDeviceInfo.StorageError"/> instead of an
    /// exception: the chip is still identified while the loader is missing.
    /// <para>存储命令属于 loader 的应答，因此完全不应答它们的设备经 <see cref="RockchipDeviceInfo.Storages"/> 与
    /// <see cref="RockchipDeviceInfo.StorageError"/> 报告，而不是抛出异常：loader 缺失时芯片身份仍然可得。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="cancellationToken">Checked before each command and each storage switch.
    /// <para>每条命令与每次介质切换之前检查。</para></param>
    /// <returns>The decoded information answer and the storage probe, when a loader could answer it.
    /// <para>解码后的信息应答，以及 loader 能应答时的存储探测结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">A device-information command was refused.
    /// <para>某条设备信息命令被拒绝。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<RockchipDeviceInfo> ReadDeviceInfoAsync(RkdlSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ReadDeviceInfo(session, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Switches the device through every medium of the vendor table, keeps the media whose read-back mask proves the
    /// switch and reports the geometry each one declares, then switches the device back to the medium it started on.
    /// <para>让设备依次切换厂商表的每个介质，保留读回掩码证明切换成功的介质并报告其声明的几何，最后把设备切回出发时的介质。</para>
    /// </summary>
    /// <remarks>
    /// The device acknowledges <c>CHANGE_STORAGE</c> even for media it cannot serve, so only the read-back mask proves
    /// a medium; a medium the mask does not prove is skipped without a note, and one that answers but reports no
    /// capacity, or whose switch fails, is recorded in <see cref="RockchipStorageProbe.Notes"/> instead of ending the
    /// probe. <para>设备对无法服务的介质也会应答 <c>CHANGE_STORAGE</c> 成功，因此只有读回掩码能证明介质；掩码未证明的介质
    /// 静默跳过，已应答却未上报容量的介质以及切换失败的介质则记录在 <see cref="RockchipStorageProbe.Notes"/> 中，而不终止探测。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="progress">Optional synchronous progress sink. <para>可选的同步进度接收器。</para></param>
    /// <param name="cancellationToken">Checked before each medium is switched.
    /// <para>在切换每个介质之前检查。</para></param>
    /// <returns>The start mask, the proved media and the restore verdict.
    /// <para>起始掩码、被证明的介质与切回结论。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The start mask could not be read, so the probe never started.
    /// <para>无法读取起始掩码，探测未开始。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<RockchipStorageProbe> ProbeStoragesAsync(RkdlSession session,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ProbeStorages(session, progress, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Reads the storage bitmask and the geometry of the medium it names, the pair the storage line and the selector
    /// need. <para>读取存储位掩码与掩码所指介质的几何，即存储行与选择框所需的一对取值。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="cancellationToken">Checked before each command. <para>每条命令之前检查。</para></param>
    /// <returns>The mask, the medium it names and that medium's geometry.
    /// <para>掩码、掩码指明的介质与各该介质的几何。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException"><c>READ_STORAGE</c> or <c>READ_FLASH_INFO</c> was refused, including the empty
    /// storage bitmask case. <para><c>READ_STORAGE</c> 或 <c>READ_FLASH_INFO</c> 被拒绝，包括存储位掩码为零的情形。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<RockchipStorageState> GetStorageAsync(RkdlSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ReadStorage(session), cancellationToken);
    }

    /// <summary>
    /// Switches the active medium and verifies the switch by reading the bitmask back, because the device
    /// acknowledges <c>CHANGE_STORAGE</c> even when it cannot serve the requested medium.
    /// <para>切换当前介质并读回位掩码校验切换结果，因为设备即使无法服务所请求的介质也会应答 <c>CHANGE_STORAGE</c> 成功。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="wireBit">The medium's wire bit from <see cref="RkdlStorage.WireBits"/>, <c>0</c> through
    /// <c>31</c>, the widest shift the mask can carry. <para>介质在 <see cref="RkdlStorage.WireBits"/> 中的线上位，
    /// 取值 <c>0</c> 到 <c>31</c>，即掩码能承载的最宽位移。</para></param>
    /// <param name="cancellationToken">Checked before the switch is written.
    /// <para>在写出切换命令之前检查。</para></param>
    /// <returns>The sent bit, the expected mask and the mask the device answered; a mismatch reports
    /// <see cref="RockchipStorageSwitch.Verified"/> as <see langword="false"/> rather than throwing.
    /// <para>发送的位、预期掩码与设备应答的掩码；不匹配时以 <see cref="RockchipStorageSwitch.Verified"/> 为
    /// <see langword="false"/> 报告而不抛出。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="wireBit"/> is negative or above <c>31</c>.
    /// <para><paramref name="wireBit"/> 为负或超过 <c>31</c>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException"><c>CHANGE_STORAGE</c> or <c>READ_STORAGE</c> reported a failure status.
    /// <para><c>CHANGE_STORAGE</c> 或 <c>READ_STORAGE</c> 报告失败状态。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<RockchipStorageSwitch> SwitchStorageAsync(RkdlSession session, int wireBit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(wireBit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(wireBit, MaxWireBit);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => SwitchStorage(session, wireBit), cancellationToken);
    }

    /// <summary>
    /// Sweeps every medium the loader can reach, decodes each medium's GPT or falls back to the vendor parameter
    /// block, and returns the rows together with the medium they came from.
    /// <para>遍历 loader 能到达的每个介质，解码其 GPT 或在没有 GPT 时回退到厂商 parameter 块，并把分区行连同来源介质一并返回。</para>
    /// </summary>
    /// <remarks>
    /// A medium counts only when the read-back mask proves the switch, exactly as <see cref="ProbeStoragesAsync"/>
    /// requires; a medium whose mask does not verify yields no table at all, one that fails after the switch is
    /// recorded in <see cref="RockchipPartitionReport.Notes"/> and skipped, and a medium without any table produces an
    /// empty row set of its own. The device is switched back to the medium it started on.
    /// <para>只有读回掩码证明切换成功的介质才计入，与 <see cref="ProbeStoragesAsync"/> 的要求一致；掩码未通过校验的介质不产生
    /// 任何分区表，切换后失败的介质记录在 <see cref="RockchipPartitionReport.Notes"/> 中并被跳过，没有分区表的介质则给出自己的
    /// 空行集。结束时设备切回出发时的介质。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="progress">Optional synchronous progress sink, one entry per medium.
    /// <para>可选的同步进度接收器，每个介质一条。</para></param>
    /// <param name="cancellationToken">Checked before each medium is switched and before each read.
    /// <para>在切换每个介质以及每次读取之前检查。</para></param>
    /// <returns>One table per medium that answered, plus the start mask and the restore verdict.
    /// <para>每个应答介质一张分区表，并附起始掩码与切回结论。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The start mask could not be read, so the sweep never started.
    /// <para>无法读取起始掩码，遍历未开始。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<RockchipPartitionReport> ReadPartitionsAsync(RkdlSession session,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ReadPartitions(session, progress, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Erases the whole medium with the strategy the device's media needs — <c>ERASE_LBA</c> over the reported sector
    /// count for an eMMC or direct-LBA medium, <c>ERASE_FORCE</c> per block otherwise.
    /// <para>按设备介质所需的策略擦除整个介质：eMMC 或直接 LBA 介质按上报扇区数执行 <c>ERASE_LBA</c>，其余介质逐块执行
    /// <c>ERASE_FORCE</c>。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="confirmation">The exact phrase <see cref="WipeConfirmationPhrase"/>; any other value refuses the
    /// operation before any byte reaches the device. <para>精确短语 <see cref="WipeConfirmationPhrase"/>；其它取值会在任何
    /// 字节到达设备之前拒绝操作。</para></param>
    /// <param name="progress">Optional erased-unit progress; the unit is sectors on the LBA path and blocks on the block
    /// path, so the entry reports no total. <para>可选的已擦除单位进度；单位在 LBA 路径为扇区、在块路径为块，因此条目不上报
    /// 总量。</para></param>
    /// <param name="cancellationToken">Checked before each erase chunk.
    /// <para>每个擦除分块之前检查。</para></param>
    /// <returns>The number of blocks inside chunks the device answered with the bad-block status; always zero on the
    /// LBA path. <para>设备以坏块状态应答的分块所含块数；LBA 路径恒为零。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="confirmation"/> is not exactly
    /// <see cref="WipeConfirmationPhrase"/>. <para><paramref name="confirmation"/> 不是精确的
    /// <see cref="WipeConfirmationPhrase"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The geometry query failed, the reported block geometry is unusable, or an erase
    /// transaction failed. <para>几何查询失败、上报的块几何不可用，或某条擦除事务失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<int> EraseWholeFlashAsync(RkdlSession session, string confirmation,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireWipeConfirmation(confirmation);
        cancellationToken.ThrowIfCancellationRequested();
        var erased = new ErasedUnitProgress("erase", progress);
        return Task.Run(() => session.EraseAllFlash(forceBlockErase: false, progress: erased, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Erases a sector range with the strategy the addressed medium needs, the way the vendor tool picks one for a
    /// whole media. <para>按被寻址介质所需的策略擦除一段扇区，与厂商工具为整个介质选择策略的方式一致。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="address">The first sector to erase, expressed in the 512-byte protocol sectors.
    /// <para>要擦除的首个扇区，以协议 512 字节扇区表示。</para></param>
    /// <param name="sectors">The positive number of sectors to erase.
    /// <para>要擦除的正数扇区数。</para></param>
    /// <param name="confirmation">The exact phrase <see cref="WipeConfirmationPhrase"/>; any other value refuses the
    /// operation before any byte reaches the device. <para>精确短语 <see cref="WipeConfirmationPhrase"/>；其它取值会在任何
    /// 字节到达设备之前拒绝操作。</para></param>
    /// <param name="progress">Optional erased-unit progress; the unit is sectors on the LBA path and blocks on the block
    /// path, so the entry reports no total. <para>可选的已擦除单位进度；单位在 LBA 路径为扇区、在块路径为块，因此条目不上报
    /// 总量。</para></param>
    /// <param name="cancellationToken">Checked before each erase chunk.
    /// <para>每个擦除分块之前检查。</para></param>
    /// <returns>The number of blocks inside chunks the device answered with the bad-block status; always zero on the
    /// LBA path. <para>设备以坏块状态应答的分块所含块数；LBA 路径恒为零。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative or
    /// <paramref name="sectors"/> is not positive. <para><paramref name="address"/> 为负或
    /// <paramref name="sectors"/> 非正。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="confirmation"/> is not exactly
    /// <see cref="WipeConfirmationPhrase"/>. <para><paramref name="confirmation"/> 不是精确的
    /// <see cref="WipeConfirmationPhrase"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The range leaves the device geometry, the geometry query failed, or an erase
    /// transaction failed. <para>范围超出设备几何、几何查询失败，或某条擦除事务失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<int> EraseRangeAsync(RkdlSession session, long address, long sectors, string confirmation,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectors);
        RequireWipeConfirmation(confirmation);
        cancellationToken.ThrowIfCancellationRequested();
        var erased = new ErasedUnitProgress("erase", progress);
        return Task.Run(() => session.EraseRange(address, sectors, forceBlockErase: false, progress: erased,
            cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Reads the medium from <paramref name="address"/> through its last sector into a file, staging the bytes in a
    /// sibling temporary file and moving them into place only after the whole range arrived.
    /// <para>把从 <paramref name="address"/> 起到介质最后一个扇区的内容读入文件：先流式写入同目录临时文件，整段到达后才移动到
    /// 目标位置。</para>
    /// </summary>
    /// <remarks>
    /// The read is bounded by the sector count <c>READ_FLASH_INFO</c> reports at call time, so a short medium never
    /// makes the transfer address past its end. A caller that needs a narrower window uses
    /// <see cref="ReadLbaRangeToFileAsync"/>. <para>读取范围以调用时 <c>READ_FLASH_INFO</c> 上报的扇区数为界，因此较小的
    /// 介质不会让传输越界。需要更窄窗口的调用方使用 <see cref="ReadLbaRangeToFileAsync"/>。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="address">The first sector to read, expressed in the 512-byte protocol sectors.
    /// <para>要读取的首个扇区，以协议 512 字节扇区表示。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory; replaced only after the whole range
    /// arrived. <para>位于已存在目录中的目标文件；仅在整个范围到达后才被替换。</para></param>
    /// <param name="progress">Optional cumulative byte progress; one hundred percent is not publication success.
    /// <para>可选的累计字节进度；跑满 100% 不等于发布成功。</para></param>
    /// <param name="cancellationToken">Checked before each chunk and before the move.
    /// <para>每个分块以及移动之前检查。</para></param>
    /// <returns>The number of bytes the session read and published.
    /// <para>会话读出并发布的字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative or lies outside the
    /// reported medium. <para><paramref name="address"/> 为负或超出上报介质范围。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destinationPath"/> is empty or whitespace.
    /// <para><paramref name="destinationPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The geometry is unavailable, or a <c>READ_LBA</c> transaction failed.
    /// <para>几何不可用，或某条 <c>READ_LBA</c> 事务失败。</para></exception>
    /// <exception cref="IOException">The session returned fewer bytes than requested, so the destination was left
    /// untouched. <para>会话返回的字节少于请求数，目标文件未被改动。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<long> ReadLbaToFileAsync(RkdlSession session, long address, string destinationPath,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ReadLbaToFile(session, address, 0, destinationPath, progress, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Reads a bounded sector range into a file, staging the bytes in a sibling temporary file and moving them into
    /// place only after the whole range arrived.
    /// <para>把一段有界扇区范围读入文件：先流式写入同目录临时文件，整段到达后才移动到目标位置。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="address">The first sector to read, expressed in the 512-byte protocol sectors.
    /// <para>要读取的首个扇区，以协议 512 字节扇区表示。</para></param>
    /// <param name="sectors">The positive number of sectors to read. <para>要读取的正数扇区数。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory; replaced only after the whole range
    /// arrived. <para>位于已存在目录中的目标文件；仅在整个范围到达后才被替换。</para></param>
    /// <param name="progress">Optional cumulative byte progress; one hundred percent is not publication success.
    /// <para>可选的累计字节进度；跑满 100% 不等于发布成功。</para></param>
    /// <param name="cancellationToken">Checked before each chunk and before the move.
    /// <para>每个分块以及移动之前检查。</para></param>
    /// <returns>The number of bytes the session read and published.
    /// <para>会话读出并发布的字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative or
    /// <paramref name="sectors"/> is not positive, or the range leaves the reported medium.
    /// <para><paramref name="address"/> 为负、<paramref name="sectors"/> 非正，或范围超出上报介质。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destinationPath"/> is empty or whitespace.
    /// <para><paramref name="destinationPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The geometry is unavailable, or a <c>READ_LBA</c> transaction failed.
    /// <para>几何不可用，或某条 <c>READ_LBA</c> 事务失败。</para></exception>
    /// <exception cref="IOException">The session returned fewer bytes than requested, so the destination was left
    /// untouched. <para>会话返回的字节少于请求数，目标文件未被改动。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<long> ReadLbaRangeToFileAsync(RkdlSession session, long address, long sectors,
        string destinationPath, IProgress<RockchipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectors);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ReadLbaToFile(session, address, sectors, destinationPath, progress, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Writes a whole image file at <paramref name="address"/> through <c>WRITE_LBA</c>, reporting cumulative source
    /// bytes and returning the number the session actually transferred.
    /// <para>通过 <c>WRITE_LBA</c> 把整个镜像文件写入 <paramref name="address"/>，上报累计源字节数并返回会话实际传输的字节数。</para>
    /// </summary>
    /// <remarks>
    /// The image is opened read-only with sequential scanning and closed before the task completes; a short file ends
    /// at its own length and the session zero-pads only the final partial sector. The write is not confirmed by a
    /// phrase of its own because the address comes from the caller: a whole-disk image is refused by the medium's own
    /// geometry check, and the destructive whole-media entries are the ones that require
    /// <see cref="WipeConfirmationPhrase"/>.
    /// <para>镜像以只读、顺序扫描方式打开，并在任务完成前关闭；短文件以其自身长度结束，会话只在最后一个不完整扇区补零。该写入不
    /// 索取自己的确认短语，因为地址由调用方给出：整盘镜像会被介质自身的几何校验拒绝，而需要
    /// <see cref="WipeConfirmationPhrase"/> 的是本文件中那些破坏性整介质入口。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="address">The first sector to write, expressed in the 512-byte protocol sectors.
    /// <para>要写入的首个扇区，以协议 512 字节扇区表示。</para></param>
    /// <param name="imagePath">Existing local image file; never modified by this call.
    /// <para>已存在的本地镜像文件；本调用绝不修改它。</para></param>
    /// <param name="progress">Optional cumulative byte progress; one hundred percent is not verification.
    /// <para>可选的累计字节进度；跑满 100% 不等于校验通过。</para></param>
    /// <param name="cancellationToken">Checked before each chunk and before the file is opened.
    /// <para>每个分块以及打开文件之前检查。</para></param>
    /// <returns>The number of source bytes transferred, equal to the image length on success.
    /// <para>传输的源字节数，成功时等于镜像长度。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative.
    /// <para><paramref name="address"/> 为负。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is empty or whitespace.
    /// <para><paramref name="imagePath"/> 为空或仅空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="imagePath"/> does not exist.
    /// <para><paramref name="imagePath"/> 不存在。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The range leaves the device geometry, the geometry is unavailable, or a
    /// <c>WRITE_LBA</c> transaction failed. <para>范围超出设备几何、几何不可用，或某条 <c>WRITE_LBA</c> 事务失败。</para></exception>
    /// <exception cref="IOException">The image is empty, or the file shrank while it was being read.
    /// <para>镜像为空，或读取期间文件变短。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<long> WriteLbaFromFileAsync(RkdlSession session, long address, string imagePath,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => WriteLbaFromFile(session, address, imagePath, progress, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Queries the user-data sector map through the read-only <c>TEST_UNIT_READY</c> sub code, which tells the caller
    /// whether the firmware reports the user-data area as addressable.
    /// <para>通过只读的 <c>TEST_UNIT_READY</c> 子码查询用户数据扇区映射，用于告知调用方固件是否报告用户数据区可寻址。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="cancellationToken">Checked before the query is written.
    /// <para>在写出查询之前检查。</para></param>
    /// <returns><see langword="true"/> when the device answered ready. <para>设备应答就绪时返回 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The transaction failed. <para>事务失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<bool> GetUserSectorMapAsync(RkdlSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(session.GetUserSectorMap, cancellationToken);
    }

    /// <summary>
    /// Erases the system disk through the device firmware's own <c>TEST_UNIT_READY</c> erase-system sub code, the
    /// vendor tool's "erase system disk" entry. <para>通过设备固件自身的 <c>TEST_UNIT_READY</c> 擦除系统盘子码擦除系统盘，
    /// 即厂商工具的“擦除系统盘”入口。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="confirmation">The exact phrase <see cref="WipeConfirmationPhrase"/>; any other value refuses the
    /// operation before any byte reaches the device. <para>精确短语 <see cref="WipeConfirmationPhrase"/>；其它取值会在任何
    /// 字节到达设备之前拒绝操作。</para></param>
    /// <param name="timeoutMs">The positive completion budget in milliseconds.
    /// <para>正数的完成预算（毫秒）。</para></param>
    /// <param name="progress">Optional firmware-reported progress; the entry reports no total until the device does.
    /// <para>可选的固件上报进度；在设备给出总量之前条目不上报总量。</para></param>
    /// <param name="cancellationToken">Checked before the command and at every poll.
    /// <para>在写出命令之前以及每次轮询时检查。</para></param>
    /// <returns>A task completing when the firmware reported the erase finished.
    /// <para>固件报告擦除完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="confirmation"/> is not exactly
    /// <see cref="WipeConfirmationPhrase"/>. <para><paramref name="confirmation"/> 不是精确的
    /// <see cref="WipeConfirmationPhrase"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 非正。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The transaction failed or the operation did not complete in time.
    /// <para>事务失败或操作未在时限内完成。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task EraseSystemDiskAsync(RkdlSession session, string confirmation,
        int timeoutMs = DefaultMaintenanceTimeoutMs, IProgress<RockchipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireWipeConfirmation(confirmation);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        cancellationToken.ThrowIfCancellationRequested();
        var reported = new SubCodeProgress("maintenance", progress);
        return Task.Run(() => session.EraseSystemDiskBySubCode(WipeConfirmationPhrase, timeoutMs, reported,
            cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Lower-formats the storage through the device firmware's own <c>TEST_UNIT_READY</c> lower-format sub code, the
    /// most destructive maintenance operation the firmware offers.
    /// <para>通过设备固件自身的 <c>TEST_UNIT_READY</c> 低级格式化子码对存储执行低级格式化，这是固件提供的破坏性最强的维护
    /// 操作。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="confirmation">The exact phrase <see cref="WipeConfirmationPhrase"/>; any other value refuses the
    /// operation before any byte reaches the device. <para>精确短语 <see cref="WipeConfirmationPhrase"/>；其它取值会在任何
    /// 字节到达设备之前拒绝操作。</para></param>
    /// <param name="timeoutMs">The positive completion budget in milliseconds.
    /// <para>正数的完成预算（毫秒）。</para></param>
    /// <param name="progress">Optional firmware-reported progress; the entry reports no total until the device does.
    /// <para>可选的固件上报进度；在设备给出总量之前条目不上报总量。</para></param>
    /// <param name="cancellationToken">Checked before the command and at every poll.
    /// <para>在写出命令之前以及每次轮询时检查。</para></param>
    /// <returns>A task completing when the firmware reported the lower format finished.
    /// <para>固件报告低级格式化完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="confirmation"/> is not exactly
    /// <see cref="WipeConfirmationPhrase"/>. <para><paramref name="confirmation"/> 不是精确的
    /// <see cref="WipeConfirmationPhrase"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 非正。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The transaction failed or the operation did not complete in time.
    /// <para>事务失败或操作未在时限内完成。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task LowerFormatAsync(RkdlSession session, string confirmation,
        int timeoutMs = DefaultMaintenanceTimeoutMs, IProgress<RockchipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireWipeConfirmation(confirmation);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        cancellationToken.ThrowIfCancellationRequested();
        var reported = new SubCodeProgress("maintenance", progress);
        return Task.Run(() => session.LowerFormatBySubCode(WipeConfirmationPhrase, timeoutMs, reported,
            cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Erases the user-data area through the device firmware's own <c>TEST_UNIT_READY</c> erase-user-data sub code.
    /// <para>通过设备固件自身的 <c>TEST_UNIT_READY</c> 擦除用户数据子码擦除用户数据区。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened; it must be in loader mode.
    /// <para>调用方租约打开的会话；必须处于 loader 模式。</para></param>
    /// <param name="confirmation">The exact phrase <see cref="WipeConfirmationPhrase"/>; any other value refuses the
    /// operation before any byte reaches the device. <para>精确短语 <see cref="WipeConfirmationPhrase"/>；其它取值会在任何
    /// 字节到达设备之前拒绝操作。</para></param>
    /// <param name="timeoutMs">The positive completion budget in milliseconds.
    /// <para>正数的完成预算（毫秒）。</para></param>
    /// <param name="progress">Optional firmware-reported progress; the entry reports no total until the device does.
    /// <para>可选的固件上报进度；在设备给出总量之前条目不上报总量。</para></param>
    /// <param name="cancellationToken">Checked before the command and at every poll.
    /// <para>在写出命令之前以及每次轮询时检查。</para></param>
    /// <returns>A task completing when the firmware reported the user-data erase finished.
    /// <para>固件报告用户数据擦除完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="confirmation"/> is not exactly
    /// <see cref="WipeConfirmationPhrase"/>. <para><paramref name="confirmation"/> 不是精确的
    /// <see cref="WipeConfirmationPhrase"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 非正。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.
    /// <para>会话已被释放。</para></exception>
    /// <exception cref="RkdlException">The transaction failed or the operation did not complete in time.
    /// <para>事务失败或操作未在时限内完成。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task EraseUserDataAsync(RkdlSession session, string confirmation,
        int timeoutMs = DefaultMaintenanceTimeoutMs, IProgress<RockchipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireWipeConfirmation(confirmation);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        cancellationToken.ThrowIfCancellationRequested();
        var reported = new SubCodeProgress("maintenance", progress);
        return Task.Run(() => session.EraseUserDataBySubCode(WipeConfirmationPhrase, timeoutMs, reported,
            cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Polls <c>TEST_UNIT_READY</c> until the loader reports ready or the budget elapses, reporting the boot progress
    /// the device answers along the way.
    /// <para>轮询 <c>TEST_UNIT_READY</c> 直到 loader 报告就绪或预算耗尽，期间上报设备应答的引导进度。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="timeoutMs">The positive wait budget in milliseconds.
    /// <para>正数的等待预算（毫秒）。</para></param>
    /// <param name="progress">Optional boot-progress sink, one entry per poll that reports a total.
    /// <para>可选的引导进度接收器，每次给出总量的轮询一条。</para></param>
    /// <param name="cancellationToken">Awaited between polls and inside the transport retries.
    /// <para>在轮询之间以及传输重试内部响应。</para></param>
    /// <returns><see langword="true"/> when the device became ready.
    /// <para>设备就绪时返回 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 非正。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<bool> WaitForLoaderReadyAsync(RkdlSession session, int timeoutMs,
        IProgress<RockchipProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        cancellationToken.ThrowIfCancellationRequested();
        return session.WaitForLoaderReadyAsync(timeoutMs, new SubCodeProgress("loader", progress), cancellationToken);
    }

    /// <summary>
    /// Refuses an operation whose confirmation phrase is not exactly <see cref="WipeConfirmationPhrase"/>, before any
    /// command reaches the device. <para>在命令到达设备之前，拒绝确认短语不是精确 <see cref="WipeConfirmationPhrase"/> 的操作。</para>
    /// </summary>
    /// <param name="confirmation">The phrase the caller supplied. <para>调用方给出的短语。</para></param>
    /// <exception cref="ArgumentException">The phrase is not the exact expected one.
    /// <para>短语与要求的精确取值不符。</para></exception>
    private static void RequireWipeConfirmation(string confirmation)
    {
        if (!string.Equals(confirmation, WipeConfirmationPhrase, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The operation erases storage on the device and requires the exact confirmation phrase " +
                $"\"{WipeConfirmationPhrase}\".", nameof(confirmation));
        }
    }

    /// <summary>
    /// Decodes the information commands and, when a loader runs, the storage probe behind one answer.
    /// <para>解码信息类命令，并在 loader 运行时一并解码其后的存储探测。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="cancellationToken">Checked before each storage switch. <para>每次介质切换之前检查。</para></param>
    /// <returns>The decoded answer. <para>解码后的应答。</para></returns>
    private static RockchipDeviceInfo ReadDeviceInfo(RkdlSession session, CancellationToken cancellationToken)
    {
        var capability = session.ReadCapability();
        var chip = session.ReadChipInfo();
        var flashId = session.ReadFlashId();
        var isEmmc = flashId.Length >= sizeof(uint)
            && BinaryPrimitives.ReadUInt32LittleEndian(flashId) == RkdlConstants.EmmcFlashId;
        RockchipStorageProbe? storages = null;
        string? storageError = null;
        try
        {
            storages = ProbeStorages(session, null, cancellationToken);
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            storageError = "The device answered no storage command, so its storage mask and media geometry stay " +
                $"unavailable until a loader runs: {error.Message}";
        }

        return new RockchipDeviceInfo(session.Mode, capability, chip.ChipId, chip.Tag, chip.ChipName, chip.Revision,
            flashId, Convert.ToHexString(flashId), isEmmc, storages, storageError);
    }

    /// <summary>
    /// Reads the start mask, probes every medium of the vendor table and restores the start medium.
    /// <para>读取起始掩码、探测厂商表的每个介质，并恢复起始介质。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Checked before each medium. <para>每个介质之前检查。</para></param>
    /// <returns>The probe outcome. <para>探测结果。</para></returns>
    private static RockchipStorageProbe ProbeStorages(RkdlSession session, IProgress<RockchipProgress>? progress,
        CancellationToken cancellationToken)
    {
        var initialMask = session.ReadStorageMask();
        var initialOrdinal = RkdlStorage.IndexOfMask(initialMask);
        var initialMedium = RkdlStorage.DescribeMask(initialMask);
        var media = new List<RockchipMediumGeometry>(RkdlStorage.Names.Length);
        var notes = new List<string>(2);
        for (var ordinal = 0; ordinal < RkdlStorage.Names.Length; ordinal++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var medium = ProbeMedium(session, ordinal, progress, notes);
            if (medium is not null)
            {
                media.Add(medium);
            }
        }

        var (restored, restoreError) = RestoreMedium(session, initialOrdinal);
        progress?.Report(new RockchipProgress("storage", RkdlStorage.Names.Length, RkdlStorage.Names.Length,
            $"Probed {media.Count} medium(s) and {(restored ? "restored" : "could not restore")} {initialMedium}."));
        return new RockchipStorageProbe(initialMask, initialOrdinal, initialMedium, media, notes, restored, restoreError);
    }

    /// <summary>
    /// Switches one medium, verifies the read-back mask and reads its geometry.
    /// <para>切换一个介质、校验读回掩码并读取其几何。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="ordinal">The selector ordinal to probe. <para>要探测的选择框序号。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="notes">Collects the English notes for media that did not answer.
    /// <para>收集未应答介质的英文记录。</para></param>
    /// <returns>The medium geometry, or <see langword="null"/> when the medium did not answer.
    /// <para>介质几何；介质未应答时为 <see langword="null"/>。</para></returns>
    private static RockchipMediumGeometry? ProbeMedium(RkdlSession session, int ordinal,
        IProgress<RockchipProgress>? progress, List<string> notes)
    {
        var medium = RkdlStorage.Names[ordinal];
        var wireBit = RkdlStorage.WireBits[ordinal];
        var expectedMask = 1u << wireBit;
        progress?.Report(new RockchipProgress("storage", ordinal, RkdlStorage.Names.Length,
            $"Switching the device to the {medium} medium..."));
        try
        {
            session.ChangeStorage(wireBit);
            var mask = session.ReadStorageMask();
            if (mask != expectedMask)
            {
                return null;
            }

            var geometry = RockchipStorageGeometry.From(session.ReadFlashInfo());
            if (!geometry.IsUsable)
            {
                notes.Add($"The {medium} medium reported no flash capacity.");
                return null;
            }

            progress?.Report(new RockchipProgress("storage", ordinal + 1, RkdlStorage.Names.Length,
                $"Read the {medium} geometry: {geometry.SizeBytes} bytes in {geometry.SectorCount} sectors."));
            return new RockchipMediumGeometry(ordinal, medium, wireBit, mask, geometry);
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            notes.Add($"The {medium} medium did not answer: {error.Message}");
            return null;
        }
    }

    /// <summary>
    /// Reads the current mask and the geometry of the medium it names.
    /// <para>读取当前掩码与掩码所指介质的几何。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <returns>The storage state. <para>存储状态。</para></returns>
    private static RockchipStorageState ReadStorage(RkdlSession session)
    {
        var mask = session.ReadStorageMask();
        var geometry = RockchipStorageGeometry.From(session.ReadFlashInfo());
        var ordinal = RkdlStorage.IndexOfMask(mask);
        return new RockchipStorageState(mask, ordinal, RkdlStorage.DescribeMask(mask), geometry);
    }

    /// <summary>
    /// Switches the medium and verifies the read-back mask.
    /// <para>切换介质并校验读回掩码。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="wireBit">The validated wire bit to send. <para>已校验的待发送线上位。</para></param>
    /// <returns>The verified switch. <para>已验证的切换结果。</para></returns>
    private static RockchipStorageSwitch SwitchStorage(RkdlSession session, int wireBit)
    {
        session.ChangeStorage((byte)wireBit);
        var mask = session.ReadStorageMask();
        var expectedMask = 1u << wireBit;
        var ordinal = RkdlStorage.IndexOfMask(mask);
        return new RockchipStorageSwitch(wireBit, expectedMask, mask, ordinal, RkdlStorage.DescribeMask(mask),
            mask == expectedMask);
    }

    /// <summary>
    /// Sweeps every medium, reads each table and restores the start medium.
    /// <para>遍历每个介质、读取其分区表，并恢复起始介质。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Checked before each medium and each read.
    /// <para>每个介质与每次读取之前检查。</para></param>
    /// <returns>The sweep report. <para>遍历报告。</para></returns>
    private static RockchipPartitionReport ReadPartitions(RkdlSession session,
        IProgress<RockchipProgress>? progress, CancellationToken cancellationToken)
    {
        var initialMask = session.ReadStorageMask();
        var initialOrdinal = RkdlStorage.IndexOfMask(initialMask);
        var media = new List<RockchipMediumPartitions>(RkdlStorage.Names.Length);
        var notes = new List<string>(2);
        for (var ordinal = 0; ordinal < RkdlStorage.Names.Length; ordinal++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var table = ReadMediumPartitions(session, ordinal, progress, cancellationToken, notes);
            if (table is not null)
            {
                media.Add(table);
            }
        }

        var (restored, restoreError) = RestoreMedium(session, initialOrdinal);
        var report = new RockchipPartitionReport(initialMask, initialOrdinal, RkdlStorage.DescribeMask(initialMask),
            media, notes, restored, restoreError);
        progress?.Report(new RockchipProgress("partition", RkdlStorage.Names.Length, RkdlStorage.Names.Length,
            $"Read {report.Media.Count} medium table(s) with {report.PartitionCount} partition row(s)."));
        return report;
    }

    /// <summary>
    /// Switches one medium and decodes its GPT, falling back to the vendor parameter block.
    /// <para>切换一个介质并解码其 GPT，没有 GPT 时回退到厂商 parameter 块。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="ordinal">The selector ordinal to read. <para>要读取的选择框序号。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Checked before each read. <para>每次读取之前检查。</para></param>
    /// <param name="notes">Collects the English notes for media that failed before a table could be read.
    /// <para>收集在读到分区表之前失败的介质的英文记录。</para></param>
    /// <returns>The medium table, or <see langword="null"/> when the medium did not prove present.
    /// <para>介质分区表；介质未被证明存在时为 <see langword="null"/>。</para></returns>
    private static RockchipMediumPartitions? ReadMediumPartitions(RkdlSession session, int ordinal,
        IProgress<RockchipProgress>? progress, CancellationToken cancellationToken, List<string> notes)
    {
        var medium = RkdlStorage.Names[ordinal];
        var wireBit = RkdlStorage.WireBits[ordinal];
        var expectedMask = 1u << wireBit;
        progress?.Report(new RockchipProgress("partition", ordinal, RkdlStorage.Names.Length,
            $"Switching the device to the {medium} medium..."));
        try
        {
            session.ChangeStorage(wireBit);
            var mask = session.ReadStorageMask();
            if (mask != expectedMask)
            {
                return null;
            }

            var geometry = RockchipStorageGeometry.From(session.ReadFlashInfo());
            RockchipGptEvidence? gpt = null;
            IReadOnlyList<RockchipPartitionEntry> partitions;
            RockchipPartitionSource source;
            string? detail = null;
            try
            {
                var table = session.ReadGpt(cancellationToken);
                gpt = new RockchipGptEvidence(table.TotalSectors, table.HeaderCrcValid, table.EntriesCrcValid);
                var rows = new List<RockchipPartitionEntry>(table.Partitions.Count);
                foreach (var partition in table.Partitions)
                {
                    rows.Add(new RockchipPartitionEntry(partition.Name, SectorValue(partition.FirstLba),
                        SectorValue(partition.SectorCount)));
                }

                partitions = rows;
                source = RockchipPartitionSource.Gpt;
            }
            catch (Exception error) when (IsRecoverable(error))
            {
                try
                {
                    var parameter = ReadParameterTable(session, cancellationToken);
                    if (parameter is { Count: > 0 })
                    {
                        partitions = parameter;
                        source = RockchipPartitionSource.Parameter;
                        detail = $"No GPT header at LBA 1, so the parameter block at LBA 0x{ParameterBlockLba:X} " +
                            $"supplied {parameter.Count} partition(s).";
                    }
                    else
                    {
                        partitions = [];
                        source = RockchipPartitionSource.None;
                        detail = parameter is null
                            ? $"The medium carries neither a GPT header nor a parameter block ({error.Message})."
                            : $"The medium's parameter block carries no parseable partition table ({error.Message}).";
                    }
                }
                catch (Exception parameterError) when (IsRecoverable(parameterError)
                    || parameterError is InvalidDataException)
                {
                    partitions = [];
                    source = RockchipPartitionSource.None;
                    detail = $"Neither a readable GPT nor a parseable parameter block is present " +
                        $"({error.Message}; {parameterError.Message}).";
                }
            }

            progress?.Report(new RockchipProgress("partition", ordinal + 1, RkdlStorage.Names.Length,
                $"The {medium} medium carries {partitions.Count} partition row(s) from {source}."));
            return new RockchipMediumPartitions(ordinal, medium, wireBit, source, geometry, gpt, partitions, detail);
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            notes.Add($"The {medium} medium table was not read: {error.Message}");
            return null;
        }
    }

    /// <summary>
    /// Reads the vendor parameter block and parses its partition table.
    /// <para>读取厂商 parameter 块并解析其分区表。</para>
    /// </summary>
    /// <param name="session">The open session positioned on the medium.
    /// <para>已定位到该介质的会话。</para></param>
    /// <param name="cancellationToken">Checked before the read. <para>读取之前检查。</para></param>
    /// <returns>The parsed rows; <see langword="null"/> when the medium carries no container; empty when it carries a
    /// container without a parseable table. <para>解析出的行；介质上没有容器时为 <see langword="null"/>；容器存在但没有可解析
    /// 的分区表时为空。</para></returns>
    private static IReadOnlyList<RockchipPartitionEntry>? ReadParameterTable(RkdlSession session,
        CancellationToken cancellationToken)
    {
        var blob = session.ReadLbaSectors(ParameterBlockLba, ParameterBlockSectors, cancellationToken);
        return ParseParameterTable(blob);
    }

    /// <summary>
    /// Parses the <c>PARM</c> container the loader stores at the parameter LBA and its <c>CMDLINE: mtdparts</c> table,
    /// treating the block as untrusted input with bounded lengths.
    /// <para>解析 loader 存放在 parameter LBA 的 <c>PARM</c> 容器及其 <c>CMDLINE: mtdparts</c> 分区表，并按不可信输入以有界长度
    /// 处理该数据块。</para>
    /// </summary>
    /// <param name="blob">The bytes read from the parameter window. <para>从 parameter 窗口读出的字节。</para></param>
    /// <returns>The parsed rows, or <see langword="null"/> when no container starts the block.
    /// <para>解析出的行；数据块起始处没有容器时为 <see langword="null"/>。</para></returns>
    /// <exception cref="InvalidDataException">The container declares an impossible payload, or the command line carries
    /// no <c>mtdparts</c> table. <para>容器声明的负载不可实现，或命令行没有 <c>mtdparts</c> 分区表。</para></exception>
    private static IReadOnlyList<RockchipPartitionEntry>? ParseParameterTable(ReadOnlySpan<byte> blob)
    {
        if (blob.Length < ParameterContainerHeaderLength
            || BinaryPrimitives.ReadUInt32LittleEndian(blob) != ParameterContainerMagic)
        {
            return null;
        }

        var declared = BinaryPrimitives.ReadUInt32LittleEndian(blob[4..]);
        if (declared == 0 || declared > MaxParameterTextBytes)
        {
            throw new InvalidDataException(
                $"The parameter container declares {declared} payload bytes, outside 1..{MaxParameterTextBytes}.");
        }

        var end = ParameterContainerHeaderLength + (int)declared;
        if (end > blob.Length)
        {
            throw new InvalidDataException(
                $"The parameter container declares {declared} payload bytes but only {blob.Length} bytes were read.");
        }

        var text = Encoding.ASCII.GetString(blob[ParameterContainerHeaderLength..end]);
        string? commandLine = null;
        foreach (var rawLine in text.Split(['\r', '\n', '\0']))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("CMDLINE:", StringComparison.OrdinalIgnoreCase))
            {
                commandLine = line["CMDLINE:".Length..].Trim();
                break;
            }

            if (commandLine is null && line.Contains("mtdparts=", StringComparison.OrdinalIgnoreCase))
            {
                commandLine = line;
            }
        }

        var parsed = commandLine is null ? null : ParseCommandLine(commandLine);
        return parsed ?? [];
    }

    /// <summary>
    /// Parses the partition entries of a <c>CMDLINE</c> value that carries an <c>mtdparts</c> table.
    /// <para>解析携带 <c>mtdparts</c> 表的 <c>CMDLINE</c> 取值中的分区条目。</para>
    /// </summary>
    /// <param name="commandLine">The command line value. <para>命令行取值。</para></param>
    /// <returns>The parsed rows in table order. <para>按表内顺序排列的分区行。</para></returns>
    /// <exception cref="InvalidDataException">The value has no <c>mtdparts</c> marker or an entry is malformed.
    /// <para>取值没有 <c>mtdparts</c> 标记，或某个条目格式无效。</para></exception>
    private static IReadOnlyList<RockchipPartitionEntry> ParseCommandLine(string commandLine)
    {
        var marker = commandLine.IndexOf("mtdparts=", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            throw new InvalidDataException("The parameter CMDLINE carries no 'mtdparts=' marker.");
        }

        var mtd = commandLine[(marker + "mtdparts=".Length)..];
        var colon = mtd.IndexOf(':');
        var entriesText = colon >= 0 ? mtd[(colon + 1)..] : mtd;
        var close = entriesText.LastIndexOf(')');
        var trailingColon = entriesText.LastIndexOf(':');
        if (close >= 0 && trailingColon > close)
        {
            entriesText = entriesText[..trailingColon];
        }

        var entries = new List<RockchipPartitionEntry>(8);
        foreach (var rawSegment in entriesText.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entries.Count >= MaxParameterPartitions)
            {
                break;
            }

            var segment = rawSegment.Trim();
            if (segment.Length == 0)
            {
                continue;
            }

            if (segment.Length > MaxParameterEntryLength)
            {
                throw new InvalidDataException($"A parameter entry of {segment.Length} characters exceeds the " +
                    $"{MaxParameterEntryLength}-character cap.");
            }

            entries.Add(ParseParameterEntry(segment));
        }

        return entries;
    }

    /// <summary>
    /// Parses one <c>size@offset(name)</c> parameter entry.
    /// <para>解析一个 <c>size@offset(name)</c> parameter 条目。</para>
    /// </summary>
    /// <param name="entry">The raw entry segment. <para>原始条目片段。</para></param>
    /// <returns>The parsed row. <para>解析出的行。</para></returns>
    /// <exception cref="InvalidDataException">The segment is not a well-formed entry.
    /// <para>片段不是格式正确的条目。</para></exception>
    private static RockchipPartitionEntry ParseParameterEntry(string entry)
    {
        var at = entry.IndexOf('@');
        if (at <= 0)
        {
            throw new InvalidDataException($"The parameter entry '{entry}' is not size@offset(name).");
        }

        var sizeText = entry[..at].Trim();
        var rest = entry[(at + 1)..].Trim();
        var open = rest.IndexOf('(');
        if (open < 0)
        {
            throw new InvalidDataException($"The parameter entry '{entry}' has no '(' before its partition name.");
        }

        var offsetText = rest[..open].Trim();
        var close = rest.IndexOf(')', open);
        var name = (close < 0 ? rest[(open + 1)..] : rest[(open + 1)..close]).Trim();
        if (name.Length == 0)
        {
            throw new InvalidDataException($"The parameter entry '{entry}' names no partition.");
        }

        return new RockchipPartitionEntry(name, ParseSectorValue(offsetText), ParseSectorValue(sizeText));
    }

    /// <summary>
    /// Parses one size or offset token: hexadecimal with a <c>0x</c> prefix, decimal, or a value with a
    /// <c>K</c>/<c>M</c>/<c>G</c>/<c>T</c> suffix converted from bytes, where a lone <c>-</c> is the vendor grow marker.
    /// <para>解析一个大小或偏移标记：<c>0x</c> 前缀的十六进制、十进制，或带 <c>K</c>/<c>M</c>/<c>G</c>/<c>T</c> 后缀并按字节换算的
    /// 取值；单独的 <c>-</c> 是厂商的 grow 标记。</para>
    /// </summary>
    /// <param name="text">The token text. <para>标记文本。</para></param>
    /// <returns>The value in 512-byte sectors. <para>以 512 字节扇区计的取值。</para></returns>
    /// <exception cref="InvalidDataException">The token is empty, not numeric, negative or too large.
    /// <para>标记为空、不是数值、为负或过大。</para></exception>
    private static long ParseSectorValue(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException("A parameter size or offset value is empty.");
        }

        var value = text.Trim();
        if (value == "-")
        {
            return GrowSectorCount;
        }

        var multiplier = 1L;
        var last = char.ToUpperInvariant(value[^1]);
        if (last is 'K' or 'M' or 'G' or 'T')
        {
            multiplier = last switch
            {
                'K' => 1024L,
                'M' => 1024L * 1024,
                'G' => 1024L * 1024 * 1024,
                _ => 1024L * 1024 * 1024 * 1024
            };
            value = value[..^1].Trim();
        }

        long parsed;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed))
            {
                throw new InvalidDataException($"The parameter value '{text.Trim()}' is not hexadecimal.");
            }
        }
        else if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
        {
            throw new InvalidDataException($"The parameter value '{text.Trim()}' is not a number.");
        }

        if (parsed < 0)
        {
            throw new InvalidDataException($"The parameter value '{text.Trim()}' is negative.");
        }

        if (multiplier == 1)
        {
            return parsed;
        }

        if (parsed > long.MaxValue / multiplier)
        {
            throw new InvalidDataException($"The parameter value '{text.Trim()}' is too large.");
        }

        var bytes = parsed * multiplier;
        return (bytes + RkdlConstants.SectorSize - 1) / RkdlConstants.SectorSize;
    }

    /// <summary>
    /// Clamps a device-reported 64-bit sector value to the largest one whose byte offset still fits a signed address.
    /// <para>把设备上报的 64 位扇区取值收敛到其字节偏移仍能容纳于有符号地址的最大值。</para>
    /// </summary>
    /// <param name="sectors">The value the table reported. <para>表内上报的取值。</para></param>
    /// <returns>The clamped sector count. <para>收敛后的扇区数。</para></returns>
    private static long SectorValue(ulong sectors)
        => sectors >= (ulong)(long.MaxValue / RkdlConstants.SectorSize)
            ? long.MaxValue / RkdlConstants.SectorSize
            : (long)sectors;

    /// <summary>
    /// Switches the device back to the medium it started on and verifies the read-back mask.
    /// <para>把设备切回出发时的介质并校验读回掩码。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="ordinal">The start medium's selector ordinal, or <c>-1</c> when it cannot be named.
    /// <para>起始介质的选择框序号；无法命名时为 <c>-1</c>。</para></param>
    /// <returns>Whether the restore verified, and the English reason when it did not.
    /// <para>切回是否验证通过，以及未通过时的英文原因。</para></returns>
    private static (bool Restored, string? Error) RestoreMedium(RkdlSession session, int ordinal)
    {
        if (ordinal < 0)
        {
            return (false,
                "The medium the device started on is not named by the vendor table, so no medium was switched back to.");
        }

        var medium = RkdlStorage.Names[ordinal];
        var wireBit = RkdlStorage.WireBits[ordinal];
        var expectedMask = 1u << wireBit;
        try
        {
            session.ChangeStorage(wireBit);
            var mask = session.ReadStorageMask();
            var verified = mask == expectedMask;
            return (verified, verified ? null : DescribeUnverifiedRestore(medium, mask, expectedMask));
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            return (false, $"Switching back to {medium} failed: {error.Message}");
        }
    }

    /// <summary>
    /// Builds the stable English reason a switch-back did not verify.
    /// <para>构建切回校验未通过的稳定英文原因。</para>
    /// </summary>
    /// <param name="medium">The medium the restore targeted. <para>切回所针对的介质。</para></param>
    /// <param name="mask">The mask the device answered. <para>设备应答的掩码。</para></param>
    /// <param name="expectedMask">The mask that medium should have answered.
    /// <para>该介质本应应答的掩码。</para></param>
    /// <returns>The stable English description. <para>稳定的英文描述。</para></returns>
    private static string DescribeUnverifiedRestore(string medium, uint mask, uint expectedMask)
        => $"Switching back to {medium} did not verify: READ_STORAGE answered 0x{mask:X8} instead of " +
            $"0x{expectedMask:X8}.";

    /// <summary>
    /// Reads a sector range into a staging file and moves it into place only after every byte arrived.
    /// <para>把一段扇区读入暂存文件，并在每个字节到达后才移动到目标位置。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="address">The first sector to read. <para>要读取的首个扇区。</para></param>
    /// <param name="sectorCount">The sector count to read, or <c>0</c> for every sector through the end of the medium.
    /// <para>要读取的扇区数；<c>0</c> 表示读到介质末尾。</para></param>
    /// <param name="destinationPath">The destination file. <para>目标文件。</para></param>
    /// <param name="progress">Optional byte progress. <para>可选的字节进度。</para></param>
    /// <param name="cancellationToken">Checked before each chunk and before the move.
    /// <para>每个分块以及移动之前检查。</para></param>
    /// <returns>The published byte count. <para>已发布的字节数。</para></returns>
    private static long ReadLbaToFile(RkdlSession session, long address, long sectorCount, string destinationPath,
        IProgress<RockchipProgress>? progress, CancellationToken cancellationToken)
    {
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new DirectoryNotFoundException($"The destination '{destination}' has no parent directory.");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The destination directory '{directory}' does not exist.");
        }

        var geometry = session.ReadFlashInfo();
        if (geometry.SectorCount <= 0)
        {
            throw new RkdlException(RkdlError.FlashInfoFailed,
                $"READ_FLASH_INFO reported {geometry.SectorCount} sectors, so the readable range is unknown.");
        }

        if (address >= geometry.SectorCount)
        {
            throw new ArgumentOutOfRangeException(nameof(address),
                $"LBA {address} lies outside the {geometry.SectorCount} sectors the medium reports.");
        }

        var available = geometry.SectorCount - address;
        var sectors = sectorCount <= 0 ? available : sectorCount;
        if (sectors > available)
        {
            throw new ArgumentOutOfRangeException(nameof(sectorCount),
                $"The requested {sectors} sectors do not fit the {available} sectors from LBA {address}.");
        }

        var length = checked(sectors * RkdlConstants.SectorSize);
        var stagingPath = StagingPath(destination);
        long read;
        try
        {
            using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.SequentialScan))
            {
                read = session.ReadLBA(address, staging, length, new ByteProgress("read", length, progress),
                    cancellationToken);
                staging.Flush();
            }

            if (read != length)
            {
                throw new IOException(
                    $"READ_LBA returned {read} of {length} bytes, so the destination was left untouched.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(stagingPath, destination, overwrite: true);
        }
        finally
        {
            DiscardStaging(stagingPath);
        }

        progress?.Report(new RockchipProgress("read", length, length,
            $"Published {read} bytes read from LBA {address} through LBA {checked(address + sectors - 1)}."));
        return read;
    }

    /// <summary>
    /// Writes an image file at an LBA address through the session's LBA write.
    /// <para>通过会话的 LBA 写入把镜像文件写到某个 LBA 地址。</para>
    /// </summary>
    /// <param name="session">The open session. <para>已打开的会话。</para></param>
    /// <param name="address">The first sector to write. <para>要写入的首个扇区。</para></param>
    /// <param name="imagePath">The image to read. <para>要读取的镜像。</para></param>
    /// <param name="progress">Optional byte progress. <para>可选的字节进度。</para></param>
    /// <param name="cancellationToken">Checked before each chunk. <para>每个分块之前检查。</para></param>
    /// <returns>The transferred source byte count. <para>传输的源字节数。</para></returns>
    private static long WriteLbaFromFile(RkdlSession session, long address, string imagePath,
        IProgress<RockchipProgress>? progress, CancellationToken cancellationToken)
    {
        var source = Path.GetFullPath(imagePath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"The image '{source}' does not exist.", source);
        }

        using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.SequentialScan);
        var length = stream.Length;
        if (length <= 0)
        {
            throw new IOException($"The image '{source}' is empty, so there is nothing to write.");
        }

        var written = session.WriteLBA(address, stream, length, new ByteProgress("write", length, progress),
            cancellationToken);
        progress?.Report(new RockchipProgress("write", length, length,
            $"Wrote {written} bytes from '{Path.GetFileName(source)}' at LBA {address}."));
        return written;
    }

    /// <summary>
    /// Builds the sibling staging path a published file is written to before the atomic move.
    /// <para>构建发布文件在原子移动之前写入的同目录暂存路径。</para>
    /// </summary>
    /// <param name="destination">The final destination path. <para>最终目标路径。</para></param>
    /// <returns>The staging path in the same directory. <para>同目录中的暂存路径。</para></returns>
    private static string StagingPath(string destination) => destination + ".uotan-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Deletes a staging file, ignoring the failures that mean it is already gone.
    /// <para>删除暂存文件，忽略表示它已经不存在的失败。</para>
    /// </summary>
    /// <param name="stagingPath">The staging path to discard. <para>要丢弃的暂存路径。</para></param>
    private static void DiscardStaging(string stagingPath)
    {
        try
        {
            if (File.Exists(stagingPath))
            {
                File.Delete(stagingPath);
            }
        }
        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Reports whether a failure is the kind a probe tolerates per medium, as opposed to a dead session.
    /// <para>报告某次失败是否属于探测可按介质容忍的类型，而不是会话已失效。</para>
    /// </summary>
    /// <param name="error">The failure to classify. <para>待归类的失败。</para></param>
    /// <returns><see langword="true"/> for a protocol, transport, timeout or state failure.
    /// <para>协议、传输、超时或状态类失败时返回 <see langword="true"/>。</para></returns>
    private static bool IsRecoverable(Exception error)
        => error is RkdlException or IOException or TimeoutException or InvalidOperationException;

    /// <summary>
    /// Bridges the session's erased-unit counter into <see cref="RockchipProgress"/>.
    /// <para>把会话的已擦除单位计数桥接为 <see cref="RockchipProgress"/>。</para>
    /// </summary>
    /// <param name="phase">The phase label. <para>阶段标签。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    private sealed class ErasedUnitProgress(string phase, IProgress<RockchipProgress>? progress) : IProgress<long>
    {
        /// <summary>Forwards one erased-unit count. <para>转发一次已擦除单位计数。</para></summary>
        /// <param name="value">The cumulative unit count. <para>累计单位数。</para></param>
        public void Report(long value)
            => progress?.Report(new RockchipProgress(phase, value, 0, $"Erased {value} unit(s) of the medium."));
    }

    /// <summary>
    /// Bridges the session's byte counter into <see cref="RockchipProgress"/>.
    /// <para>把会话的字节计数桥接为 <see cref="RockchipProgress"/>。</para>
    /// </summary>
    /// <param name="phase">The phase label. <para>阶段标签。</para></param>
    /// <param name="total">The total byte count. <para>总字节数。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    private sealed class ByteProgress(string phase, long total, IProgress<RockchipProgress>? progress)
        : IProgress<long>
    {
        /// <summary>Forwards one cumulative byte count. <para>转发一次累计字节数。</para></summary>
        /// <param name="value">The cumulative byte count. <para>累计字节数。</para></param>
        public void Report(long value)
            => progress?.Report(new RockchipProgress(phase, value, total, $"{phase} {value} of {total} bytes."));
    }

    /// <summary>
    /// Bridges the firmware-reported <c>current/total</c> pair into <see cref="RockchipProgress"/>.
    /// <para>把固件上报的 <c>当前/总量</c> 对桥接为 <see cref="RockchipProgress"/>。</para>
    /// </summary>
    /// <param name="phase">The phase label. <para>阶段标签。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    private sealed class SubCodeProgress(string phase, IProgress<RockchipProgress>? progress)
        : IProgress<(ushort Current, ushort Total)>
    {
        /// <summary>Forwards one firmware progress pair. <para>转发一次固件进度对。</para></summary>
        /// <param name="value">The current and total the firmware reported. <para>固件上报的当前值与总量。</para></param>
        public void Report((ushort Current, ushort Total) value)
            => progress?.Report(new RockchipProgress(phase, value.Current, value.Total,
                $"{phase} progress {value.Current}/{value.Total}."));
    }
}