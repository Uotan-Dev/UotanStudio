using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One extra device whose slot the device table carries: the 64-byte tag and the block count of
/// <c>struct erofs_device_info</c>. The unified start block is computed by the writer as the running total, never
/// taken from the caller.
/// <para>设备表槽位承载的一台额外设备：<c>struct erofs_device_info</c> 的 64 字节 tag 与块数。
/// 统一首块由写入方按累计值算出，绝不取自调用方。</para>
/// </summary>
/// <remarks>
/// <para>The writer never consults <c>sbi-&gt;devs[i].uniaddr</c>: it starts from
/// <c>sbi-&gt;primarydevice_blocks</c> and adds each device's block count in slot order.</para>
/// <para>写入方从不参考 <c>sbi-&gt;devs[i].uniaddr</c>：它从 <c>sbi-&gt;primarydevice_blocks</c> 起按槽位顺序累加每台
/// 设备的块数。</para>
/// </remarks>
internal readonly struct ErofsDeviceTableSlot
{
    /// <summary>Names one extra device slot. <para>指名一个额外设备槽。</para></summary>
    /// <param name="tag">Device identity bytes (<c>devs[i].tag</c>), at most 64 and zero-padded by the writer.
    /// <para>设备身份字节（<c>devs[i].tag</c>），最多 64 字节，由写入方补零。</para></param>
    /// <param name="blocks">Total block count of that device (<c>devs[i].blocks</c>).
    /// <para>该设备的块总数（<c>devs[i].blocks</c>）。</para></param>
    internal ErofsDeviceTableSlot(ReadOnlyMemory<byte> tag, ulong blocks)
    {
        Tag = tag;
        Blocks = blocks;
    }

    /// <summary>Device identity stored in <c>struct erofs_deviceslot.tag</c>.
    /// <para>存入 <c>struct erofs_deviceslot.tag</c> 的设备身份。</para></summary>
    internal ReadOnlyMemory<byte> Tag { get; }

    /// <summary>Total block count of the device, split over <c>blocks_lo</c>/<c>blocks_hi</c>.
    /// <para>该设备的块总数，拆分到 <c>blocks_lo</c>/<c>blocks_hi</c>。</para></summary>
    internal ulong Blocks { get; }
}

/// <summary>
/// The extra-device table of the planner: it reserves the <c>DEVT</c> buffer (<c>erofs_mkfs_init_devices()</c>,
/// <c>lib/super.c:378-403</c>) and later writes the slots with their running unified start block
/// (<c>erofs_write_device_table()</c>, <c>lib/super.c:405-449</c>).
/// <para>规划器的额外设备表：预留 <c>DEVT</c> 缓冲（<c>erofs_mkfs_init_devices()</c>，<c>lib/super.c:378-403</c>），
/// 随后带累计统一首块写出各槽位（<c>erofs_write_device_table()</c>，<c>lib/super.c:405-449</c>）。</para>
/// </summary>
/// <remarks>
/// <para>The two phases run at different points of the build and neither may move: the reservation happens before the
/// tree is walked (<c>mkfs/main.c:1924-1931</c>) and the write happens inside <c>erofs_importer_flush_all()</c>
/// (<c>lib/importer.c:131</c>), after the primary block count is known and before everything is flushed. Slots are
/// written straight to the device rather than through a flush handler, while the buffer stays pending with a
/// <c>skip_write</c> handler so the block is padded by the ordinary flush path.</para>
/// <para>两个阶段所处的构建位置不同，且都不能移动：预留发生在遍历树之前（<c>mkfs/main.c:1924-1931</c>），写出发生在
/// <c>erofs_importer_flush_all()</c> 内（<c>lib/importer.c:131</c>），即已知主设备块数之后、整体刷出之前。槽位直接写
/// 到设备而不经刷出处理器，同时缓冲以 <c>skip_write</c> 处理器保持待定，使该块由常规刷出路径补齐。</para>
/// </remarks>
internal sealed class ErofsDeviceTablePlanner
{
    private readonly ErofsPlanContext _context;
    private readonly Stream _image;
    private IReadOnlyList<ErofsDeviceTableSlot> _devices = [];
    private ErofsBufferHead? _head;

