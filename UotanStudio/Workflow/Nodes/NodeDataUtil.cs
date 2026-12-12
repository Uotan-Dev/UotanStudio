using System.Globalization;
using System.Text;
using UotanStudio.Paths;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Node data utility providing lenient conversion of port values to byte arrays, booleans, integers and floating-point numbers.
/// <para>节点数据辅助工具，提供端口值到字节数组、布尔、整数与浮点数的宽松转换。</para>
/// </summary>
internal static class NodeDataUtil
{
    internal const int MaxInMemoryBytes = 64 * 1024 * 1024;

    /// <summary>
    /// Block size used by every streaming copy, range extraction and staged write in the data-domain nodes.
    /// <para>数据域节点的所有流式复制、区间截取与暂存写入所使用的块大小。</para>
    /// </summary>
    internal const int StreamingBlockBytes = 128 * 1024;

    /// <summary>
    /// Upper bound on the payload one node may stage on disk. It guards the decompression path, where the produced
    /// size cannot be derived from the input size.
    /// <para>单个节点允许写入磁盘的载荷上限。它守护解压路径，因为该路径无法由输入大小推算产出大小。</para>
    /// </summary>
    internal const long MaxStagedBytes = 16L * 1024 * 1024 * 1024;

    /// <summary>Determines whether two port types can be connected: either side being <see cref="NodePortType.Any"/> permits the connection; <see cref="NodePortType.Device"/> only connects to <see cref="NodePortType.Device"/> or <see cref="NodePortType.Any"/>; otherwise the types must match.
    /// <para>判断两个端口类型是否可以连接：任意一方为 <see cref="NodePortType.Any"/> 则允许连接； <see cref="NodePortType.Device"/> 仅能与 <see cref="NodePortType.Device"/> 或 <see cref="NodePortType.Any"/> 连接；其余要求类型相同。</para></summary>
    /// <param name="source">The source (output) port type.<para>源端口（输出）类型。</para></param>
    /// <param name="target">The target (input) port type.<para>目标端口（输入）类型。</para></param>
    /// <returns>Whether the connection is allowed.<para>是否可以连接。</para></returns>
    public static bool CanConnect(NodePortType source, NodePortType target)
    {
        if (source == NodePortType.Any || target == NodePortType.Any) return true;
        if (source == NodePortType.Device) return target == NodePortType.Device;
        if (target == NodePortType.Device) return source == NodePortType.Device;
        if (IsByteCarrier(source) && IsByteCarrier(target)) return true;
        return source == target;
    }

    private static bool IsByteCarrier(NodePortType type) => type is NodePortType.Data or NodePortType.Artifact;

    /// <summary>Converts a port value to a <see cref="DetectedDevice"/>: <see cref="DetectedDevice"/> values are returned as-is; <see cref="DeviceInfo"/> values yield their <see cref="DeviceInfo.Device"/>; anything else yields <c>null</c>.
    /// <para>把端口值转换为 <see cref="DetectedDevice"/>：值为 <see cref="DetectedDevice"/> 时原样返回； 值为 <see cref="DeviceInfo"/> 时返回其 <see cref="DeviceInfo.Device"/>；其余返回 <c>null</c>。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <returns>The device handle; <c>null</c> when not convertible.
    /// <para>设备句柄；无法转换时返回 <c>null</c>。</para></returns>
    public static DetectedDevice? ToDevice(object? value)
    {
        return value switch
        {
            DetectedDevice device => device,
            DeviceInfo info => info.Device,
            _ => null
        };
    }

    /// <summary>
    /// Converts a port value to a byte array for node execution.
    /// <para>把端口值转换为节点执行所需的字节数组。</para>
    /// </summary>
    /// <param name="value">
    /// The port value.
    /// <para>端口值。</para>
    /// </param>
    /// <returns>
    /// The resulting byte array; <c>null</c> when conversion is not possible.
    /// <para>得到的字节数组；<c>null</c> 表示无法转换。</para>
    /// </returns>
    public static byte[]? ToBytes(object? value, CancellationToken cancellationToken = default)
    {
        return value switch
        {
            null => null,
            byte[] bytes when bytes.Length <= MaxInMemoryBytes => bytes,
            byte[] => throw new InvalidDataException("The in-memory node data limit was exceeded. Use a file artifact for large inputs."),
            UotanStudio.Pipeline.Projects.FileArtifact artifact => ReadFileBytes(artifact.Path, cancellationToken),
            UotanStudio.Pipeline.Projects.StreamArtifact artifact => ReadArtifactBytes(artifact, cancellationToken),
            string text when File.Exists(text) => ReadFileBytes(text, cancellationToken),
            string text => EncodeText(text),
            _ => EncodeText(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)
        };
    }

