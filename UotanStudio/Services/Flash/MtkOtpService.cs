using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Security;

namespace UotanStudio.Services.Flash;

internal static class MtkOtpService
{
    /// <summary>Describes an eFuse cell read without touching the session, the transport or the device.
    /// <para>在不触及会话、传输与设备的前提下描述一次 eFuse 单元读取。</para></summary>
    /// <param name="hardwareCode">The hardware code selecting the cell table.
    /// <para>用于选择单元表的硬件代码。</para></param>
    /// <param name="efuseBase">The eFuse base address the cells resolve against.
    /// <para>单元解析所用的 eFuse 基址。</para></param>
    /// <param name="startIndex">The first cell index the read would request.
    /// <para>读取将要请求的首个单元索引。</para></param>
    /// <param name="count">The number of cells the read would request.
    /// <para>读取将要请求的单元数量。</para></param>
    /// <returns>The resolved plan of cells to read and cells to report.
    /// <para>已解析的计划，含将读取与将直接上报的单元。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is empty, wider than the documented table
    /// ceiling, or outside the table. <para>范围为空、超过已记载的表上限，或不在表内。</para></exception>
    internal static MtkOtpReadPreview DescribeEfuseRead(ushort hardwareCode, uint efuseBase, int startIndex,
        int count)
    {
        if (!MtkEfuseFieldTable.TryGetCells(hardwareCode, out var cells))
        {
            return new MtkOtpReadPreview(hardwareCode, efuseBase, false, [],
                $"No transcribed eFuse table exists for hardware code 0x{hardwareCode:X4}.");
        }

        MtkEfuseAccess.ValidateRange(cells, startIndex, count);
        var plan = new List<MtkOtpCellPreview>(count);
        for (var offset = 0; offset < count; offset++)
        {
            var index = checked(startIndex + offset);
            var cell = MtkEfuseAccess.ResolveCell(cells[index], efuseBase);
            plan.Add(new MtkOtpCellPreview(index, cell.Address, !cell.IsReportedWithoutRead));
        }

        return new MtkOtpReadPreview(hardwareCode, efuseBase, true, plan, null);
    }

    /// <summary>Reads eFuse cells through the framing of the family the session is already in.
    /// <para>通过会话已处家族的帧结构读取 eFuse 单元。</para></summary>
    /// <param name="session">A session already at a download-agent stage of the named family.
    /// <para>已处于所指代理家族下载代理阶段的会话。</para></param>
    /// <param name="family">The agent family whose read framing is used; no fallback occurs.
    /// <para>使用其读取帧结构的代理家族；不发生回退。</para></param>
    /// <param name="hardwareCode">The hardware code selecting the cell table.
    /// <para>用于选择单元表的硬件代码。</para></param>
    /// <param name="efuseBase">The eFuse base address supplied by the device profile.
    /// <para>由设备配置提供的 eFuse 基址。</para></param>
    /// <param name="startIndex">The first cell index to read. <para>要读取的首个单元索引。</para></param>
    /// <param name="count">The number of cells to read. <para>要读取的单元数量。</para></param>
    /// <param name="ct">Cancellation honoured before the first cell and between every cell.
    /// <para>在首个单元之前以及每个单元之间都会响应的取消令牌。</para></param>
    /// <returns>The per-cell readings in table order. <para>按表顺序排列的逐单元读取结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="family"/> is not one of the three
    /// download-agent families. <para><paramref name="family"/> 不是三个下载代理家族之一。</para></exception>
    internal static Task<MtkEfuseReading> ReadEfuseCellsAsync(MtkSession session, MtkDaProtocol family,
        ushort hardwareCode, uint efuseBase, int startIndex, int count, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (family is not (MtkDaProtocol.XFlash or MtkDaProtocol.Legacy or MtkDaProtocol.Xml))
        {
            throw new ArgumentOutOfRangeException(nameof(family),
                "eFuse reads support the XFlash, XML and Legacy download agent families.");
        }

        return family switch
        {
            MtkDaProtocol.XFlash => session.ReadXFlashEfuseCellsAsync(hardwareCode, efuseBase, startIndex, count, ct),
            MtkDaProtocol.Legacy => session.ReadLegacyEfuseCellsAsync(hardwareCode, efuseBase, startIndex, count, ct),
            _ => session.ReadXmlEfuseCellsAsync(hardwareCode, efuseBase, startIndex, count, ct)
        };
    }
}

internal sealed record MtkOtpReadPreview(ushort HardwareCode, uint EfuseBase, bool TableKnown,
    IReadOnlyList<MtkOtpCellPreview> Cells, string? Refusal);

internal sealed record MtkOtpCellPreview(int Index, uint Address, bool WouldReadFromTarget);