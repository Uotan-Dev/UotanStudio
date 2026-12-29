using System.Buffers.Binary;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.Payload;
using UotanStudio.Firmware.Formats.Payload.Proto;

namespace UotanStudio.Firmware.Formats.Diff.Zucchini;

internal static class ZucchiniExecutableTypeScanner
{
    internal const int MaximumDecodedBlobBytes = 256 * 1024 * 1024;

    internal const int MinimumElementBytes = 54;

    private const int SubStreamCount = 7;
    private const int BufferSize = 64 * 1024;

    /// <summary>
    /// Reports whether any operation in the sequence is a Zucchini operation and therefore needs a preflight scan.
    /// <para>报告序列中是否存在 Zucchini 操作，因而需要预扫描。</para>
    /// </summary>
    /// <param name="operations">Operations already classified as sequential by the caller.
    /// <para>调用方已归类为串行的操作。</para></param>
    /// <returns>
    /// <see langword="true"/> when at least one operation is <see cref="InstallOperation.Types.Type.Zucchini"/>.
    /// <para>当至少有一个操作是 <see cref="InstallOperation.Types.Type.Zucchini"/> 时为 <see langword="true"/>。</para>
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="operations"/> is <see langword="null"/>.
    /// <para><paramref name="operations"/> 为 <see langword="null"/>。</para></exception>
    internal static bool HasZucchiniOperation(IEnumerable<InstallOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        foreach (var operation in operations)
        {
            if (operation.Type == InstallOperation.Types.Type.Zucchini)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Scans every Zucchini operation of one partition, rejecting any element that declares a non-NoOp executable type.
    /// <para>扫描某分区的全部 Zucchini 操作，拒绝任何声明了非 NoOp 可执行类型的元素。</para>
    /// </summary>
    /// <param name="payload">Seekable payload stream the blobs are read from; its position is restored before return.
    /// <para>读取数据块所用的可定位载荷流；返回前其位置被还原。</para></param>
    /// <param name="operations">Partition operations to filter; non-Zucchini entries are ignored.
    /// <para>要过滤的分区操作；非 Zucchini 项被忽略。</para></param>
    /// <param name="baseOffset">Absolute byte offset in <paramref name="payload"/> where operation data begins.
    /// <para><paramref name="payload"/> 中操作数据起始的绝对字节偏移。</para></param>
    /// <param name="cancellationToken">Checked before each operation and inside each decode and skip chunk.
    /// <para>在每个操作之前以及每个解码与跳过块内部检查。</para></param>
    /// <exception cref="PayloadUnsupportedOperationException">An operation's blob range overflows the supported address
    /// range or leaves the payload stream.
    /// <para>某操作的数据块范围溢出所支持的地址范围或越出载荷流。</para></exception>
    /// <exception cref="ZucchiniException">A container is not valid strict Brotli, has bad magic or version, is
    /// truncated, exceeds <see cref="MaximumDecodedBlobBytes"/>, declares more elements than its byte budget allows,
    /// or declares an executable type other than NoOp.
    /// <para>某容器不是合法的严格 Brotli、魔数或版本不符、被截断、超过 <see cref="MaximumDecodedBlobBytes"/>、
    /// 声明的元素数量超出其字节预算，或声明了 NoOp 之外的可执行类型。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 已被取消。</para></exception>
    /// <remarks>
    /// A payload stream that cannot seek skips the scan entirely, because the blob range cannot be located; the
    /// patch application rejects non-NoOp elements.
    /// <para>不可定位的载荷流会完全跳过本次扫描，因为无法定位数据块范围；应用补丁时会拒绝
    /// 非 NoOp 元素。</para>
    /// </remarks>
    internal static void ScanOperations(Stream payload, IReadOnlyList<InstallOperation> operations, ulong baseOffset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(operations);
        if (!payload.CanSeek)
        {
            return;
        }

        var restore = payload.Position;
        try
        {
            foreach (var operation in operations)
            {
                if (operation.Type != InstallOperation.Types.Type.Zucchini)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                ScanOperation(payload, operation, baseOffset, cancellationToken);
            }
        }
        finally
        {
            payload.Position = restore;
        }
    }

    /// <summary>
    /// Scans one Zucchini blob: locates it, decodes it, validates its header and walks the element-header table.
    /// <para>扫描单个 Zucchini 数据块：定位、解码、校验其头部并走一遍元素头表。</para>
    /// </summary>
    /// <param name="payload">Seekable payload stream holding the blob. <para>持有该数据块的可定位载荷流。</para></param>
    /// <param name="operation">Zucchini operation naming the blob range through its data offset and length.
    /// <para>通过其数据偏移与长度指明数据块范围的 Zucchini 操作。</para></param>
    /// <param name="baseOffset">Absolute byte offset in <paramref name="payload"/> where operation data begins.
    /// <para><paramref name="payload"/> 中操作数据起始的绝对字节偏移。</para></param>
    /// <param name="cancellationToken">Checked inside each decode and skip chunk. <para>在每个解码与跳过块内部检查。</para></param>
    /// <exception cref="PayloadUnsupportedOperationException">The blob range overflows the supported address range or
    /// leaves the payload stream. <para>数据块范围溢出所支持的地址范围或越出载荷流。</para></exception>
    /// <exception cref="ZucchiniException">The blob is not valid strict Brotli, the container has bad magic or version,
    /// is truncated, exceeds <see cref="MaximumDecodedBlobBytes"/>, declares more elements than its byte budget allows,
    /// or declares an executable type other than NoOp.
    /// <para>数据块不是合法的严格 Brotli、容器魔数或版本不符、被截断、超过 <see cref="MaximumDecodedBlobBytes"/>、
    /// 声明的元素数量超出其字节预算，或声明了 NoOp 之外的可执行类型。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 已被取消。</para></exception>
    internal static void ScanOperation(Stream payload, InstallOperation operation, ulong baseOffset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(operation);
        long start;
        long length;
        try
        {
            start = checked((long)checked(baseOffset + operation.DataOffset));
            length = checked((long)operation.DataLength);
        }
        catch (OverflowException ex)
        {
            throw new PayloadUnsupportedOperationException(
                "Zucchini operation data offset or length exceeds the supported range.",
                operation.Type.ToString(), ex);
        }

        if (start < 0 || length < 0 || start > payload.Length || length > payload.Length - start)
        {
            throw new PayloadUnsupportedOperationException(
                $"Zucchini operation data range [{start}, {start + length}) exceeds payload stream length {payload.Length}.",
                operation.Type.ToString());
        }

        using var window = new BoundedReadStream(payload, start, length, leaveOpen: true);
        using var decoder = new StrictBrotliReadStream(window);
        var reader = new DecodedReader(decoder, MaximumDecodedBlobBytes, cancellationToken);
        try
        {
            ScanContainer(reader);
        }
        catch (InvalidDataException ex)
        {
            throw new ZucchiniFormatException("Zucchini operation blob is not a valid Brotli stream.", ex);
        }
    }

    private static void ScanContainer(DecodedReader reader)
    {
        if (reader.ReadUInt32() != ZucchiniConstants.Magic)
        {
            throw new ZucchiniFormatException("Invalid Zucchini Zucc magic.");
        }

        if ((reader.ReadUInt32() & 0xffff) != ZucchiniConstants.Version)
        {
            throw new ZucchiniFormatException("Unsupported Zucchini major version.");
        }

        reader.Skip(ZucchiniConstants.HeaderByteSize - sizeof(uint) * 2);
        var elements = reader.ReadUInt32();
        if (elements > (uint)(MaximumDecodedBlobBytes / MinimumElementBytes))
        {
            throw new ZucchiniFormatException("Zucchini element count exceeds patch bounds.");
        }

        Span<byte> header = stackalloc byte[ZucchiniConstants.ElementHeaderByteSize];
        for (var index = 0u; index < elements; index++)
        {
            reader.ReadExactly(header);
            var executable = BinaryPrimitives.ReadUInt32LittleEndian(header[16..20]);
            if (executable != (uint)ZucchiniExecutableType.Raw)
            {
                throw new ZucchiniUnsupportedExecutableTypeException(
                    executable, BinaryPrimitives.ReadUInt32LittleEndian(header[8..12]));
            }

            for (var subStream = 0; subStream < SubStreamCount; subStream++)
            {
                reader.Skip(reader.ReadUInt32());
            }

            if (reader.ReadUInt32() != 0)
            {
                throw new ZucchiniFormatException("NoOp elements cannot contain reference pools.");
            }
        }
    }

    private sealed class DecodedReader(Stream input, long budget, CancellationToken cancellationToken)
    {
        private readonly byte[] _buffer = new byte[BufferSize];
        private int _offset;
        private int _end;
        private long _consumed;

        internal void ReadExactly(Span<byte> target)
        {
            while (!target.IsEmpty)
            {
                if (_offset == _end && !Refill())
                {
                    throw new ZucchiniFormatException("Truncated Zucchini data.");
                }

                var count = Math.Min(target.Length, _end - _offset);
                _buffer.AsSpan(_offset, count).CopyTo(target);
                _offset += count;
                _consumed += count;
                target = target[count..];
            }
        }

        internal uint ReadUInt32()
        {
            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            ReadExactly(bytes);
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        }

        internal void Skip(long count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (count > budget - _consumed)
            {
                throw new ZucchiniFormatException("Zucchini container exceeds the supported decoded size.");
            }

            while (count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_offset == _end)
                {
                    if (!Refill())
                    {
                        throw new ZucchiniFormatException("Truncated Zucchini data.");
                    }

                    continue;
                }

                var chunk = (int)Math.Min(count, _end - _offset);
                _offset += chunk;
                _consumed += chunk;
                count -= chunk;
            }
        }

        private bool Refill()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_consumed >= budget)
            {
                throw new ZucchiniFormatException("Zucchini container exceeds the supported decoded size.");
            }

            _offset = 0;
            _end = input.Read(_buffer, 0, (int)Math.Min(_buffer.Length, budget - _consumed));
            return _end > 0;
        }
    }
}