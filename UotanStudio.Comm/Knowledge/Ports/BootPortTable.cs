using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Knowledge.Ports;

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

internal readonly record struct BootPortEntry(
    ushort VendorId,
    ushort ProductId,
    string ProtocolToken,
    BootPortStage Stage,
    bool IsOemRebrand);

internal static class BootPortTable
{
    internal const ushort QualcommVendorId = 0x05C6;

    internal const ushort HuaweiVendorId = 0x12D1;
    internal const ushort HisiVcomProductId = 0x3609;

    internal const ushort MediaTekVendorId = 0x0E8D;

    internal const ushort SonyVendorId = 0x0FCE;

    internal const ushort SierraVendorId = 0x1199;

    internal const ushort NetgearVendorId = 0x0846;

    internal const ushort ZteVendorId = 0x19D2;

    internal const ushort QuectelVendorId = 0x2C7C;

    internal const ushort AllwinnerVendorId = 0x1F3A;

    internal const ushort AllwinnerFesProductId = 0xEFE8;

    internal const ushort UnisocVendorId = 0x1782;

    internal const ushort AmlogicVendorId = 0x1B8E;

    internal const ushort AmlogicWorldCupProductId = 0xC003;

    internal const ushort AmlogicAdnlProductId = 0xC004;

    internal const ushort UnisocDownloadProductId = 0x4D00;

    internal const ushort LgVendorId = 0x1004;

    internal const ushort OppoVendorId = 0x22D9;

    internal static readonly BootPortEntry[] Entries =
    [
        new(AllwinnerVendorId, AllwinnerFesProductId, "sunxi", BootPortStage.BootRom, IsOemRebrand: false),
        new(UnisocVendorId, UnisocDownloadProductId, "unisoc", BootPortStage.BootRom, IsOemRebrand: false),
        new(HuaweiVendorId, HisiVcomProductId, "hisi", BootPortStage.BootRom, IsOemRebrand: false),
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