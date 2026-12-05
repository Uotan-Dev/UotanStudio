namespace UotanStudio.WindowsImage;

/// <summary>Identifies a supported Windows image container. <para>标识受支持的 Windows 映像容器。</para></summary>
public enum WindowsImageKind
{
    /// <summary>An unknown or unsupported container. <para>未知或不支持的容器。</para></summary>
    Unknown,
    /// <summary>An ISO 9660 or UDF optical image. <para>ISO 9660 或 UDF 光盘映像。</para></summary>
    Iso,
    /// <summary>A Windows Imaging Format container. <para>Windows Imaging Format 容器。</para></summary>
    Wim,
    /// <summary>An Electronic Software Download container. <para>Electronic Software Download 容器。</para></summary>
    Esd,
}
