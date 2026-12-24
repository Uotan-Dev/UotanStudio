using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// The boot stage a vendor download port presents when it is opened, or <see cref="Unknown"/> when the port
/// publishes no stage evidence at all.
/// <para>厂商下载端口被打开时呈现的启动阶段；端口完全不公布阶段证据时为 <see cref="Unknown"/>。</para>
/// </summary>
internal enum BootPortStage
{
    /// <summary>
    /// The port carries no stage information: a diagnostic port answers a modem protocol rather than a boot
    /// protocol, so no stage is invented for it.
    /// <para>该端口不携带阶段信息：诊断端口应答的是调制解调器协议而非启动协议，因此不为它臆造阶段。</para>
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The port is served by the chip's boot ROM, before any download agent runs.
    /// <para>该端口由芯片 boot ROM 提供，此时尚未运行任何下载代理。</para>
    /// </summary>
    BootRom,

    /// <summary>
    /// The port is served by a preloader or a first-stage loader, which shares one product-id space with the
    /// running download agent and is told apart by descriptor shape.
    /// <para>该端口由 preloader 或一级加载器提供，它与运行中的下载代理共用同一产品 ID 空间，靠描述符形态区分。</para>
    /// </summary>
    PreLoader,

    /// <summary>
    /// The port is served by an already running download agent.
    /// <para>该端口由已在运行的下载代理提供。</para>
    /// </summary>
    DownloadAgent
}

/// <summary>
/// One row of <see cref="BootPortTable"/>: the exact vendor/product pair, the protocol that owns it, the stage it
/// publishes, and whether the pair is an OEM rebranding of another vendor's port.
/// <para><see cref="BootPortTable"/> 的一行：精确的厂商/产品组合、拥有它的协议、它公布的阶段，以及该组合是否为其它厂商端口的
/// OEM 换牌。</para>
/// </summary>
/// <param name="VendorId">The USB vendor ID the port enumerates under.
/// <para>该端口枚举时使用的 USB 厂商 ID。</para></param>
/// <param name="ProductId">The USB product ID the port enumerates under.
/// <para>该端口枚举时使用的 USB 产品 ID。</para></param>
/// <param name="ProtocolToken">The canonical lower-case protocol token the pair is classified as.
/// <para>该组合被归类到的规范小写协议标记。</para></param>
/// <param name="Stage">The boot stage the port publishes, or <see cref="BootPortStage.Unknown"/> when it publishes
/// none. <para>该端口公布的启动阶段；不公布阶段时为 <see cref="BootPortStage.Unknown"/>。</para></param>
/// <param name="IsOemRebrand">Whether the pair is another vendor's rebranding of a port the same protocol
/// defines. <para>该组合是否为同一协议所定义的端口的其它厂商换牌版本。</para></param>
internal readonly record struct BootPortEntry(
    ushort VendorId,
    ushort ProductId,
    string ProtocolToken,
    BootPortStage Stage,
    bool IsOemRebrand);

/// <summary>
/// The single source of vendor (vendor ID, product ID) to protocol knowledge for boot and download ports.
/// <para>启动与下载端口的厂商（厂商 ID、产品 ID）到协议知识的唯一来源。</para>
/// </summary>
/// <remarks>
/// <para>
/// Every consumer that has to answer "which protocol owns this port" reads this table instead of restating a
/// product-id list of its own: the shared USB classifier, the MediaTek port predicate, and the MediaTek mode
/// classifier all resolve through <see cref="ProtocolFor"/> and <see cref="TryFind"/>. The table is data, not a
/// branch chain, so a new port is one row and a new consumer needs no edit.
/// </para>
/// <para>
/// 每个必须回答"这个端口属于哪个协议"的消费方都读取本表，而不是各自重抄一份产品 ID 清单：共享 USB 分类器、联发科端口判定与
/// 联发科模式分类器都经 <see cref="ProtocolFor"/> 与 <see cref="TryFind"/> 解析。本表是数据而非分支链，因此新增端口只加一行，
/// 新增消费方无需改动。
/// </para>
/// <para>
/// Two of the rules are ranges rather than rows and stay as predicates: the NVIDIA RCM rule compares only the
/// product id's low byte (<see cref="NvidiaRcmRule"/>), and the
/// Rockchip rule accepts every product id with a non-zero high byte (<see cref="RockchipBootromRule.IsBootromProduct"/>).
/// Both rules are still consulted from here and nowhere else.
/// </para>
/// <para>
/// 其中两条规则是区间而非单行，因此保留为判定函数：NVIDIA RCM 规则只比较产品 ID 的低字节
/// （<see cref="NvidiaRcmRule"/>），瑞芯微规则接受所有高字节非零的产品 ID（<see cref="RockchipBootromRule.IsBootromProduct"/>）。
/// 两条规则同样只从这里被查询，别处不再出现。
/// </para>
/// </remarks>
internal static class BootPortTable
{
    /// <summary>Qualcomm's USB vendor ID. <para>高通的 USB 厂商 ID。</para></summary>
    internal const ushort QualcommVendorId = 0x05C6;

