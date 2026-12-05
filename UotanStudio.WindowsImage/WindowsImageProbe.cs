using System.Buffers.Binary;

namespace UotanStudio.WindowsImage;

/// <summary>Detects Windows image containers from bounded headers. <para>从有界文件头检测 Windows 映像容器。</para></summary>
public static class WindowsImageProbe
{
    private static readonly byte[] WimMagic = "MSWIM\0\0\0"u8.ToArray();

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
            if (stream.Length >= 17 * 2048L + 7)
            {
                stream.Position = 16 * 2048L;
                Span<byte> descriptor = stackalloc byte[7];
                stream.ReadExactly(descriptor);
                if (descriptor[0] == 1 && descriptor[1..6].SequenceEqual("CD001"u8)) { return WindowsImageKind.Iso; }
                stream.Position = 19 * 2048L;
                stream.ReadExactly(descriptor);
                if (descriptor[0] == 0 && descriptor[1..6].SequenceEqual("NSR02"u8)) { return WindowsImageKind.Iso; }
            }
            if (stream.Length >= 8)
            {
                stream.Position = 0;
                Span<byte> magic = stackalloc byte[8];
                stream.ReadExactly(magic);
                if (magic[..7].SequenceEqual(WimMagic.AsSpan(0, 7)))
                {
                    return WindowsImageKind.Wim;
                }
            }
            return WindowsImageKind.Unknown;
        }
        finally { stream.Position = origin; }
    }

    /// <summary>Detects a container from a file path. <para>从文件路径检测容器。</para></summary>
    /// <param name="path">The input path. <para>输入路径。</para></param>
    /// <returns>The detected kind. <para>检测得到的容器类型。</para></returns>
    public static WindowsImageKind Detect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        var kind = Detect(stream);
        return kind == WindowsImageKind.Wim && string.Equals(Path.GetExtension(path), ".esd", StringComparison.OrdinalIgnoreCase)
            ? WindowsImageKind.Esd
            : kind;
    }
}
