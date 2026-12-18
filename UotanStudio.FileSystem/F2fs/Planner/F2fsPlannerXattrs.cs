using System.Text;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// One encoded F2FS extended-attribute name: the on-disk name index and the short name bytes following it.
/// <para>一个编码后的 F2FS 扩展属性名：磁盘名称索引与其后的短名称字节。</para>
/// </summary>
/// <param name="Index">On-disk name index stored in the attribute entry.
/// <para>属性条目中存储的磁盘名称索引。</para></param>
/// <param name="Name">Short name stored after the index, encoded as UTF-8.
/// <para>索引之后存储的短名称，按 UTF-8 编码。</para></param>
internal readonly record struct F2fsXattrName(byte Index, string Name);

/// <summary>
/// Maps prefixed extended-attribute names to the on-disk index and short name layout F2FS stores, and validates
/// name and value bounds before any inode is modified.
/// <para>把带前缀的扩展属性名映射为 F2FS 存储的磁盘索引与短名称布局，并在修改任何 inode 之前校验名称与值边界。</para>
/// </summary>
internal static class F2fsXattrNames
{
    private const int MaximumNameBytes = 255;

    private const int MaximumValueBytes = ushort.MaxValue;

    /// <summary>
    /// Parses a prefixed attribute name into its on-disk index and short name.
    /// <para>把带前缀的属性名解析为磁盘索引与短名称。</para>
    /// </summary>
    /// <param name="name">Prefixed name such as <c>security.selinux</c>, <c>user.note</c> or
    /// <c>system.posix_acl_access</c>. <para>带前缀的名称，例如 <c>security.selinux</c>、<c>user.note</c> 或
    /// <c>system.posix_acl_access</c>。</para>
    /// </param>
    /// <returns>The index and short name. <para>索引与短名称。</para></returns>
    /// <exception cref="FileSystemUnsupportedFeatureException">The namespace has no encoding in this image builder.
    /// <para>该命名空间在本镜像构建器中没有编码方式。</para></exception>
    /// <exception cref="ArgumentException">The name is empty, has an empty short name where one is required, or its
    /// UTF-8 short name exceeds 255 bytes. <para>名称为空、需要短名称时短名称为空，或其 UTF-8 短名称超过 255 字节。</para></exception>
    internal static F2fsXattrName Parse(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.Equals("system.posix_acl_access", StringComparison.Ordinal))
        {
            return new F2fsXattrName(2, string.Empty);
        }

        if (name.Equals("system.posix_acl_default", StringComparison.Ordinal))
        {
            return new F2fsXattrName(3, string.Empty);
        }

        if (TryPrefix(name, "user.", out var remainder))
        {
            return Build(1, remainder, name);
        }

        if (TryPrefix(name, "trusted.", out remainder))
        {
            return Build(4, remainder, name);
        }

        if (TryPrefix(name, "lustre.", out remainder))
        {
            return Build(5, remainder, name);
        }

        if (TryPrefix(name, "security.", out remainder))
        {
            return Build(6, remainder, name);
        }

        if (TryPrefix(name, "encryption.", out remainder))
        {
            return Build(9, remainder, name);
        }

        const string indexedPrefix = "f2fs.index";
        if (name.StartsWith(indexedPrefix, StringComparison.Ordinal))
        {
            var separator = name.IndexOf('.', indexedPrefix.Length);
            if (separator > indexedPrefix.Length
                && byte.TryParse(name.AsSpan(indexedPrefix.Length, separator - indexedPrefix.Length), out var index)
                && index != 0)
            {
                return Build(index, name[(separator + 1)..], name);
            }
        }

        throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS xattr namespace: {name}.");
    }

    /// <summary>
    /// Validates that an attribute value fits the 16-bit on-disk value-length field.
    /// <para>校验属性值是否落在磁盘 16 位值长度字段范围内。</para>
    /// </summary>
    /// <param name="value">Raw attribute value bytes. <para>属性值的原始字节。</para></param>
    /// <exception cref="ArgumentException">The value exceeds 65535 bytes. <para>值超过 65535 字节。</para></exception>
    internal static void ValidateValue(ReadOnlySpan<byte> value)
    {
        if (value.Length > MaximumValueBytes)
        {
            throw new ArgumentException($"F2FS xattr value exceeds {MaximumValueBytes} bytes.", nameof(value));
        }
    }

    internal static string Key(byte index, ReadOnlySpan<byte> shortName)
    {
        var prefix = index switch
        {
            1 => "user.",
            2 => "system.posix_acl_access",
            3 => "system.posix_acl_default",
            4 => "trusted.",
            5 => "lustre.",
            6 => "security.",
            9 => "encryption.",
            _ => "f2fs.index" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
        };
        return prefix + Encoding.UTF8.GetString(shortName);
    }

    private static F2fsXattrName Build(byte index, string shortName, string fullName)
    {
        if (shortName.Length == 0)
        {
            throw new ArgumentException($"F2FS xattr name '{fullName}' has an empty short name.", nameof(fullName));
        }

        if (Encoding.UTF8.GetByteCount(shortName) > MaximumNameBytes)
        {
            throw new ArgumentException($"F2FS xattr short name exceeds {MaximumNameBytes} bytes.", nameof(fullName));
        }

        return new F2fsXattrName(index, shortName);
    }

    private static bool TryPrefix(string name, string prefix, out string remainder)
    {
        if (name.StartsWith(prefix, StringComparison.Ordinal))
        {
            remainder = name[prefix.Length..];
            return true;
        }

        remainder = string.Empty;
        return false;
    }
}