    /// <summary>
    /// Opens a readable stream over a port value, preferring the streaming path so a large payload is never
    /// materialized. Returns <c>null</c> when the value carries no bytes at all.
    /// <para>在端口值上打开可读流，优先走流式路径，使大载荷从不整体物化。值不含任何字节时返回 <c>null</c>。</para>
    /// </summary>
    /// <param name="value">The port value. <para>端口值。</para></param>
    /// <returns>An owned readable stream, or <c>null</c> when the value is absent.
    /// <para>由调用方持有的可读流；值为空时为 <c>null</c>。</para></returns>
    /// <remarks>
    /// A caller that only needs a bounded view should use this overload instead of <see cref="ToBytes"/>: the byte
    /// overload still refuses payloads above <see cref="MaxInMemoryBytes"/>.
    /// <para>只需要有界视图的调用方应使用本重载而不是 <see cref="ToBytes"/>：字节重载仍会拒绝超过 <see cref="MaxInMemoryBytes"/> 的载荷。</para>
    /// </remarks>
    public static Stream? OpenRead(object? value)
    {
        return value switch
        {
            null => null,
            UotanStudio.Pipeline.Projects.StreamArtifact artifact => artifact.OpenRead(),
            UotanStudio.Pipeline.Projects.FileArtifact artifact => new FileStream(artifact.Path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 128 * 1024, FileOptions.SequentialScan),
            byte[] bytes => new MemoryStream(bytes, writable: false),
            ReadOnlyMemory<byte> memory => new MemoryStream(memory.ToArray(), writable: false),
            Stream stream => stream,
            string text when File.Exists(text) => new FileStream(text, FileMode.Open, FileAccess.Read,
                FileShare.Read, 128 * 1024, FileOptions.SequentialScan),
            _ => new MemoryStream(EncodeText(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
                writable: false)
        };
    }

    /// <summary>
    /// Determines whether a port value must travel as a stream instead of a materialized byte array: artifacts and raw
    /// streams always stream, and a plain file path streams once the file exceeds <see cref="MaxInMemoryBytes"/>.
    /// <para>判断端口值是否必须作为流传输而不是物化字节数组：工件与裸流一律流式处理，普通文件路径在文件超过
    /// <see cref="MaxInMemoryBytes"/> 后改走流式。</para>
    /// </summary>
    /// <param name="value">The port value. <para>端口值。</para></param>
    /// <returns><see langword="true"/> when the caller must use <see cref="OpenRead"/> instead of <see cref="ToBytes"/>.
    /// <para>调用方必须改用 <see cref="OpenRead"/> 而不是 <see cref="ToBytes"/> 时为 <see langword="true"/>。</para></returns>
    internal static bool RequiresStreaming(object? value)
    {
        return value switch
        {
            StreamArtifact => true,
            FileArtifact => true,
            Stream => true,
            string text => File.Exists(text) && TryGetPathLength(text) is { } length && length > MaxInMemoryBytes,
            _ => false
        };
    }

    /// <summary>
    /// Reads the payload length of a port value without opening or materializing the payload.
    /// <para>在不打开也不物化载荷的情况下取得端口值的载荷长度。</para>
    /// </summary>
    /// <param name="value">The port value. <para>端口值。</para></param>
    /// <returns>The byte length, or <see langword="null"/> when it cannot be determined without reading.
    /// <para>字节长度；无法在读之前确定时为 <see langword="null"/>。</para></returns>
    internal static long? TryGetPayloadLength(object? value)
    {
        return value switch
        {
            StreamArtifact artifact => artifact.Length,
            FileArtifact artifact => TryGetPathLength(artifact.Path),
            string text when File.Exists(text) => TryGetPathLength(text),
            byte[] bytes => bytes.Length,
            Stream stream when stream.CanSeek => stream.Length - stream.Position,
            _ => null
        };
    }

    private static long? TryGetPathLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies a stream into another one block by block, honoring cancellation on every block and optionally refusing
    /// to exceed a staged size limit.
    /// <para>逐块把一个流复制到另一个流，每块都响应取消，并可在超过暂存大小上限时拒绝继续。</para>
    /// </summary>
    /// <param name="source">The readable stream. <para>可读流。</para></param>
    /// <param name="target">The writable stream. <para>可写流。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    /// <param name="maxBytes">Payload cap for this copy; <c>0</c> keeps it unbounded.
    /// <para>本次复制的载荷上限；<c>0</c> 表示不设上限。</para></param>
    /// <returns>The number of bytes copied. <para>已复制的字节数。</para></returns>
    /// <exception cref="InvalidDataException">The copy exceeded <paramref name="maxBytes"/>.
    /// <para>复制量超过 <paramref name="maxBytes"/>。</para></exception>
    internal static long CopyChunked(Stream source, Stream target, CancellationToken cancellationToken, long maxBytes = 0)
    {
        var buffer = new byte[StreamingBlockBytes];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total = checked(total + read);
            if (maxBytes > 0 && total > maxBytes)
            {
                throw new InvalidDataException(
                    "The streamed node output exceeded the staged size limit. Split the payload before streaming it.");
            }
            target.Write(buffer, 0, read);
        }
        return total;
    }

