using System.Security.Cryptography;

using Avalonia;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Extended data processing node view model, providing concat, slice, encrypt, compress, and byte-order conversion capabilities.
/// <para>扩展数据处理节点视图模型，提供拼接、切片、加密、压缩与字节序转换功能。</para>
/// </summary>
public class ExtendedDataNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates an extended data processing node with the specified title.
    /// <para>创建具有指定标题的扩展数据处理节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public ExtendedDataNodeViewModel(string title) : base(title, NodeCategory.Data)
    {
    }

    /// <summary>
    /// Creates a default concat node that joins two data streams.
    /// <para>创建默认的数据拼接节点。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateConcatNode()
    {
        var node = new ExtendedDataNodeViewModel("Concat")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Concat"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data A", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Data B", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Combined", PortType = NodePortType.Data });
        return node;
    }

    /// <summary>
    /// Creates a default slice node that extracts a byte range.
    /// <para>创建默认的数据切片节点，提取字节区间。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateSliceNode()
    {
        var node = new ExtendedDataNodeViewModel("Slice")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Slice"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Offset", PortType = NodePortType.Number });
        node.Input.Add(new NodeConnectorViewModel { Title = "Length", PortType = NodePortType.Number });
        node.Output.Add(new NodeConnectorViewModel { Title = "Slice", PortType = NodePortType.Data });
        return node;
    }

    /// <summary>
    /// Creates a default encrypt node that encrypts data with a specified algorithm.
    /// <para>创建默认的加密节点，使用指定算法加密数据。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateEncryptNode()
    {
        var node = new ExtendedDataNodeViewModel("Encrypt")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Cipher.Encrypt"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Key", PortType = NodePortType.Data, IsRequired = true, IsSensitive = true });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Algorithm",
            PortType = NodePortType.Text,
            InitialValue = "aes",
            Choices = [.. new[] { "aes", "aes-256", "xor" }.Select(value => new NodePortChoice(value))]
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Cipher", PortType = NodePortType.Data });
        return node;
    }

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
    /// Creates a default byte-swap node that converts between byte orders.
    /// <para>创建默认的字节序转换节点。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateByteSwapNode()
    {
        var node = new ExtendedDataNodeViewModel("Byte Swap")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Swap"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Swapped", PortType = NodePortType.Data });
        return node;
    }

    /// <summary>
    /// Dispatches extended data-processing logic by the node type key (TypeKey): Data.Bytes.Concat concatenates, Data.Bytes.Slice extracts
    /// a range, Data.Cipher.Encrypt encrypts, Data.Compression.Compress compresses, and Data.Bytes.Swap converts byte order.
    /// <para>按节点类型键（TypeKey）分发对应的扩展数据处理逻辑：Data.Bytes.Concat 拼接、Data.Bytes.Slice 切片、Data.Cipher.Encrypt 加密、
    /// Data.Compression.Compress 压缩、Data.Bytes.Swap 字节序转换。</para>
    /// </summary>
    /// <param name="context">
    /// The execution context.
    /// <para>执行上下文。</para>
    /// </param>
    /// <returns>
    /// A task representing the asynchronous execution.
    /// <para>表示异步执行的任务。</para>
    /// </returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        switch (TypeKey)
        {
            case "Data.Bytes.Concat":
                ExecuteConcat(context);
                break;
            case "Data.Bytes.Slice":
                ExecuteSlice(context);
                break;
            case "Data.Cipher.Encrypt":
                ExecuteEncrypt(context);
                break;
            case "Data.Compression.Compress":
                ExecuteCompress(context);
                break;
            case "Data.Bytes.Swap":
                ExecuteByteSwap(context);
                break;
            default:
                return base.ExecuteAsync(context);
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private void ExecuteConcat(INodeExecutionContext context)
    {
        var sourceA = ReadInput("Data A");
        var sourceB = ReadInput("Data B");
        if (StreamOutputPump.ShouldStream(sourceA) || StreamOutputPump.ShouldStream(sourceB))
        {
            if (sourceA is null || sourceB is null)
            {
                throw new InvalidOperationException("Missing Data A or Data B input.");
            }

            var streamed = StreamOutputPump.Publish(context, "concat", (target, token) =>
            {
                StreamOutputPump.CopyPayload(sourceA, target, "Missing Data A or Data B input.", token);
                StreamOutputPump.CopyPayload(sourceB, target, "Missing Data A or Data B input.", token);
            });
            WriteOutput("Combined", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Concatenated streamed inputs into {streamed.Length} bytes.  已流式拼接。");
            return;
        }

        var a = NodeDataUtil.ToBytes(sourceA);
        var b = NodeDataUtil.ToBytes(sourceB);
        if (a == null || b == null)
        {
            throw new InvalidOperationException("Missing Data A or Data B input.");
        }
        var combined = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, combined, 0, a.Length);
        Buffer.BlockCopy(b, 0, combined, a.Length, b.Length);
        WriteOutput("Combined", combined);
        context.Log.Write(LogLevel.Info, Title, $"Concatenated {a.Length}+{b.Length} bytes.  已拼接。");
    }

    private void ExecuteSlice(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        if (StreamOutputPump.ShouldStream(source))
        {
            ExecuteSliceStream(context, source);
            return;
        }

        var data = NodeDataUtil.ToBytes(source);
        if (data == null)
        {
            throw new InvalidDataException("No data was provided for slicing.");
        }

        var offset = NodeDataUtil.ToInt(ReadInput("Offset"), 0);
        var lengthInput = ReadInput("Length");
        var length = string.IsNullOrEmpty(Convert.ToString(lengthInput, System.Globalization.CultureInfo.InvariantCulture))
            ? data.Length - offset
            : NodeDataUtil.ToInt(lengthInput, data.Length - offset);

        var start = Math.Clamp(offset, 0, data.Length);
        var end = Math.Clamp(offset + Math.Max(0, length), start, data.Length);
        var slice = data[start..end];
        WriteOutput("Slice", slice);
        context.Log.Write(LogLevel.Info, Title, $"Sliced [{start}..{end}) of {data.Length} bytes.  已切片。");
    }

    /// <summary>
    /// Streams a byte range into a staging artifact: the offset is discarded, the requested length is copied block by
    /// block, and a blank length input means the rest of the payload.
    /// <para>把字节区间流式写入暂存工件：丢弃偏移、逐块复制请求的长度，长度输入为空表示载荷剩余部分。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <param name="source">The port value carrying the payload. <para>承载载荷的端口值。</para></param>
    private void ExecuteSliceStream(INodeExecutionContext context, object? source)
    {
        var offset = Math.Max(0, NodeDataUtil.ToInt(ReadInput("Offset"), 0));
        var lengthInput = ReadInput("Length");
        var length = string.IsNullOrEmpty(Convert.ToString(lengthInput, System.Globalization.CultureInfo.InvariantCulture))
            ? (long?)null
            : Math.Max(0, NodeDataUtil.ToInt(lengthInput, 0));
        var streamed = StreamOutputPump.Publish(context, "slice", (target, token) =>
        {
            using var input = NodeDataUtil.OpenRead(source)
                ?? throw new InvalidDataException("No data was provided for slicing.");
            NodeDataUtil.CopyRange(input, target, offset, length, token);
        });
        WriteOutput("Slice", streamed);
        context.Log.Write(LogLevel.Info, Title,
            $"Sliced a stream from offset {offset} into {streamed.Length} bytes.  已流式切片。");
    }

    private void ExecuteEncrypt(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        var streaming = StreamOutputPump.ShouldStream(source);
        var data = streaming ? null : NodeDataUtil.ToBytes(source);
        if (!streaming && data is not { Length: > 0 })
        {
            throw new InvalidDataException("No data was provided for encryption.");
        }

        var key = NodeDataUtil.ToBytes(ReadInput("Key"));
        if (key is not { Length: > 0 })
        {
            throw new InvalidDataException("A nonempty encryption key is required.");
        }
        var algorithm = (Convert.ToString(ReadInput("Algorithm"), System.Globalization.CultureInfo.InvariantCulture) ?? "aes").Trim().ToLowerInvariant();
        if (algorithm is not ("aes" or "aes-256" or "xor"))
        {
            throw new InvalidDataException($"Unsupported cipher algorithm '{algorithm}'.");
        }

        if (streaming)
        {
            var streamed = StreamOutputPump.Publish(context, "encrypt", (target, token) =>
            {
                using var input = NodeDataUtil.OpenRead(source)
                    ?? throw new InvalidDataException("No data was provided for encryption.");
                if (algorithm == "xor")
                {
                    DataCipherStream.Xor(input, target, key, token);
                }
                else
                {
                    DataCipherStream.AesEncrypt(input, target, key, token);
                }
            });
            WriteOutput("Cipher", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Encrypted a streamed payload into {streamed.Length} bytes with {algorithm}.  已流式加密。");
            return;
        }

        var cipher = algorithm switch
        {
            "aes" or "aes-256" => AesEncrypt(data!, key),
            "xor" => XorCipher(data!, key),
            _ => throw new InvalidDataException($"Unsupported cipher algorithm '{algorithm}'.")
        };
        WriteOutput("Cipher", cipher);
        context.Log.Write(LogLevel.Info, Title, $"Encrypted {data!.Length} bytes with {algorithm}.  已加密。");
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

    private void ExecuteByteSwap(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        if (StreamOutputPump.ShouldStream(source))
        {
            var streamed = StreamOutputPump.Publish(context, "swap", (target, token) =>
            {
                using var input = NodeDataUtil.OpenRead(source)
                    ?? throw new InvalidDataException("No data was provided for byte swapping.");
                SwapGroups(input, target, token);
            });
            WriteOutput("Swapped", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Byte-swapped a streamed payload of {streamed.Length} bytes.  已流式字节序转换。");
            return;
        }

        var data = NodeDataUtil.ToBytes(source);
        if (data == null)
        {
            throw new InvalidDataException("No data was provided for byte swapping.");
        }

        var swapped = new byte[data.Length];
        for (var i = 0; i < data.Length; i += 4)
        {
            var n = Math.Min(4, data.Length - i);
            for (var j = 0; j < n; j++)
            {
                swapped[i + j] = data[i + n - 1 - j];
            }
        }

        WriteOutput("Swapped", swapped);
        context.Log.Write(LogLevel.Info, Title, $"Byte-swapped {data.Length} bytes.  已进行字节序转换。");
    }

    /// <summary>
    /// Reverses byte order inside each four-byte group over a forward-only stream. Every block read is either full or
    /// the final block, so groups never straddle a block boundary and only the last partial group is reversed as a
    /// shorter group, matching the in-memory result.
    /// <para>在只进流上以四字节分组倒序。每次读到的块要么是整块、要么是最后一块，因此分组不会跨块，只有末尾不完整的分组
    /// 按更短的分组倒序，与内存路径结果一致。</para>
    /// </summary>
    /// <param name="source">The readable payload stream. <para>可读载荷流。</para></param>
    /// <param name="target">The writable staging stream. <para>可写暂存流。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    private static void SwapGroups(Stream source, Stream target, CancellationToken cancellationToken)
    {
        var buffer = new byte[NodeDataUtil.StreamingBlockBytes];
        int read;
        while ((read = NodeDataUtil.ReadBlock(source, buffer, cancellationToken)) != 0)
        {
            var full = read - (read % 4);
            for (var i = 0; i < full; i += 4)
            {
                (buffer[i], buffer[i + 3]) = (buffer[i + 3], buffer[i]);
                (buffer[i + 1], buffer[i + 2]) = (buffer[i + 2], buffer[i + 1]);
            }
            for (var j = 0; j < (read - full) / 2; j++)
            {
                (buffer[full + j], buffer[read - 1 - j]) = (buffer[read - 1 - j], buffer[full + j]);
            }
            target.Write(buffer, 0, read);
        }
    }

    private static byte[] AesEncrypt(byte[] data, byte[] keyMaterial)
    {
        using var aes = Aes.Create();
        aes.Key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        aes.IV = RandomNumberGenerator.GetBytes(aes.BlockSize / 8);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var encrypted = encryptor.TransformFinalBlock(data, 0, data.Length);
        return [.. aes.IV, .. encrypted];
    }

    private static byte[] XorCipher(byte[] data, byte[] keyMaterial)
    {
        var key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        var result = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            result[i] = (byte)(data[i] ^ key[i % key.Length]);
        }

        return result;
    }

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