using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Reads one host file's extended attributes through <c>llistxattr()</c> and <c>lgetxattr()</c>, the entry points
/// behind <c>erofs_scan_file_xattrs()</c> (xattr.c:658) and its <c>read_xattrs_from_file()</c> callee (xattr.c:453).
/// The <c>l</c> forms never follow a symbolic link, so a link reports its own (usually empty) attribute set instead
/// of its target's. Only Linux exposes these names; every other host reports an empty set, which is what a host
/// without extended attributes looks like anyway.
/// <para>
/// 通过 <c>llistxattr()</c> 与 <c>lgetxattr()</c> 读取单个宿主文件的扩展属性，即 <c>erofs_scan_file_xattrs()</c>
/// （xattr.c:658）及其 <c>read_xattrs_from_file()</c>（xattr.c:453）背后的两个入口。带 <c>l</c> 的形式不跟随
/// 符号链接，因此链接报告自己的（通常为空的）属性集，而不是目标的属性集。只有 Linux 提供这些名称；其他宿主一律
/// 返回空集，这也正是没有扩展属性的宿主的形态。
/// </para>
/// </summary>
/// <remarks>
/// <para>The returned list uses the per-inode order the format fixes: the key bytes, then the value bytes.</para>
/// <para>返回列表采用格式固定的逐 inode 顺序：先键字节、后值字节。</para>
/// <para>An attribute name is modeled as a string, so a name whose bytes are not valid UTF-8 cannot be
/// represented and is skipped; Linux attribute names in the namespaces EROFS stores are ASCII in practice.</para>
/// <para>属性名按字符串建模，因此字节不是合法 UTF-8 的名称无法表示并被跳过；EROFS 所存命名空间的
/// Linux 属性名实际均为 ASCII。</para>
/// </remarks>
internal static unsafe partial class ErofsHostXattrReader
{
    /// <summary>Linux <c>ENODATA</c>, the errno both probes report for an attribute that does not exist.
    /// <para>Linux 的 <c>ENODATA</c>，即两个探测在属性不存在时报告的 errno。</para></summary>
    private const int ErrorNoData = 61;

    /// <summary>Linux <c>ENOTSUP</c> (the same value as <c>EOPNOTSUPP</c>), which means the filesystem carries
    /// no extended attributes at all. <para>Linux 的 <c>ENOTSUP</c>（与 <c>EOPNOTSUPP</c> 同值），表示该文件
    /// 系统完全不携带扩展属性。</para></summary>
    private const int ErrorNotSupported = 95;

    /// <summary>Upper bound of one name list (<c>XATTR_LIST_MAX</c>), which keeps a hostile host from making the
    /// reader allocate unbounded memory. <para>单个名称列表的上限（<c>XATTR_LIST_MAX</c>），防止恶意宿主让读取
    /// 方分配无界内存。</para></summary>
    private const int MaxListBytes = 1 << 16;

    /// <summary>Upper bound of one value (<c>XATTR_SIZE_MAX</c>). <para>单个属性值的上限
    /// （<c>XATTR_SIZE_MAX</c>）。</para></summary>
    private const int MaxValueBytes = 1 << 16;

    /// <summary>Reads every extended attribute of one host path, without following a symbolic link.
    /// <para>读取单个宿主路径的全部扩展属性，不跟随符号链接。</para></summary>
    /// <param name="path">Host path to inspect. <para>待检查的宿主路径。</para></param>
    /// <param name="entries">Receives the attributes in the format's list order; empty when the host carries none,
    /// the path is not on Linux, or the filesystem reports no extended-attribute support.
    /// <para>按格式的列表顺序接收属性；宿主没有属性、路径不在 Linux 上，或文件系统不支持扩展属性时为空。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative <c>-errno</c> style status the caller must
    /// propagate, because an unreadable attribute list or value aborts the build.
    /// <para><see cref="ErofsPlannerStatus.Success"/>，或调用方必须传播的负 <c>-errno</c> 式状态：名称列表或
    /// 属性值读不出来时会中止构建。</para></returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is <see langword="null"/> or
    /// empty. <para><paramref name="path"/> 为 <see langword="null"/> 或空时抛出。</para></exception>
    internal static int Read(string path, out List<ErofsXattrEntry> entries)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        entries = [];
        if (!OperatingSystem.IsLinux())
        {
            return ErofsPlannerStatus.Success;
        }