    /// <summary>MediaTek's USB vendor ID. <para>联发科的 USB 厂商 ID。</para></summary>
    internal const ushort MediaTekVendorId = 0x0E8D;

    /// <summary>Sony's USB vendor ID, under which OEM rebranded MediaTek ports also enumerate.
    /// <para>索尼的 USB 厂商 ID，OEM 换牌的联发科端口也会在其中枚举。</para></summary>
    internal const ushort SonyVendorId = 0x0FCE;

    /// <summary>Sierra Wireless' USB vendor ID. <para>Sierra Wireless 的 USB 厂商 ID。</para></summary>
    internal const ushort SierraVendorId = 0x1199;

    /// <summary>NETGEAR's USB vendor ID. <para>NETGEAR 的 USB 厂商 ID。</para></summary>
    internal const ushort NetgearVendorId = 0x0846;

    /// <summary>ZTE's USB vendor ID. <para>中兴的 USB 厂商 ID。</para></summary>
    internal const ushort ZteVendorId = 0x19D2;

    /// <summary>Quectel's USB vendor ID. <para>移远通信的 USB 厂商 ID。</para></summary>
    internal const ushort QuectelVendorId = 0x2C7C;

    /// <summary>Allwinner's USB vendor ID. <para>全志的 USB 厂商 ID。</para></summary>
    internal const ushort AllwinnerVendorId = 0x1F3A;

    /// <summary>The Allwinner FEL/FES product ID, which both modes share.
    /// <para>全志 FEL/FES 产品 ID，两种模式共用该值。</para></summary>
    internal const ushort AllwinnerFesProductId = 0xEFE8;

    /// <summary>UNISOC's USB vendor ID. <para>紫光展锐的 USB 厂商 ID。</para></summary>
    internal const ushort UnisocVendorId = 0x1782;

    /// <summary>Amlogic's USB vendor ID. <para>Amlogic 的 USB 厂商 ID。</para></summary>
    internal const ushort AmlogicVendorId = 0x1B8E;

    /// <summary>The Amlogic WorldCup burning product ID. <para>Amlogic WorldCup 烧录产品 ID。</para></summary>
    internal const ushort AmlogicWorldCupProductId = 0xC003;

    /// <summary>The Amlogic ADNL burning product ID. <para>Amlogic ADNL 烧录产品 ID。</para></summary>
    internal const ushort AmlogicAdnlProductId = 0xC004;

    /// <summary>The UNISOC BOOT ROM download product ID. <para>紫光展锐 BOOT ROM 下载产品 ID。</para></summary>
    internal const ushort UnisocDownloadProductId = 0x4D00;

    /// <summary>LG's USB vendor ID, under which one rebranded MediaTek preloader port enumerates.
    /// <para>LG 的 USB 厂商 ID，一个换牌的联发科 preloader 端口在其中枚举。</para></summary>
    internal const ushort LgVendorId = 0x1004;

    /// <summary>OPPO's USB vendor ID, under which one rebranded MediaTek preloader port enumerates.
    /// <para>OPPO 的 USB 厂商 ID，一个换牌的联发科 preloader 端口在其中枚举。</para></summary>
    internal const ushort OppoVendorId = 0x22D9;

