namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The inode attributes that decide the record width. The mtime is mutable because the ignore-mtime rule
/// clamps it to the superblock epoch as a side effect of deciding the width.
/// <para>决定记录宽度的 inode 属性。mtime 可变，因为“忽略 mtime”规则会在判定宽度的同时把它钳到超级块 epoch。</para>
/// </summary>
internal sealed class ErofsInodeRecordLimits
{
    /// <summary>File size; above <see cref="uint.MaxValue"/> it needs the extended form.
    /// <para>文件大小；超过 <see cref="uint.MaxValue"/> 时需要扩展形。</para></summary>
    internal ulong Size { get; init; }

    /// <summary>Owner id; above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>属主 id；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Uid { get; init; }

    /// <summary>Group id; above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>属组 id；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Gid { get; init; }

    /// <summary>Link count; above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>链接数；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Nlink { get; init; }

    /// <summary>Modification time, clamped to the epoch when mtime is ignored.
    /// <para>修改时间，忽略 mtime 时被钳到 epoch。</para></summary>
    internal long Mtime { get; set; }
}