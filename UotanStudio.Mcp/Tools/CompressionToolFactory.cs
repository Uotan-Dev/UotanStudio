using System.ComponentModel;

using ModelContextProtocol;
using ModelContextProtocol.Server;
using UotanStudio.Compress.Application.Files;
using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Mcp.Tools;

internal static class CompressionToolFactory
{
    internal static McpServerTool CreateListAlgorithms() =>
        McpServerTool.Create(
            (CancellationToken cancellationToken) => ToolGuard.RunAsync(
                static token => Task.FromResult(CompressionToolHandlers.ListAlgorithms()), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "list_compression_algorithms",
                Description = "List every compression algorithm supported by UotanStudio "
                    + "(names, aliases, extensions, compress/decompress and streaming capability).",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateCompressFile(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Input file path inside the sandbox.")] string inputPath,
             [Description("Output file path inside the sandbox.")] string outputPath,
             [Description("Algorithm name, e.g. zstd, brotli, lz4, lz4legacy, lzma, xz, lzop, zopfli, gzip, deflate, zlib.")] string algorithm,
             [Description("Optional compression level; algorithm-specific meaning.")] int? level = null,
             [Description("Optional dictionary size (lzma/xz family).")] uint? dictionarySize = null,
             [Description("Optional Zopfli iteration count; defaults to 15 and is ignored by other algorithms.")] int? zopfliIterations = null,
             IProgress<ProgressNotificationValue>? progress = null,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => CompressionToolHandlers.Compress(sandbox, inputPath, outputPath, algorithm, level,
                    dictionarySize, zopfliIterations, progress, token),
                cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "compress_file",
                Description = "Compress a file with the chosen algorithm. Send a progress token to receive "
                    + "notifications/progress and to let cancellation interrupt the source read; cancelling "
                    + "keeps the previous output file.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateDecompressFile(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Input file path inside the sandbox.")] string inputPath,
             [Description("Output file path inside the sandbox.")] string outputPath,
             [Description("Optional algorithm name; auto-detected from magic bytes when omitted.")] string? algorithm = null,
             [Description("Maximum decompressed output size in bytes (default 64 GiB).")] long maximumOutputBytes = 64L * 1024 * 1024 * 1024,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => CompressionToolHandlers.Decompress(sandbox, inputPath, outputPath, algorithm,
                    maximumOutputBytes, token),
                cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "decompress_file",
                Description = "Decompress a file, auto-detecting the algorithm from magic bytes "
                    + "when not specified explicitly. Cancel the request to abort the copy and keep the "
                    + "destination's prior content.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = false
            });
}

internal static class CompressionToolHandlers
{
    /// <summary>
    /// Reports whether the format has a genuine incremental entry point, which is what a client asking for
    /// "streaming" wants to know; the registry's dispatch flag answers a different, internal question.
    /// <para>报告该格式是否具备真正的增量入口，这才是询问「流式」的客户端想知道的；注册表的分派标志回答的是另一个
    /// 内部问题。</para>
    /// </summary>
    /// <param name="format">Format reported to the client. <para>向客户端报告的格式。</para></param>
    /// <returns><see langword="true"/> when an incremental encoder or decoder can be created for the format; Zopfli
    /// reports <see langword="false"/> because its encoder examines the whole payload before emitting anything, even
    /// though decoding still works incrementally through the gzip reader.
    /// <para>该格式可以创建增量编码器或解码器时为 <see langword="true"/>。</para></returns>
    private static bool SupportsIncrementalEntryPoint(CompressionFormat format) => format switch
    {
        CompressionFormat.None
            or CompressionFormat.Gzip
            or CompressionFormat.Zlib
            or CompressionFormat.Deflate
            or CompressionFormat.Brotli
            or CompressionFormat.Lz4
            or CompressionFormat.Bzip2
            or CompressionFormat.Xz
            or CompressionFormat.Zstd => true,
        _ => false,
    };