    /// <summary>
    /// Copies a byte range from a forward-only stream: it discards <paramref name="offset"/> bytes, then copies at
    /// most <paramref name="length"/> bytes, or everything remaining when it is <see langword="null"/>.
    /// <para>从只进流复制字节区间：先丢弃 <paramref name="offset"/> 字节，再最多复制 <paramref name="length"/> 字节；
    /// 为 <see langword="null"/> 时复制剩余全部。</para>
    /// </summary>
    /// <param name="source">The readable stream. <para>可读流。</para></param>
    /// <param name="target">The writable stream. <para>可写流。</para></param>
    /// <param name="offset">Bytes to discard before copying; negative values mean zero.
    /// <para>复制前丢弃的字节数；负值按零处理。</para></param>
    /// <param name="length">Bytes to copy, or <see langword="null"/> for the rest of the stream.
    /// <para>要复制的字节数；为 <see langword="null"/> 时复制流的剩余部分。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    /// <returns>The number of bytes copied. <para>已复制的字节数。</para></returns>
    internal static long CopyRange(Stream source, Stream target, long offset, long? length,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[StreamingBlockBytes];
        var remainingSkip = Math.Max(0, offset);
        while (remainingSkip > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skipped = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remainingSkip));
            if (skipped == 0)
            {
                return 0;
            }
            remainingSkip -= skipped;
        }

        long total = 0;
        var remaining = length;
        while (remaining is null || remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var want = remaining is { } left ? (int)Math.Min(buffer.Length, left) : buffer.Length;
            var read = source.Read(buffer, 0, want);
            if (read == 0)
            {
                break;
            }
            target.Write(buffer, 0, read);
            total += read;
            remaining = remaining is { } rest ? rest - read : null;
        }
        return total;
    }

    /// <summary>
    /// Fills a buffer from a stream, reading only as much as the stream has: a short count therefore means the end of
    /// the payload, never a partial block in the middle.
    /// <para>从流中填满缓冲区，只读到流实际拥有的数据为止：因此较短的计数意味着载荷结束，绝不会是中间出现半块。</para>
    /// </summary>
    /// <param name="source">The readable stream. <para>可读流。</para></param>
    /// <param name="buffer">The buffer to fill. <para>待填满的缓冲区。</para></param>
    /// <param name="cancellationToken">Cancels the fill between reads. <para>在读取之间取消填充。</para></param>
    /// <returns>The number of bytes stored in <paramref name="buffer"/>.
    /// <para>写入 <paramref name="buffer"/> 的字节数。</para></returns>
    internal static int ReadBlock(Stream source, Span<byte> buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }
            total += read;
        }
        return total;
    }

    /// <summary>
    /// Reads a stream into memory, refusing to exceed <see cref="MaxInMemoryBytes"/> and reporting the caller's file
    /// artifact guidance when the payload is larger.
    /// <para>把流读入内存，拒绝超过 <see cref="MaxInMemoryBytes"/>，并在载荷更大时给出调用方的文件工件指引。</para>
    /// </summary>
    /// <param name="source">The readable stream. <para>可读流。</para></param>
    /// <param name="limitMessage">Message raised when the limit is exceeded. <para>超过上限时抛出的消息。</para></param>
    /// <param name="cancellationToken">Cancels the read between blocks. <para>在块之间取消读取。</para></param>
    /// <returns>The payload bytes. <para>载荷字节。</para></returns>
    /// <exception cref="InvalidDataException">The payload exceeded <see cref="MaxInMemoryBytes"/>.
    /// <para>载荷超过 <see cref="MaxInMemoryBytes"/>。</para></exception>
    internal static byte[] CopyToMemory(Stream source, string limitMessage, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[StreamingBlockBytes];
        var total = 0;
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total = checked(total + read);
            if (total > MaxInMemoryBytes)
            {
                throw new InvalidDataException(limitMessage);
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Creates a unique staging path under the host temporary root. The caller owns the file and must delete it.
    /// <para>在主机临时根下创建唯一的暂存路径。文件由调用方拥有，必须由调用方删除。</para>
    /// </summary>
    /// <param name="purpose">Short purpose tag embedded in the file name.
    /// <para>嵌入文件名中的简短用途标签。</para></param>
    /// <returns>The absolute staging path. <para>绝对的暂存路径。</para></returns>
    internal static string CreateStagingPath(string purpose)
    {
        var name = string.IsNullOrWhiteSpace(purpose) ? "node" : purpose;
        return Path.Combine(PathRoots.TempRoot, $"uotan-node-{name}-{Guid.NewGuid():N}.bin");
    }

    /// <summary>
    /// Opens a staging file for writing with the shared streaming buffer settings.
    /// <para>以共享的流式缓冲设置打开暂存文件用于写入。</para>
    /// </summary>
    /// <param name="path">The staging path from <see cref="CreateStagingPath"/>.
    /// <para>由 <see cref="CreateStagingPath"/> 得到的暂存路径。</para></param>
    /// <returns>The writable staging stream. <para>可写的暂存流。</para></returns>
    /// <exception cref="IOException">The staging file could not be created. <para>暂存文件无法创建。</para></exception>
    internal static FileStream CreateStagingWriteStream(string path)
    {
        try
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                StreamingBlockBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException("The staged node output could not be created.", exception);
        }
    }

    /// <summary>
    /// Deletes a staging file, ignoring failures: a failed cleanup must never mask the original node error.
    /// <para>删除暂存文件并忽略失败：清理失败绝不能掩盖原始节点错误。</para>
    /// </summary>
    /// <param name="path">The staging path to delete. <para>要删除的暂存路径。</para></param>
    internal static void DeleteStagingFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Writes a produced payload into a staging file and returns the artifact that owns it. The producer receives the
    /// writable staging stream and must finish writing before returning; the file is deleted when the producer throws.
    /// <para>把产出的载荷写入暂存文件并返回拥有它的工件。产生方拿到可写暂存流并在返回前写完；产生方抛出异常时文件会被删除。</para>
    /// </summary>
    /// <param name="purpose">Short purpose tag embedded in the staging file name.
    /// <para>嵌入暂存文件名中的简短用途标签。</para></param>
    /// <param name="producer">Writes the payload to the staging stream. <para>把载荷写入暂存流。</para></param>
    /// <param name="cancellationToken">Cancels the staging write. <para>取消暂存写入。</para></param>
    /// <returns>The staged artifact; the caller publishes it and hands its lifetime to the execution context.
    /// <para>暂存工件；调用方发布它并把生命周期交给执行上下文。</para></returns>
    internal static StreamArtifact StageOutput(string purpose, Action<Stream, CancellationToken> producer,
        CancellationToken cancellationToken)
    {
        var staging = CreateStagingPath(purpose);
        var target = CreateStagingWriteStream(staging);
        long length;
        try
        {
            producer(target, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            target.Flush(true);
            length = target.Length;
        }
        catch
        {
            target.Dispose();
            DeleteStagingFile(staging);
            throw;
        }

        target.Dispose();
        return new StagedStreamArtifact(staging, length);
    }

    /// <summary>
    /// Releases a staged artifact immediately, ignoring failures: used when a node produced a streamed payload but
    /// could not hand it to the execution context.
    /// <para>立即释放暂存工件并忽略失败：用于节点已产出流式载荷却无法交给执行上下文的情形。</para>
    /// </summary>
    /// <param name="artifact">The artifact to release. <para>要释放的工件。</para></param>
    internal static void DiscardArtifact(StreamArtifact artifact)
    {
        try
        {
            artifact.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }
    }

    private static byte[] ReadArtifactBytes(UotanStudio.Pipeline.Projects.StreamArtifact artifact, CancellationToken cancellationToken)
    {
        if (artifact.Length is { } length && length > MaxInMemoryBytes)
        {
            throw new InvalidDataException("The in-memory node data limit was exceeded. Stream the artifact instead of materializing it.");
        }

        using var stream = artifact.OpenRead();
        using var buffer = new MemoryStream();
        var chunk = new byte[128 * 1024];
        var total = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total = checked(total + read);
            if (total > MaxInMemoryBytes)
            {
                throw new InvalidDataException("The in-memory node data limit was exceeded. Stream the artifact instead of materializing it.");
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    internal static byte[] ReadFileBytes(string path, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.SequentialScan);
        var bytes = AllocateFileBuffer(stream.Length);
        var offset = 0;
        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(bytes.AsSpan(offset));
            if (read == 0)
            {
                throw new EndOfStreamException("The node input file changed while reading.");
            }
            offset += read;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (stream.ReadByte() != -1)
        {
            throw new InvalidDataException("The node input file changed while reading.");
        }
        return bytes;
    }

    internal static async Task<byte[]> ReadFileBytesAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = AllocateFileBuffer(stream.Length);
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("The node input file changed while reading.");
            }
            offset += read;
        }
        var extra = new byte[1];
        if (await stream.ReadAsync(extra, cancellationToken).ConfigureAwait(false) != 0)
        {
            throw new InvalidDataException("The node input file changed while reading.");
        }
        return bytes;
    }

    private static byte[] AllocateFileBuffer(long length)
    {
        if (length > MaxInMemoryBytes)
        {
            throw new InvalidDataException("The in-memory node data limit was exceeded. Use a file artifact for large inputs.");
        }
        return new byte[checked((int)length)];
    }

    private static byte[] EncodeText(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxInMemoryBytes)
        {
            throw new InvalidDataException("The in-memory node data limit was exceeded. Use a file artifact for large inputs.");
        }
        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>
    /// Converts a port value to a display string (byte arrays show their length and a hexadecimal digest).
    /// <para>把端口值转换为展示用的字符串（字节数组显示其长度与十六进制摘要）。</para>
    /// </summary>
    /// <param name="value">
    /// The port value.
    /// <para>端口值。</para>
    /// </param>
    /// <returns>
    /// The display text.
    /// <para>展示文本。</para>
    /// </returns>
    public static string ToDisplay(object? value)
    {
        return value switch
        {
            null => "<empty>",
            byte[] bytes => $"<bytes:{bytes.Length}>",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    /// <summary>Converts a port value to a boolean: booleans are returned as-is; strings <c>true</c>/<c>1</c>/<c>yes</c> are true; non-zero numbers are true.
    /// <para>把端口值转换为布尔：布尔原样；字符串 <c>true</c>/<c>1</c>/<c>yes</c> 视为真；数值非零视为真。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <param name="fallback">The default value when undecidable.<para>无法判定时的默认值。</para></param>
    /// <returns>The converted boolean.<para>转换后的布尔值。</para></returns>
    public static bool ToBool(object? value, bool fallback = false)
    {
        return value switch
        {
            null => fallback,
            bool b => b,
            string s when bool.TryParse(s, out var b) => b,
            string s when decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n != 0,
            byte[] bytes => bytes.Length > 0 && bytes[0] != 0,
            _ when decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n != 0,
            _ => fallback
        };
    }

    /// <summary>Converts a port value to an ordered list: <see cref="IReadOnlyList{T}"/> instances pass through, any other material enumerable is copied, and anything else yields an empty list.
    /// <para>把端口值转换为有序列表：<see cref="IReadOnlyList{T}"/> 实例原样返回，其他可枚举物复制为列表，其余返回空列表。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <returns>The list; empty when the value carries no sequence.<para>列表；值不承载序列时为空。</para></returns>
    public static IReadOnlyList<object?> ToList(object? value)
    {
        return value switch
        {
            null => [],
            IReadOnlyList<object?> list => list,
            string => [],
            System.Collections.IEnumerable enumerable => [.. enumerable.Cast<object?>()],
            _ => []
        };
    }

    /// <summary>Converts a port value to a 32-bit integer, returning <paramref name="fallback"/> on failure.
    /// <para>把端口值转换为 32 位整数，失败时返回 <paramref name="fallback"/>。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <param name="fallback">The default value on conversion failure.<para>转换失败时的默认值。</para></param>
    /// <returns>The converted integer.<para>转换后的整数。</para></returns>
    public static int ToInt(object? value, int fallback = 0)
    {
        return value switch
        {
            null => fallback,
            int i => i,
            long l => (int)l,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) => i,
            byte[] bytes when bytes.Length >= sizeof(int) => BitConverter.ToInt32(bytes, 0),
            _ when int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) => i,
            _ => fallback
        };
    }

    /// <summary>Converts a port value to a double, returning <paramref name="fallback"/> on failure.
    /// <para>把端口值转换为双精度浮点数，失败时返回 <paramref name="fallback"/>。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <param name="fallback">The default value on conversion failure.<para>转换失败时的默认值。</para></param>
    /// <returns>The converted double.<para>转换后的浮点数。</para></returns>
    public static double ToDouble(object? value, double fallback = 0)
    {
        return value switch
        {
            null => fallback,
            double d => d,
            float f => f,
            byte[] bytes when bytes.Length >= sizeof(double) => BitConverter.ToDouble(bytes, 0),
            _ when double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => fallback
        };
    }
}