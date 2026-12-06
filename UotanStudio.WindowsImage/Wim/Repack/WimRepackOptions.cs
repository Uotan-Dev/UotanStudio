namespace UotanStudio.WindowsImage.Wim.Repack;

/// <summary>Selects the storage form of a rebuilt WIM container. <para>选择重建 WIM 容器的存储形态。</para></summary>
public enum WimOutputCompression
{
    /// <summary>Writes every resource without compression. <para>以不压缩的方式写入每个资源。</para></summary>
    None = 0,

    /// <summary>Reserved for a future compressed writer; rejected by the current service. <para>为将来的压缩写入保留；当前服务会拒绝该选项。</para></summary>
    Compressed = 1,
}

/// <summary>Bounds and image selection used while capturing and rebuilding WIM resources. <para>捕获与重建 WIM 资源时使用的边界和映像选择。</para></summary>
public sealed record WimRepackOptions
{
    /// <summary>Default maximum number of bytes allowed for one uncompressed resource. <para>单个未压缩资源默认允许的最大字节数。</para></summary>
    public const long DefaultMaxResourceBytes = 1L << 30;

    /// <summary>Default maximum number of resource table entries. <para>资源表条目的默认最大数量。</para></summary>
    public const int DefaultMaxResourceEntries = 1_000_000;

    /// <summary>Gets the requested output storage form; only <see cref="WimOutputCompression.None"/> is implemented. <para>获取请求的输出存储形态；仅实现 <see cref="WimOutputCompression.None"/>。</para></summary>
    public WimOutputCompression OutputCompression { get; init; } = WimOutputCompression.None;

    /// <summary>Gets the zero-based source container whose boot index is carried into the output. <para>获取其启动索引被带入输出的源容器（从零开始）。</para></summary>
    public int BootSourceIndex { get; init; }

    /// <summary>Gets a value indicating whether the temporary output is reopened and verified before replacement. <para>获取替换前是否重新打开并校验临时输出。</para></summary>
    public bool VerifyOutput { get; init; } = true;

    /// <summary>Gets the maximum number of uncompressed bytes allowed for one resource. <para>获取单个资源允许的最大未压缩字节数。</para></summary>
    public long MaxResourceBytes { get; init; } = DefaultMaxResourceBytes;

    /// <summary>Gets the maximum number of resource table entries allowed in the output. <para>获取输出中允许的资源表条目最大数量。</para></summary>
    public int MaxResourceEntries { get; init; } = DefaultMaxResourceEntries;
}

/// <summary>Reports the result of writing a rebuilt WIM container. <para>报告写入重建 WIM 容器的结果。</para></summary>
public sealed record WimRepackResult
{
    /// <summary>Gets the final output path. <para>获取最终输出路径。</para></summary>
    public required string OutputPath { get; init; }

    /// <summary>Gets the number of resources read from all sources before deduplication. <para>获取去重前从所有源读取的资源数量。</para></summary>
    public required int InputResourceCount { get; init; }

    /// <summary>Gets the number of entries written to the output resource table. <para>获取写入输出资源表的条目数量。</para></summary>
    public required int OutputResourceCount { get; init; }

    /// <summary>Gets the number of images recorded in the output manifest. <para>获取输出清单中记录的映像数量。</para></summary>
    public required int ImageCount { get; init; }

    /// <summary>Gets the one-based boot image index, or zero when no source declares a boot image. <para>获取从一开始的启动映像索引；没有源声明启动映像时为零。</para></summary>
    public required int BootIndex { get; init; }

    /// <summary>Gets the final length of the output file in bytes. <para>获取输出文件的最终字节长度。</para></summary>
    public required long OutputLength { get; init; }
}