    /// <summary>Creates the device-table module for one image. <para>为单个镜像创建设备表模块。</para></summary>
    /// <param name="context">Planning context the allocator geometry comes from.
    /// <para>分配器几何所来自的规划上下文。</para></param>
    /// <param name="image">Primary device in image coordinates, where the slots are written.
    /// <para>镜像坐标下的主设备，槽位写到这里。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> or <paramref name="image"/> is
    /// <see langword="null"/>. <para><paramref name="context"/> 或 <paramref name="image"/> 为
    /// <see langword="null"/> 时抛出。</para></exception>
    internal ErofsDeviceTablePlanner(ErofsPlanContext context, Stream image)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(image);
        _context = context;
        _image = image;
    }

    /// <summary>Number of extra devices the image declares (<c>sbi-&gt;extra_devices</c>), zero until a table is reserved.
    /// <para>镜像声明的额外设备数量（<c>sbi-&gt;extra_devices</c>），在预留设备表之前为零。</para></summary>
    internal int ExtraDevices => _devices.Count;

    /// <summary>First slot of the table in 128-byte units (<c>sbi-&gt;devt_slotoff</c>).
    /// <para>该表首个槽位，以 128 字节为单位（<c>sbi-&gt;devt_slotoff</c>）。</para></summary>
    internal ushort SlotOffset { get; private set; }

    /// <summary>Whether the image carries a reserved device table, which is what sets the device-table incompat bit.
    /// <para>镜像是否携带已预留的设备表，正是它置位设备表不兼容特性位。</para></summary>
    internal bool Reserved => _devices.Count > 0;

    /// <summary>Block count published by the last <see cref="Write"/> (<c>sbi-&gt;total_blocks</c>).
    /// <para>最近一次 <see cref="Write"/> 发布的块数（<c>sbi-&gt;total_blocks</c>）。</para></summary>
    internal ulong TotalBlocks { get; private set; }

    /// <summary>Reserves the <c>DEVT</c> buffer for one slot per device.
    /// <para>按每台设备一个槽位预留 <c>DEVT</c> 缓冲。</para></summary>
    /// <param name="devices">Extra devices in slot order; an empty list returns early and leaves <c>s_extra_devices</c>
    /// and the feature bit clear. <para>按槽位顺序的额外设备；空列表提前返回，使 <c>s_extra_devices</c>
    /// 与特性位保持清零。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or a negative status when a tag is wider than its slot or the
    /// allocation fails. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；tag 宽于槽位或分配失败时为负状态。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="devices"/> is <see langword="null"/>.
    /// <para><paramref name="devices"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <remarks>
    /// <para>Calling this twice is harmless: a table that is already reserved or already written is left untouched, so
    /// the driver may reserve at the planned position and still call the cross-platform write entry point later.</para>
    /// <para>重复调用无害：已预留或已写出的表不再改动，因此驱动可以在规划位置预留，稍后仍调用跨平台的写出入口。</para>
    /// </remarks>
    internal int Reserve(IReadOnlyList<ErofsDeviceTableSlot> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if ((_devices.Count > 0) || (_head is not null))
        {
            return ErofsPlannerStatus.Success;
        }

        if (devices.Count == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        foreach (var device in devices)
        {
            if (device.Tag.Length > ErofsDeviceSlot.TagSize)
            {
                // The on-disk slot cannot express this: the tag is a fixed 64-byte array. Truncating a digest would
                // silently change the device identity, so the reservation is refused instead.
                // 盘上槽位无法表达该情况：tag 是固定 64 字节数组。截断摘要会静默改变设备身份，因此拒绝预留。
                return ErofsPlannerStatus.NotSupported;
            }
        }

        var manager = ManagerOrThrow();
        var size = (ulong)ErofsLayoutConstants.DeviceSlotSize * (ulong)devices.Count;
        var head = manager.Allocate(ErofsBufferType.DeviceTable, size, 0, out var allocated);
        if (head is null)
        {
            return allocated;
        }

        // Reservation: map the block, install the skip-write handler, devt_slotoff = btell / 128.
        // 预留：映射该块、安装跳过写出的处理器，devt_slotoff = btell / 128。
        manager.MapBlock(head.Block);
        head.Operations = ErofsBufferOps.SkipWrite;
        SlotOffset = unchecked((ushort)(manager.Tell(head, false) / ErofsLayoutConstants.DeviceSlotSize));

        _head = head;
        _devices = devices;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes every slot with its running unified start block and drops the table buffer
    /// (<c>erofs_write_device_table()</c>, <c>lib/super.c:405-449</c>). <para>带累计统一首块写出每个槽位并丢弃该表缓冲
    /// （<c>erofs_write_device_table()</c>，<c>lib/super.c:405-449</c>）。</para></summary>
    /// <param name="primaryDeviceBlocks">Block count of the primary device the first unified address starts at
    /// (<c>sbi-&gt;primarydevice_blocks</c>). <para>首个统一地址起始处的主设备块数
    /// （<c>sbi-&gt;primarydevice_blocks</c>）。</para></param>
    /// <param name="deviceTableDeclared">Whether the superblock declares the device-table feature, which decides the
    /// status of a declared table that was never reserved. <para>超级块是否声明设备表特性，它决定已声明但从未预留的表
    /// 返回什么状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or a negative status when a declared table was never reserved or
    /// a slot cannot be written. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；已声明却从未预留或槽位无法写出时
    /// 为负状态。</para></returns>
    internal int Write(ulong primaryDeviceBlocks, bool deviceTableDeclared)
    {
        var blocks = primaryDeviceBlocks;
        if (_devices.Count == 0)
        {
            TotalBlocks = blocks;
            return ErofsPlannerStatus.Success;
        }

        if (_head is null)
        {
            // Both paths return before the table is written, so a repeated call neither rewrites the table nor moves
            // s_total_blocks.
            // 两条路径都在写出该表之前返回，因此重复调用既不重写该表，也不改动 s_total_blocks。
            return deviceTableDeclared ? ErofsPlannerStatus.Success : ErofsPlannerStatus.InvalidArgument;
        }

        var manager = ManagerOrThrow();
        var position = manager.Tell(_head, false);
        if (position == ErofsLayoutConstants.NullAddress)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var buffer = new byte[ErofsLayoutConstants.DeviceSlotSize];
        foreach (var device in _devices)
        {
            // The slot is built from nblocks, the device's own block count and its tag, and nblocks then advances by
            // that block count. The high halves are written unconditionally, because the on-disk struct always has
            // them; only the reader gates them on INCOMPAT_48BIT.
            // 槽位由 nblocks、该设备自身块数与 tag 组装，随后 nblocks 推进该块数。高半部分无条件写出，
            // 因为盘上结构体始终包含它们；只有读取方以 INCOMPAT_48BIT 为条件启用。
            var slot = new ErofsDeviceSlot
            {
                Tag = device.Tag.ToArray(),
                Blocks = device.Blocks,
                UniAddr = blocks,
            };
            slot.WriteTo(buffer);

            var written = ErofsPlannerImageIo.Write(_image, position, buffer);
            if (written < 0)
            {
                return written;
            }

            position += ErofsLayoutConstants.DeviceSlotSize;
            blocks += device.Blocks;
        }

        // The head is dropped directly, which frees the block after counting it as metadata.
        // 该头被直接丢弃，在计入元数据块之后释放该块。
        manager.Drop(_head, false);
        _head = null;

        TotalBlocks = blocks;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Returns the buffer manager of this image. <para>返回本镜像的缓冲管理器。</para></summary>
    /// <returns>The manager the context owns. <para>上下文拥有的管理器。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the context has no manager yet.
    /// <para>上下文尚无管理器时抛出。</para></exception>
    private ErofsBufferManager ManagerOrThrow()
        => _context.Manager
            ?? throw new InvalidOperationException(
                "The final block geometry is unknown: create the buffer manager before planning the device table.");
}