    public static ToolResult ListAlgorithms()
    {
        var algorithms = CompressionFormats.All
            .Select(info => new CompressionAlgorithmPayload(
                info.Format.ToString(),
                info.Name,
                info.Aliases,
                info.Extensions,
                info.CanCompress,
                info.CanDecompress,
                SupportsIncrementalEntryPoint(info.Format)))
            .ToList();
        return new ToolResult(true, $"{algorithms.Count} compression algorithm(s) available.", ToolJson.Data(algorithms));
    }

    public static async Task<ToolResult> Compress(
        PathSandbox sandbox, string inputPath, string outputPath, string algorithm, int? level,
        uint? dictionarySize, int? zopfliIterations, IProgress<ProgressNotificationValue>? progress,
        CancellationToken cancellationToken)
        => await Task.Run(() =>
        {
            var resolvedInput = sandbox.Resolve(inputPath, mustExist: true);
            var resolvedOutput = sandbox.ResolveOutput(outputPath);
            if (!CompressionFormats.TryParse(algorithm, out var format))
            {
                return new ToolResult(false, $"Unknown compression algorithm: {algorithm}");
            }

            var options = new CompressionOptions { Level = level, DictionarySize = dictionarySize, ZopfliIterations = zopfliIterations };
            CompressionFile.CompressFile(resolvedInput, resolvedOutput, format, options,
                ToTupleProgress(progress), cancellationToken);
            var outputInfo = new FileInfo(resolvedOutput);
            var inputInfo = new FileInfo(resolvedInput);
            return new ToolResult(true,
                $"Compressed with {CompressionFormats.GetDisplayName(format)}.",
                ToolJson.Data(new CompressionIoPayload(
                    resolvedInput,
                    resolvedOutput,
                    inputInfo.Length,
                    outputInfo.Length)));
        }, cancellationToken).ConfigureAwait(false);

    public static async Task<ToolResult> Decompress(
        PathSandbox sandbox, string inputPath, string outputPath, string? algorithm, long maximumOutputBytes,
        CancellationToken cancellationToken)
        => await Task.Run(() =>
        {
            var resolvedInput = sandbox.Resolve(inputPath, mustExist: true);
            var resolvedOutput = sandbox.ResolveOutput(outputPath);

            CompressionFormat format;
            if (algorithm is null)
            {
                format = CompressionFile.DetectFile(resolvedInput);
                if (format == CompressionFormat.None)
                {
                    return new ToolResult(false,
                        $"Cannot detect a compression format from: {resolvedInput}");
                }
            }
            else if (!CompressionFormats.TryParse(algorithm, out format))
            {
                return new ToolResult(false, $"Unknown compression algorithm: {algorithm}");
            }

            CompressionFile.DecompressFile(resolvedInput, resolvedOutput, format, maximumOutputBytes,
                cancellationToken);
            var outputInfo = new FileInfo(resolvedOutput);
            var inputInfo = new FileInfo(resolvedInput);
            return new ToolResult(true,
                $"Decompressed {CompressionFormats.GetDisplayName(format)}.",
                ToolJson.Data(new CompressionIoPayload(
                    resolvedInput,
                    resolvedOutput,
                    inputInfo.Length,
                    outputInfo.Length)));
        }, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Converts the protocol progress sink into the compression file API's byte-count sink; without a
    /// progress token this returns <see langword="null"/> so the compressor skips reporting overhead.
    /// <para>把协议进度目标转为压缩文件的字节计数接收端；没有进度令牌时返回 <see langword="null"/>，
    /// 底层实现因此不会消耗上报开销。</para>
    /// </summary>
    /// <param name="progress">The MCP-bound progress instance, possibly <see langword="null"/>. <para>MCP 绑定的进度实例，可能为 <see langword="null"/>。</para></param>
    /// <returns>A processed/total byte sink for the compression file API. <para>供压缩文件 API 上报已处理/总字节数的接收端。</para></returns>
    internal static IProgress<(long Processed, long Total)>? ToTupleProgress(IProgress<ProgressNotificationValue>? progress) =>
        progress is null
            ? null
            : new Progress<(long Processed, long Total)>(p => progress.Report(new ProgressNotificationValue
            {
                Progress = p.Processed,
                Total = p.Total > 0 ? p.Total : null,
                Message = $"{p.Processed}/{p.Total} bytes"
            }));
}