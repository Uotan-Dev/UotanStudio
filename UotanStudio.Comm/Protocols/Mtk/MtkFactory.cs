using UotanStudio.Comm.Protocols.BootPort;
using UotanStudio.Comm.Protocols.Common;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>
/// Factory for creating <see cref="MtkSession"/> instances from USB device sessions bound to
/// the MediaTek boot chain (BROM 0E8D:0003, preloader/DA 0E8D:2000|2001|201D|20FF|3000|6000) or the OEM
/// vendor ids this client treats as MediaTek download ports (0x1004 LG, 0x22D9 OPPO, 0x0FCE Sony).
/// <para>从绑定联发科启动链（BROM 0E8D:0003、preloader/DA 0E8D:2000|2001|201D|20FF|3000|6000）的 USB 设备会话，或本客户端
/// 视为联发科下载端口的 OEM 厂商 ID（0x1004 LG、0x22D9 OPPO、0x0FCE Sony）创建
/// <see cref="MtkSession"/> 实例的工厂。</para>
/// </summary>
internal sealed class MtkFactory : IProtocolFactory
{
    /// <summary>
    /// Gets the protocol name.
    /// <para>获取协议名称。</para>
    /// </summary>
    public string ProtocolName => "mtk";

    /// <summary>
    /// Tries to create an MTK session over the specified USB transport session. The session is
    /// not initialized here; call <see cref="MtkSession.InitializeAsync"/> to run the handshake.
    /// <para>尝试在指定 USB 传输会话上创建 MTK 会话。此处不做初始化；调用
    /// <see cref="MtkSession.InitializeAsync"/> 执行握手。</para>
    /// </summary>
    public bool TryCreate(IUsbDeviceSession transport, out IProtocolSession? session)
    {
        session = null;
        try
        {
            if (!Matches(transport.DeviceInfo))
            {
                return false;
            }

            var created = new MtkSession(new UsbDeviceTransport(transport));
            created.NoteUsbDescriptor(transport.DeviceInfo);
            session = created;
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal bool Matches(UsbDeviceInfo info) => IsMtkBootromPort(info.VendorId, info.ProductId);

    /// <summary>
    /// Reports whether the pair is a MediaTek boot download port this protocol can open a session on. The port list
    /// is not restated here: it is the MediaTek rows of <see cref="BootPortTable"/>, which discovery, the shared
    /// classifier and the mode classifier read as well, so a port reported as MediaTek is always openable as a
    /// MediaTek session.
    /// <para>报告该组合是否为本协议可以建立会话的联发科启动下载端口。端口清单不在此重述：它是
    /// <see cref="BootPortTable"/> 中的联发科行，发现层、共享分类器与模式分类器也读取它，因此被报为联发科的端口总能建立
    /// 联发科会话。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id. <para>USB 产品 ID。</para></param>
    /// <returns><see langword="true"/> for a documented MediaTek download port.
    /// <para>对已记载的联发科下载端口返回 <see langword="true"/>。</para></returns>
    internal static bool IsMtkBootromPort(ushort vendorId, ushort productId)
        => BootPortTable.IsPortOf(vendorId, productId, "mtk");

    /// <summary>
    /// Reports whether the pair is an OEM rebranding of a MediaTek boot download port, and resolves the boot stage
    /// that rebranding publishes. LG <c>0x1004:0x6000</c> and OPPO <c>0x22D9:0x0006</c> are preloader ports, while
    /// Sony <c>0x0FCE:0xF200</c>, <c>0xD1E9</c>, <c>0xD1E2</c>, <c>0xD1EC</c> and <c>0xD1DD</c> are boot ROM ports;
    /// no other product id under those vendor ids is a download port.
    /// <para>报告该组合是否为联发科启动下载端口的 OEM 换牌版本，并解析该换牌公布的启动阶段。LG
    /// <c>0x1004:0x6000</c> 与 OPPO <c>0x22D9:0x0006</c> 是 preloader 端口，索尼 <c>0x0FCE:0xF200</c>、<c>0xD1E9</c>、
    /// <c>0xD1E2</c>、<c>0xD1EC</c> 与 <c>0xD1DD</c> 是 boot ROM 端口；这些厂商 ID 下的其它产品 ID 都不是下载端口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id. <para>USB 产品 ID。</para></param>
    /// <param name="stage">Receives the stage the rebranding publishes, or <see langword="null"/> when the pair is
    /// not a rebranding row. <para>接收该换牌公布的阶段；组合不是换牌行时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> for a documented OEM download port.
    /// <para>对已记载的 OEM 下载端口返回 <see langword="true"/>。</para></returns>
    internal static bool IsOemDownloadPort(ushort vendorId, ushort productId, out BootPortStage? stage)
    {
        var found = BootPortTable.TryFindOemRebrand(vendorId, productId, out var entry);
        stage = found ? entry.Stage : null;
        return found;
    }
}