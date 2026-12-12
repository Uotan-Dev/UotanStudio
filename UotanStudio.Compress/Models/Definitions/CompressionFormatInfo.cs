namespace UotanStudio.Compress.Models.Definitions;

/// <summary>
/// Immutable metadata describing one registered compression format.
/// <para>描述一个已注册压缩格式的不可变元数据。</para>
/// </summary>
public sealed class CompressionFormatInfo
{
    internal CompressionFormatInfo(
        CompressionFormat format,
        string name,
        string[] aliases,
        string[] extensions,
        byte[]? magic,
        bool canCompress,
        bool canDecompress,
        bool dispatchesThroughStreamingLoop)
    {
        Format = format;
        Name = name;
        Aliases = aliases;
        Extensions = extensions;
        Magic = magic;
        CanCompress = canCompress;
        CanDecompress = canDecompress;
        DispatchesThroughStreamingLoop = dispatchesThroughStreamingLoop;
    }

    /// <summary>
    /// The enum value this entry describes.
    /// <para>本条目所对应的枚举值。</para>
    /// </summary>
    /// <value>The registered <see cref="CompressionFormat"/>. <para>已注册的 <see cref="CompressionFormat"/>。</para></value>
    public CompressionFormat Format { get; }

    /// <summary>
    /// The canonical lowercase name of the format.
    /// <para>格式规范的小写名称。</para>
    /// </summary>
    /// <value>
    /// Name used for display and as the primary key of case-insensitive name lookup.
    /// <para>用于显示的名称，也是不区分大小写名称查找的主键。</para>
    /// </value>
    public string Name { get; }

    /// <summary>
    /// Alternative names accepted by name parsing.
    /// <para>名称解析时接受的替代名称。</para>
    /// </summary>
    /// <value>
    /// Alias strings matched case-insensitively alongside <see cref="Name"/>.
    /// <para>与 <see cref="Name"/> 一起参与不区分大小写匹配的别名列表。</para>
    /// </value>
    public string[] Aliases { get; }

    /// <summary>
    /// File extensions that map to this format.
    /// <para>可映射到该格式的文件扩展名。</para>
    /// </summary>
    /// <value>
    /// Extensions with leading dots, matched case-insensitively; the first entry is the preferred
    /// extension used when writing output.
    /// <para>含点号前缀的扩展名，匹配时不区分大小写；第一项为写出输出时首选的扩展名。</para>
    /// </value>
    public string[] Extensions { get; }

    /// <summary>
    /// Leading bytes that identify the format in raw data.
    /// <para>在原始数据中标识该格式的前导字节。</para>
    /// </summary>
    /// <value>
    /// The magic byte sequence, or <see langword="null"/> when the format has no detectable magic.
    /// <para>魔数字节序列；格式没有可用于检测的魔数时为 <see langword="null"/>。</para>
    /// </value>
    public byte[]? Magic { get; }

    /// <summary>
    /// Whether the compression services can produce this format.
    /// <para>压缩服务能否生成该格式。</para>
    /// </summary>
    /// <value><see langword="true"/> when compression is supported. <para>支持压缩时返回 <see langword="true"/>。</para></value>
    public bool CanCompress { get; }

    /// <summary>
    /// Whether the compression services can decode this format.
    /// <para>压缩服务能否解压该格式。</para>
    /// </summary>
    /// <value><see langword="true"/> when decompression is supported. <para>支持解压时返回 <see langword="true"/>。</para></value>
    public bool CanDecompress { get; }

    /// <summary>
    /// Whether <see cref="M:UotanStudio.Compress.CompressionService.Compress(System.IO.Stream,System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat,UotanStudio.Compress.Models.Definitions.CompressionOptions)"/>
    /// and <see cref="M:UotanStudio.Compress.CompressionService.Decompress(System.IO.Stream,System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat)"/>
    /// reach the codec through the lazy-streaming dispatch loop.
    /// <para>压缩与解压的流入口是否经惰性流式分派循环抵达该编解码器。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> for gzip, zlib, DEFLATE, Brotli, LZ4 and bzip2, whose stream entry points hand the work to
    /// the codec's own copy loop; <see langword="false"/> for formats the service dispatches by name instead - LZMA,
    /// XZ, Zstandard, LZ4 legacy, lzop and zopfli.
    /// <para>gzip、zlib、DEFLATE、Brotli、LZ4 与 bzip2 为 <see langword="true"/>，它们的流入口把工作交给编解码器自己的拷贝
    /// 循环；服务按名称分派的格式为 <see langword="false"/>，即 LZMA、XZ、Zstandard、LZ4 传统格式、lzop 与 zopfli。</para>
    /// </value>
    /// <remarks>
    /// This is an internal routing flag, not a capability claim. A <see langword="false"/> value does not mean the format
    /// cannot stream: every one of them has an incremental entry point in
    /// <see cref="M:UotanStudio.Compress.CompressionService.CreateCompressionStream(System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat,UotanStudio.Compress.Models.Definitions.CompressionOptions)"/>
    /// or <see cref="M:UotanStudio.Compress.CompressionService.CreateDecompressionStream(System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat)"/>,
    /// and Zstandard in particular streams through its own leaf and still exposes optional parallel chunking, so routing
    /// it here would silently drop that behaviour. Use the creation entry points to find out what can stream.
    /// <para>这是内部分派标志，不是能力声明。<see langword="false"/> 不表示该格式不能流式处理：它们每一个都在
    /// <see cref="M:UotanStudio.Compress.CompressionService.CreateCompressionStream(System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat,UotanStudio.Compress.Models.Definitions.CompressionOptions)"/>
    /// 或 <see cref="M:UotanStudio.Compress.CompressionService.CreateDecompressionStream(System.IO.Stream,UotanStudio.Compress.Models.Definitions.CompressionFormat)"/> 中
    /// 有增量入口，其中 Zstandard 更是在自己的叶子里流式处理并仍提供可选的并行分块，把它分派到这里会静默丢掉该行为。
    /// 要判断哪些格式能流式处理，请使用创建入口。</para>
    /// </remarks>
    public bool DispatchesThroughStreamingLoop { get; }

    /// <summary>
    /// Whether a magic byte sequence is registered for the format.
    /// <para>该格式是否注册了魔数字节序列。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="Magic"/> is non-null and non-empty.
    /// <para><see cref="Magic"/> 非空且长度大于零时为 <see langword="true"/>。</para></value>
    public bool HasMagic => Magic is { Length: > 0 };
}