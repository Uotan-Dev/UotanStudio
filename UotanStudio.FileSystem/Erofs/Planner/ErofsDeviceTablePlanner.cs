using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal readonly struct ErofsDeviceTableSlot
{
    /// <summary>Names one extra device slot. <para>指名一个额外设备槽。</para></summary>
    /// <param name="tag">Device identity bytes, at most 64 and zero-padded by the writer.
    /// <para>设备身份字节，最多 64 字节，由写入方补零。</para></param>
    /// <param name="blocks">Total block count of that device.
    /// <para>该设备的块总数。</para></param>
    internal ErofsDeviceTableSlot(ReadOnlyMemory<byte> tag, ulong blocks)
    {
        Tag = tag;
        Blocks = blocks;
    }

    internal ReadOnlyMemory<byte> Tag { get; }

    internal ulong Blocks { get; }
}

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

    internal int ExtraDevices => _devices.Count;

    internal ushort SlotOffset { get; private set; }

    internal bool Reserved => _devices.Count > 0;

    internal ulong TotalBlocks { get; private set; }

    /// <summary>Reserves the device-table buffer for one slot per device.
    /// <para>按每台设备一个槽位预留设备表缓冲。</para></summary>
    /// <param name="devices">Extra devices in slot order; an empty list returns early and leaves the extra-device
    /// count and the feature bit clear. <para>按槽位顺序的额外设备；空列表提前返回，使额外设备数与特性位保持清零。</para></param>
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

        manager.MapBlock(head.Block);
        head.Operations = ErofsBufferOps.SkipWrite;
        SlotOffset = unchecked((ushort)(manager.Tell(head, false) / ErofsLayoutConstants.DeviceSlotSize));

        _head = head;
        _devices = devices;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes every slot with its running unified start block and drops the table buffer.
    /// <para>带累计统一首块写出每个槽位并丢弃该表缓冲。</para></summary>
    /// <param name="primaryDeviceBlocks">Block count of the primary device the first unified address starts at.
    /// <para>首个统一地址起始处的主设备块数。</para></param>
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