    /// <summary>
    /// Every exact vendor/product pair the client claims as a boot or download port, in match order. The first
    /// matching row wins, so a pair must appear at most once.
    /// <para>本客户端声明为启动或下载端口的全部精确厂商/产品组合，按匹配顺序排列。首个匹配行获胜，因此同一组合最多出现一次。</para>
    /// </summary>
    /// <remarks>
    /// Diagnostic ports carry <see cref="BootPortStage.Unknown"/> because they answer a modem protocol rather than a
    /// boot protocol: <c>05C6:676C</c>, <c>05C6:901D</c>, <c>05C6:9091</c>, <c>05C6:9092</c>, <c>1199:9071</c>,
    /// <c>1199:9091</c>, <c>2C7C:0125</c>, <c>0846:68E2</c> and <c>19D2:0016</c>. Qualcomm download ports, the Sony
    /// boot ROM ports, the Sierra/NETGEAR/ZTE download ports,
    /// the Allwinner FEL/FES pair, the UNISOC BOOT ROM pair and both Amlogic burning pairs carry
    /// <see cref="BootPortStage.BootRom"/>. MediaTek's
    /// preloader product IDs <c>0003</c> (boot ROM), <c>2000</c>, <c>2001</c>, <c>201D</c>, <c>20FF</c>, <c>3000</c>
    /// and <c>6000</c> mirror the port table this client replaced, which labelled <c>0003</c> as boot ROM and the
    /// remaining six as preloader ports.
    /// <para>诊断端口携带 <see cref="BootPortStage.Unknown"/>，因为它们应答的是调制解调器协议而非启动协议：
    /// <c>05C6:676C</c>、<c>05C6:901D</c>、<c>05C6:9091</c>、<c>05C6:9092</c>、<c>1199:9071</c>、<c>1199:9091</c>、
    /// <c>2C7C:0125</c>、<c>0846:68E2</c> 与 <c>19D2:0016</c>。
    /// 高通下载端口、索尼 boot ROM 端口、Sierra/NETGEAR/中兴下载端口、全志 FEL/FES 组合、紫光展锐 BOOT ROM 组合与两个 Amlogic 烧录组合携带
    /// <see cref="BootPortStage.BootRom"/>。联发科的 preloader 产品 ID <c>0003</c>（boot ROM）、<c>2000</c>、<c>2001</c>、
    /// <c>201D</c>、<c>20FF</c>、<c>3000</c> 与 <c>6000</c> 对应本客户端所替换的端口表，该表把 <c>0003</c> 标为 boot ROM、
    /// 其余六个标为 preloader 端口。</para>
    /// <para>
    /// The OEM rebranding rows are the same protocol knowledge under another vendor id: LG <c>1004:6000</c> and OPPO
    /// <c>22D9:0006</c> are preloader ports, while Sony <c>0FCE:F200</c>, <c>D1E9</c>, <c>D1E2</c>, <c>D1EC</c> and
    /// <c>D1DD</c> are boot ROM ports. Sony <c>0FCE:9DDE</c>, <c>ADE3</c>, <c>ADE5</c> and <c>ADED</c> are the Sony
    /// download ports the shared classifier already claimed as Qualcomm-protocol ports; they stay separate rows
    /// because they belong to a different protocol than the rebranded MediaTek ports under the same vendor.
    /// </para>
    /// <para>
    /// OEM 换牌行是同一份协议知识挂在另一个厂商 ID 下：LG <c>1004:6000</c> 与 OPPO <c>22D9:0006</c> 是 preloader 端口，
    /// 索尼 <c>0FCE:F200</c>、<c>D1E9</c>、<c>D1E2</c>、<c>D1EC</c> 与 <c>D1DD</c> 是 boot ROM 端口。索尼
    /// <c>0FCE:9DDE</c>、<c>ADE3</c>、<c>ADE5</c> 与 <c>ADED</c> 是共享分类器已归为高通协议端口的索尼下载端口；它们保持独立行，
    /// 因为同一厂商下的换牌联发科端口属于另一个协议。
    /// </para>
    /// </remarks>
    internal static readonly BootPortEntry[] Entries =
    [
        new(AllwinnerVendorId, AllwinnerFesProductId, "sunxi", BootPortStage.BootRom, IsOemRebrand: false),
        new(UnisocVendorId, UnisocDownloadProductId, "unisoc", BootPortStage.BootRom, IsOemRebrand: false),
        new(AmlogicVendorId, AmlogicWorldCupProductId, "amlogic", BootPortStage.BootRom, IsOemRebrand: false),
        new(AmlogicVendorId, AmlogicAdnlProductId, "amlogic", BootPortStage.BootRom, IsOemRebrand: false),

        new(QualcommVendorId, 0x9006, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(QualcommVendorId, 0x9008, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(QualcommVendorId, 0x900E, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(QualcommVendorId, 0x9025, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(QualcommVendorId, 0x9307, "edl", BootPortStage.BootRom, IsOemRebrand: false),

        new(QualcommVendorId, 0x676C, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(QualcommVendorId, 0x901D, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(QualcommVendorId, 0x9091, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(QualcommVendorId, 0x9092, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(SierraVendorId, 0x9071, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(SierraVendorId, 0x9091, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(QuectelVendorId, 0x0125, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(NetgearVendorId, 0x68E2, "diag", BootPortStage.Unknown, IsOemRebrand: false),
        new(ZteVendorId, 0x0016, "diag", BootPortStage.Unknown, IsOemRebrand: false),

        new(SonyVendorId, 0x9DDE, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(SonyVendorId, 0xADE3, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(SonyVendorId, 0xADE5, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(SonyVendorId, 0xADED, "edl", BootPortStage.BootRom, IsOemRebrand: false),

        new(SierraVendorId, 0x9062, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(SierraVendorId, 0x9070, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(SierraVendorId, 0x9090, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(NetgearVendorId, 0x68E0, "edl", BootPortStage.BootRom, IsOemRebrand: false),
        new(ZteVendorId, 0x0076, "edl", BootPortStage.BootRom, IsOemRebrand: false),

        new(MediaTekVendorId, 0x0003, "mtk", BootPortStage.BootRom, IsOemRebrand: false),
        new(MediaTekVendorId, 0x2000, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),
        new(MediaTekVendorId, 0x2001, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),
        new(MediaTekVendorId, 0x201D, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),
        new(MediaTekVendorId, 0x20FF, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),
        new(MediaTekVendorId, 0x3000, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),
        new(MediaTekVendorId, 0x6000, "mtk", BootPortStage.PreLoader, IsOemRebrand: false),

        new(LgVendorId, 0x6000, "mtk", BootPortStage.PreLoader, IsOemRebrand: true),
        new(OppoVendorId, 0x0006, "mtk", BootPortStage.PreLoader, IsOemRebrand: true),
        new(SonyVendorId, 0xF200, "mtk", BootPortStage.BootRom, IsOemRebrand: true),
        new(SonyVendorId, 0xD1E9, "mtk", BootPortStage.BootRom, IsOemRebrand: true),
        new(SonyVendorId, 0xD1E2, "mtk", BootPortStage.BootRom, IsOemRebrand: true),
        new(SonyVendorId, 0xD1EC, "mtk", BootPortStage.BootRom, IsOemRebrand: true),
        new(SonyVendorId, 0xD1DD, "mtk", BootPortStage.BootRom, IsOemRebrand: true)
    ];

    /// <summary>
    /// Finds the row that claims one exact vendor/product pair.
    /// <para>查找声明某个精确厂商/产品组合的行。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID. <para>USB 产品 ID。</para></param>
    /// <param name="entry">Receives the matching row, or <see langword="default"/> when the pair is not in the table.
    /// <para>接收匹配的行；组合不在表内时为 <see langword="default"/>。</para></param>
    /// <returns><see langword="true"/> when the table claims the pair. <para>本表声明该组合时为 <see langword="true"/>。</para></returns>
    internal static bool TryFind(ushort vendorId, ushort productId, out BootPortEntry entry)
    {
        foreach (var candidate in Entries)
        {
            if (candidate.VendorId == vendorId && candidate.ProductId == productId)
            {
                entry = candidate;
                return true;
            }
        }

        entry = default;
        return false;
    }

    /// <summary>
    /// Reports whether one exact pair is a documented port of a given protocol, which is the question a factory asks
    /// before it opens a session on a discovered device.
    /// <para>报告某个精确组合是否为指定协议的已记载端口，即工厂在已发现设备上建立会话之前所问的问题。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID. <para>USB 产品 ID。</para></param>
    /// <param name="protocolToken">The protocol token the caller owns, compared case-insensitively.
    /// <para>调用方拥有的协议标记，按大小写不敏感比较。</para></param>
    /// <returns><see langword="true"/> when the pair is a row of exactly that protocol.
    /// <para>该组合正是该协议的一行时为 <see langword="true"/>。</para></returns>
    internal static bool IsPortOf(ushort vendorId, ushort productId, string protocolToken)
        => TryFind(vendorId, productId, out var entry)
            && string.Equals(entry.ProtocolToken, protocolToken, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reports whether one exact pair is an OEM rebranding of another vendor's port, and resolves the stage that
    /// rebranding publishes.
    /// <para>报告某个精确组合是否为其它厂商端口的 OEM 换牌，并解析该换牌公布的阶段。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID. <para>USB 产品 ID。</para></param>
    /// <param name="entry">Receives the matching row, or <see langword="default"/> when no row claims the pair.
    /// <para>接收匹配的行；没有任何行声明该组合时为 <see langword="default"/>。</para></param>
    /// <returns><see langword="true"/> only for rows marked as OEM rebrandings.
    /// <para>仅当匹配行标记为 OEM 换牌时为 <see langword="true"/>。</para></returns>
    internal static bool TryFindOemRebrand(ushort vendorId, ushort productId, out BootPortEntry entry)
        => TryFind(vendorId, productId, out entry) && entry.IsOemRebrand;

    /// <summary>
    /// Resolves the boot stage a pair publishes from descriptor evidence alone.
    /// <para>仅凭描述符证据解析某个组合公布的启动阶段。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID. <para>USB 产品 ID。</para></param>
    /// <returns>The published stage, or <see langword="null"/> when the pair is not in the table.
    /// <para>公布的阶段；组合不在表内时为 <see langword="null"/>。</para></returns>
    internal static BootPortStage? StageOf(ushort vendorId, ushort productId)
        => TryFind(vendorId, productId, out var entry) ? entry.Stage : null;

    /// <summary>
    /// Resolves the boot stage one exact pair publishes, but only when that pair belongs to the named protocol, so a
    /// protocol's own classifier never claims a row another protocol owns.
    /// <para>仅当某个精确组合属于指定协议时，解析它公布的启动阶段，使协议自身的分类器绝不会认领别的协议拥有的行。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID. <para>USB 产品 ID。</para></param>
    /// <param name="protocolToken">The protocol token the caller owns, compared case-insensitively.
    /// <para>调用方拥有的协议标记，按大小写不敏感比较。</para></param>
    /// <returns>The published stage, or <see langword="null"/> when the pair is not a row of that protocol.
    /// <para>公布的阶段；该组合不是该协议的行时为 <see langword="null"/>。</para></returns>
    internal static BootPortStage? StageOfPort(ushort vendorId, ushort productId, string protocolToken)
        => TryFind(vendorId, productId, out var entry)
            && string.Equals(entry.ProtocolToken, protocolToken, StringComparison.OrdinalIgnoreCase)
                ? entry.Stage
                : null;

    /// <summary>
    /// Resolves the protocol that owns a pair, taking the exclusion table and the two range rules into account.
    /// <para>结合排除表与两条区间规则，解析拥有某个组合的协议。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID, or <see langword="null"/> when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 <see langword="null"/>。</para></param>
    /// <returns>The protocol token, or <see langword="null"/> when no rule claims the pair.
    /// <para>协议标记；没有任何规则声明该组合时为 <see langword="null"/>。</para></returns>
    /// <remarks>
    /// <see cref="RockchipBootromRule.MscExcludedDevices"/> is consulted first and rejects its pairs outright; without that
    /// check a mass-storage implementation whose product id merely lands inside
    /// the Rockchip numeric range would be mistaken for a download port.
    /// <para>先查询 <see cref="RockchipBootromRule.MscExcludedDevices"/> 并直接拒绝其中的组合；缺少该检查时，
    /// 产品 ID 仅仅落在瑞芯微数字区间内的大容量存储实现会被误判为下载端口。</para>
    /// </remarks>
    internal static string? ProtocolFor(ushort vendorId, ushort? productId)
    {
        if (productId is not ushort present)
        {
            return null;
        }

        if (RockchipBootromRule.IsMscExcluded(vendorId, present))
        {
            return null;
        }

        if (TryFind(vendorId, present, out var entry))
        {
            return entry.ProtocolToken;
        }

        if (NvidiaRcmRule.IsEndpoint(vendorId, present))
        {
            return "tegra";
        }

        return vendorId == RockchipBootromRule.RockchipVendorId && RockchipBootromRule.IsBootromProduct(present) ? "rkdl" : null;
    }

    /// <summary>
    /// Resolves the canonical protocol identity that owns a pair, as a fail-closed strongly typed projection of
    /// <see cref="ProtocolFor"/>.
    /// <para>解析拥有某个组合的规范协议身份，作为 <see cref="ProtocolFor"/> 的 fail-closed 强类型投影。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor ID. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product ID, or <see langword="null"/> when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 <see langword="null"/>。</para></param>
    /// <returns>The validated identity, or <see langword="null"/> when no rule claims the pair or its token is not a
    /// known protocol. <para>已验证的协议身份；没有规则声明该组合，或其标记不是已知协议时为 <see langword="null"/>。</para></returns>
    /// <remarks>
    /// Every value is derived from <see cref="ProtocolFor"/>, so the string and typed projections cannot disagree;
    /// a malformed token is rejected instead of being wrapped in an identity.
    /// <para>所有取值都从 <see cref="ProtocolFor"/> 派生，因此字符串投影与强类型投影不会分歧；不合法的标记会被拒绝，
    /// 而不会包装成协议身份。</para>
    /// </remarks>
    internal static ProtocolId? ProtocolIdFor(ushort vendorId, ushort? productId)
        => ProtocolId.TryParse(ProtocolFor(vendorId, productId), out var protocol) ? protocol : null;
}