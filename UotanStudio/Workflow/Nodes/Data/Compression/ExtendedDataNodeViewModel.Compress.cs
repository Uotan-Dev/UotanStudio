using Avalonia;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class ExtendedDataNodeViewModel
{
    /// <summary>
    /// Creates a default compress node that compresses data with a specified algorithm.
    /// <para>创建默认的压缩节点，使用指定算法压缩数据。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateCompressNode()
    {
        var node = new ExtendedDataNodeViewModel("Compress")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Compression.Compress"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Algorithm",
            PortType = NodePortType.Text,
            InitialValue = "gzip",
            Choices =
            [
                .. new[]
                {
                    "gzip", "zlib", "deflate", "brotli", "lz4", "lz4legacy",
                    "lzma", "xz", "bzip2", "zstd", "lzop"
                }.Select(value => new NodePortChoice(value))
            ]
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Compressed", PortType = NodePortType.Data });
        return node;
    }

    /// <summary>
    /// Compresses the input data through the library codec, resolving to <see cref="System.IO.Compression.CompressionLevel.Optimal"/> because no <see cref="CompressionOptions"/> is supplied.
    /// <para>通过库编解码器压缩输入数据；由于未提供 <see cref="CompressionOptions"/>，压缩等级解析为 <see cref="System.IO.Compression.CompressionLevel.Optimal"/>。</para>
    /// </summary>
    /// <param name="context">
    /// The execution context.
    /// <para>执行上下文。</para>
    /// </param>
    private void ExecuteCompress(INodeExecutionContext context)
    {
        var algorithm = (Convert.ToString(ReadInput("Algorithm"), System.Globalization.CultureInfo.InvariantCulture) ?? "gzip").Trim().ToLowerInvariant();
        var format = ResolveCompressionFormat(algorithm);
        var source = ReadInput("Data");

        if (StreamOutputPump.ShouldStream(source))
        {
            var staged = StreamOutputPump.Publish(context, "compress", (target, token) =>
            {
                using var input = NodeDataUtil.OpenRead(source)
                    ?? throw new InvalidDataException("No data was provided for compression.");
                using var pipe = CompressionService.CreateCompressionStream(target, format);
                NodeDataUtil.CopyChunked(input, pipe, token);
            });
            WriteOutput("Compressed", staged);
            context.Log.Write(LogLevel.Info, Title,
                $"Compressed a {NodeDataUtil.TryGetPayloadLength(source)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} byte stream into {staged.Length} bytes ({algorithm}).  已流式压缩。");
            return;
        }

        var data = NodeDataUtil.ToBytes(source);
        if (data == null)
        {
            throw new InvalidDataException("No data was provided for compression.");
        }

        var compressed = CompressWith(data, mode => CompressionService.CreateCompressionStream(mode, format));
        WriteOutput("Compressed", compressed);
        context.Log.Write(LogLevel.Info, Title, $"Compressed {data.Length} -> {compressed.Length} bytes ({algorithm}).  已压缩。");
    }

    /// <summary>
    /// Resolves the compression container for a declared algorithm name.
    /// <para>把声明的算法名解析为压缩容器格式。</para>
    /// </summary>
    /// <param name="algorithm">Lower-case algorithm name declared by the node. <para>节点声明的小写算法名。</para></param>
    /// <returns>The matching container format. <para>匹配的容器格式。</para></returns>
    /// <exception cref="InvalidDataException">The algorithm is unknown or cannot compress. <para>算法未知或不可压缩。</para></exception>
    internal static CompressionFormat ResolveCompressionFormat(string algorithm) => algorithm switch
    {
        "gzip" => CompressionFormat.Gzip,
        "zlib" => CompressionFormat.Zlib,
        "deflate" => CompressionFormat.Deflate,
        "brotli" => CompressionFormat.Brotli,
        "lz4" => CompressionFormat.Lz4,
        "lz4legacy" => CompressionFormat.Lz4Legacy,
        "lzma" => CompressionFormat.Lzma,
        "xz" => CompressionFormat.Xz,
        "bzip2" => CompressionFormat.Bzip2,
        "zstd" => CompressionFormat.Zstd,
        "lzop" => CompressionFormat.Lzop,
        _ => throw new InvalidDataException(
            $"Unsupported compression algorithm '{algorithm}'. Supported: gzip, zlib, deflate, brotli, lz4, lz4legacy, lzma, xz, bzip2, zstd, lzop.  不支持的压缩算法。")
    };

    private static byte[] CompressWith(byte[] data, Func<Stream, Stream> factory)
    {
        using var output = new MemoryStream();
        using (var stream = factory(output))
        {
            stream.Write(data, 0, data.Length);
        }

        return output.ToArray();
    }
}