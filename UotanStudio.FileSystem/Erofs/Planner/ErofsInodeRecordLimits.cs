namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The inode attributes that decide the record width, mirroring the checks of
/// <c>erofs_should_use_inode_extended()</c>. The mtime is mutable because the ignore-mtime rule clamps it to
/// the superblock epoch as a side effect of deciding the width.
/// <para>决定记录宽度的 inode 属性，对应 <c>erofs_should_use_inode_extended()</c> 的各判定。mtime 可变，
/// 因为“忽略 mtime”规则会在判定宽度的同时把它钳到超级块 epoch。</para>
/// </summary>
internal sealed class ErofsInodeRecordLimits
{
    /// <summary>File size (<c>inode-&gt;i_size</c>); above <see cref="uint.MaxValue"/> it needs the extended form.
    /// <para>文件大小（<c>inode-&gt;i_size</c>）；超过 <see cref="uint.MaxValue"/> 时需要扩展形。</para></summary>
    internal ulong Size { get; init; }

    /// <summary>Owner id (<c>inode-&gt;i_uid</c>); above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>属主 id（<c>inode-&gt;i_uid</c>）；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Uid { get; init; }

    /// <summary>Group id (<c>inode-&gt;i_gid</c>); above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>属组 id（<c>inode-&gt;i_gid</c>）；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Gid { get; init; }

    /// <summary>Link count (<c>inode-&gt;i_nlink</c>); above <see cref="ushort.MaxValue"/> it needs the extended form.
    /// <para>链接数（<c>inode-&gt;i_nlink</c>）；超过 <see cref="ushort.MaxValue"/> 时需要扩展形。</para></summary>
    internal uint Nlink { get; init; }

    /// <summary>Modification time (<c>inode-&gt;i_mtime</c>), clamped to the epoch when mtime is ignored.
    /// <para>修改时间（<c>inode-&gt;i_mtime</c>），忽略 mtime 时被钳到 epoch。</para></summary>
    internal long Mtime { get; set; }
}