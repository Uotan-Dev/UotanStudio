namespace UotanStudio.WindowsImage;

/// <summary>Detects Windows image containers from bounded headers. <para>从有界文件头检测 Windows 映像容器。</para></summary>
public static class WindowsImageProbe
{
    private static ReadOnlySpan<byte> WimMagic => "MSWIM\0\0"u8;

    /// <summary>Detects a container from a bounded header sample. <para>从有界头部样本检测容器。</para></summary>
    /// <param name="header">Leading bytes of the container; a sample shorter than an ISO descriptor can only detect WIM. <para>容器起始字节；短于 ISO 描述符的样本只能识别 WIM。</para></param>
    /// <returns>The detected kind. <para>检测得到的容器类型。</para></returns>
    public static WindowsImageKind Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 19 * 2048 + 7)
        {
            var descriptor = header.Slice(16 * 2048, 7);
            if (descriptor[0] == 1 && descriptor[1..6].SequenceEqual("CD001"u8)) { return WindowsImageKind.Iso; }
            descriptor = header.Slice(19 * 2048, 7);
            if (descriptor[0] == 0 && descriptor[1..6].SequenceEqual("NSR02"u8)) { return WindowsImageKind.Iso; }
        }

        return header.Length >= 7 && header[..7].SequenceEqual(WimMagic)
            ? WindowsImageKind.Wim
            : WindowsImageKind.Unknown;
    }

    /// <summary>Detects a container from a seekable stream without consuming it. <para>从可寻址流检测容器且不消耗当前位置。</para></summary>
    /// <param name="stream">A readable, seekable stream. <para>可读且可寻址的流。</para></param>
    /// <returns>The detected kind. <para>检测得到的容器类型。</para></returns>
    public static WindowsImageKind Detect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { return WindowsImageKind.Unknown; }
        var origin = stream.Position;
        try
        {
            var length = (int)Math.Min(stream.Length, 19 * 2048L + 7);
            Span<byte> header = stackalloc byte[length];
            stream.Position = 0;
            stream.ReadExactly(header);
            return Detect(header);
        }
        finally { stream.Position = origin; }
    }

    /// <summary>Detects a container from a file path. <para>从文件路径检测容器。</para></summary>
    /// <param name="path">The input path. <para>输入路径。</para></param>
    /// <returns>The detected kind, or <see cref="WindowsImageKind.Unknown"/> when the path is missing, unreadable, a directory, a symbolic link or another reparse point. <para>检测得到的容器类型；路径不存在、不可读、为目录、符号链接或其他重解析点时返回 <see cref="WindowsImageKind.Unknown"/>。</para></returns>
    public static WindowsImageKind Detect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                return WindowsImageKind.Unknown;
            }

            using var stream = File.OpenRead(path);
            var kind = Detect(stream);
            return kind == WindowsImageKind.Wim && string.Equals(Path.GetExtension(path), ".esd", StringComparison.OrdinalIgnoreCase)
                ? WindowsImageKind.Esd
                : kind;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return WindowsImageKind.Unknown;
        }
    }
}