        var status = ReadNames(path, out var names);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // The sort key keeps the raw name bytes so a name that does not round-trip through UTF-8 is ordered the
        // way the kernel reported it instead of the way the replacement characters happen to compare.
        // 排序键保留原始名称字节，使无法经 UTF-8 往返的名称按内核报告的顺序排列，而不是按替换字符碰巧比较的结果。
        var ordered = new List<(byte[] Key, ErofsXattrEntry Entry)>(names.Count);
        foreach (var nameBytes in names)
        {
            var name = Encoding.UTF8.GetString(nameBytes);
            var valueStatus = ReadValue(path, name, out var value);
            if (valueStatus == -ErrorNoData)
            {
                // An attribute that vanished between the list and the value read is skipped.
                // 在名称列表与取值之间消失的属性会被跳过。
                continue;
            }

            if (ErofsPlannerStatus.Failed(valueStatus))
            {
                return valueStatus;
            }

            ordered.Add((nameBytes, new ErofsXattrEntry { Name = name, Value = value }));
        }

        ordered.Sort(static (left, right) =>
            CompareBuffers(left.Key, left.Entry.Value, right.Key, right.Entry.Value));
        entries = new List<ErofsXattrEntry>(ordered.Count);
        foreach (var item in ordered)
        {
            entries.Add(item.Entry);
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Orders two attributes by key bytes and then value bytes, so a list the caller merged from several
    /// sources keeps that byte order. <para>按键字节、再按值字节比较两个属性，使调用方从多个来源合并出的列表
    /// 保持该字节序。</para></summary>
    /// <param name="left">Left attribute. <para>左属性。</para></param>
    /// <param name="right">Right attribute. <para>右属性。</para></param>
    /// <returns>A negative value, zero or a positive value as <paramref name="left"/> sorts before, equal to or
    /// after <paramref name="right"/>. <para><paramref name="left"/> 排在 <paramref name="right"/> 之前、
    /// 相等或之后时分别为负值、零或正值。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>任一参数为 <see langword="null"/> 时抛出。</para></exception>
    internal static int CompareEntries(ErofsXattrEntry left, ErofsXattrEntry right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return CompareBuffers(Encoding.UTF8.GetBytes(left.Name), left.Value,
            Encoding.UTF8.GetBytes(right.Name), right.Value);
    }

    /// <summary>Sorts a merged attribute list with <see cref="CompareEntries"/>.
    /// <para>用 <see cref="CompareEntries"/> 对合并后的属性表排序。</para></summary>
    /// <param name="entries">List to sort in place. <para>就地排序的列表。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is
    /// <see langword="null"/>. <para><paramref name="entries"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal static void SortEntries(List<ErofsXattrEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        entries.Sort(CompareEntries);
    }

    private static int ReadNames(string path, out List<byte[]> names)
    {
        names = [];
        var length = ListXattr(path, null, 0);
        if (length < 0)
        {
            // A filesystem without xattr support and a file without attributes are the same answer as far as
            // the image is concerned, so -ENODATA and -ENOTSUP are treated alike.
            // 对镜像而言，不支持 xattr 的文件系统与没有属性的文件给出同一答案，因此 -ENODATA 与 -ENOTSUP 同样处理。
            var error = Marshal.GetLastPInvokeError();
            return error is ErrorNoData or ErrorNotSupported ? ErofsPlannerStatus.Success : -error;
        }

        if (length <= 1)
        {
            return ErofsPlannerStatus.Success;
        }

        if (length > MaxListBytes)
        {
            return ErofsPlannerStatus.Overflow;
        }

        var buffer = new byte[(int)length];
        nint read;
        fixed (byte* pointer = buffer)
        {
            read = ListXattr(path, pointer, (nuint)buffer.Length);
        }

        if (read < 0)
        {
            return -Marshal.GetLastPInvokeError();
        }

        if (read > buffer.Length)
        {
            return ErofsPlannerStatus.Overflow;
        }

        var limit = (int)read;
        var cursor = 0;
        while (cursor < limit)
        {
            var terminator = Array.IndexOf(buffer, (byte)0, cursor, limit - cursor);
            if (terminator < 0)
            {
                // The kernel always terminates every name; stopping instead of reading past the list keeps a
                // malformed buffer from inventing an attribute.
                // 内核总会终止每个名称；在此停止而不是越过列表继续读取，避免畸形缓冲区凭空造出属性。
                break;
            }

            if (terminator > cursor)
            {
                names.Add(buffer[cursor..terminator]);
            }

            cursor = terminator + 1;
        }

        return ErofsPlannerStatus.Success;
    }

    private static int ReadValue(string path, string name, out byte[] value)
    {
        value = [];
        var length = GetXattr(path, name, null, 0);
        if (length < 0)
        {
            return -Marshal.GetLastPInvokeError();
        }

        if (length == 0)
        {
            // A zero-length value is a real attribute and must be stored with its empty value.
            // 零长度值是真实属性，必须带着空值存储。
            return ErofsPlannerStatus.Success;
        }

        if (length > MaxValueBytes)
        {
            return ErofsPlannerStatus.Overflow;
        }

        var buffer = new byte[(int)length];
        nint read;
        fixed (byte* pointer = buffer)
        {
            read = GetXattr(path, name, pointer, (nuint)buffer.Length);
        }

        if (read < 0)
        {
            return -Marshal.GetLastPInvokeError();
        }

        if (read > buffer.Length)
        {
            // The value grew between the probe and the read; recording the new length without growing the buffer
            // would overrun it, so the read repeats at the reported size.
            // 值在探测与读取之间变长；只记录新长度会越界写缓冲区，因此按报告尺寸重读一次。
            if (read > MaxValueBytes)
            {
                return ErofsPlannerStatus.Overflow;
            }

            buffer = new byte[(int)read];
            fixed (byte* pointer = buffer)
            {
                read = GetXattr(path, name, pointer, (nuint)buffer.Length);
            }

            if (read < 0)
            {
                return -Marshal.GetLastPInvokeError();
            }

            if (read > buffer.Length)
            {
                return ErofsPlannerStatus.Overflow;
            }
        }

        value = read == buffer.Length ? buffer : buffer[..(int)read];
        return ErofsPlannerStatus.Success;
    }

    private static int CompareBuffers(ReadOnlySpan<byte> leftKey, ReadOnlySpan<byte> leftValue,
        ReadOnlySpan<byte> rightKey, ReadOnlySpan<byte> rightValue)
    {
        // erofs_comp_xattritem() compares the whole key/value buffer (key, NUL, value) with memcmp() over the
        // common length and then compares the two lengths. Key bytes never contain NUL, so an unequal key
        // decides the order first; equal keys leave the values and the value lengths to compare.
        // erofs_comp_xattritem() 先按公共长度用 memcmp() 比较整个键值缓冲区（键、NUL、值），再比较两个长度。
        // 键字节不含 NUL，因此键不相等即决定顺序；键相等时再比较值与值长度。
        var common = Math.Min(leftKey.Length, rightKey.Length);
        for (var i = 0; i < common; i++)
        {
            if (leftKey[i] == rightKey[i])
            {
                continue;
            }

            return leftKey[i] < rightKey[i] ? -1 : 1;
        }

        if (leftKey.Length != rightKey.Length)
        {
            return leftKey.Length < rightKey.Length ? -1 : 1;
        }

        var values = leftValue.SequenceCompareTo(rightValue);
        return values < 0 ? -1 : values > 0 ? 1 : 0;
    }

    [LibraryImport("libc", EntryPoint = "llistxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ListXattr(string path, byte* list, nuint size);

    [LibraryImport("libc", EntryPoint = "lgetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetXattr(string path, string name, byte* value, nuint size);
}