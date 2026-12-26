using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Hash.Simd;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Decodes one frameless LZ4 block stream with a bounded 64 KiB history window, buffering literals and matching
/// output to a caller-owned destination instead of materializing the whole block in memory.
/// <para>以有界的 64 KiB 历史窗口解码单个无帧 LZ4 块流，把字面量与匹配输出缓冲写入调用方持有的目标，
/// 而不把整个块物化在内存中。</para>
/// </summary>
public static class Lz4BlockStreamingDecoder
{
    private const int HistorySize = 65_536;

    /// <summary>
    /// Decodes one frameless LZ4 block of exactly <paramref name="packedLength"/> bytes into
    /// <paramref name="output"/> expecting exactly <paramref name="expectedLength"/> decoded bytes.
    /// <para>把恰好 <paramref name="packedLength"/> 字节的无帧 LZ4 块解码到 <paramref name="output"/>，
    /// 期望恰好产出 <paramref name="expectedLength"/> 个解码字节。</para>
    /// </summary>
    /// <param name="input">Readable source positioned at the block's first byte; left open.
    /// <para>定位在块首字节的可读源流；保持打开。</para></param>
    /// <param name="packedLength">Exact number of compressed bytes the block occupies; must not be negative.
    /// <para>该块占用的压缩字节数，必须为非负。</para></param>
    /// <param name="output">Writable destination receiving the decoded bytes; left open and not flushed.
    /// <para>接收解码字节的可写目标；保持打开且不刷新。</para></param>
    /// <param name="expectedLength">Exact decoded length the block must produce; must not be negative.
    /// <para>块必须产出的精确解码长度；必须为非负。</para></param>
    /// <param name="cancellationToken">Cancels between reads and writes.
    /// <para>在读写之间检查的取消令牌。</para></param>
    /// <returns>A task completing after the block is decoded and validated.
    /// <para>块解码并校验完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is
    /// <see langword="null"/>. <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="packedLength"/> or
    /// <paramref name="expectedLength"/> is negative. <para><paramref name="packedLength"/> 或
    /// <paramref name="expectedLength"/> 为负数。</para></exception>
    /// <exception cref="CompressionException">The block is truncated, contains an invalid match offset or length,
    /// exceeds the declared output length, or does not produce exactly <paramref name="expectedLength"/> bytes.
    /// <para>块被截断、匹配偏移或长度非法、超出声明输出长度，或未恰好产出
    /// <paramref name="expectedLength"/> 字节。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    public static Task DecodeAsync(
        Stream input,
        long packedLength,
        Stream output,
        long expectedLength,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegative(packedLength);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedLength);
        var reader = new BoundedByteReader(input, packedLength);
        var writer = new HistoryWriter(output);
        while (reader.Remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var token = reader.ReadByte(cancellationToken);
            var literalLength = ReadLength(reader, token >> 4, cancellationToken);
            if (literalLength > expectedLength - writer.Written)
            {
                throw new CompressionException(CompressErrorCodes.BlockInvalid, "LZ4 block literal length exceeds the declared output size.");
            }
            writer.CopyLiterals(reader, literalLength, cancellationToken);
            if (reader.Remaining == 0)
            {
                break;
            }

            var offsetLow = reader.ReadByte(cancellationToken);
            var offsetHigh = reader.ReadByte(cancellationToken);
            var offset = offsetLow | offsetHigh << 8;
            if (offset == 0 || offset > writer.Written || offset > HistorySize - 1)
            {
                throw new CompressionException(CompressErrorCodes.BlockInvalid, "LZ4 block match offset is invalid.");
            }
            var matchLength = checked(ReadLength(reader, token & 0x0F, cancellationToken) + 4);
            if (matchLength > expectedLength - writer.Written)
            {
                throw new CompressionException(CompressErrorCodes.BlockInvalid, "LZ4 block match length exceeds the declared output size.");
            }
            writer.CopyMatch(offset, matchLength, cancellationToken);
        }

        writer.Flush(cancellationToken);
        if (reader.Remaining != 0 || writer.Written != expectedLength)
        {
            throw new CompressionException(CompressErrorCodes.BlockInvalid,
                $"LZ4 block decoded {writer.Written} bytes; expected {expectedLength} bytes.");
        }

        return Task.CompletedTask;
    }

    private static long ReadLength(
        BoundedByteReader reader,
        int initial,
        CancellationToken cancellationToken)
    {
        var length = (long)initial;
        if (initial != 15)
        {
            return length;
        }
        byte extension;
        do
        {
            extension = reader.ReadByte(cancellationToken);
            length = checked(length + extension);
        }
        while (extension == byte.MaxValue);
        return length;
    }

    private sealed class BoundedByteReader(Stream input, long remaining)
    {
        private readonly byte[] _buffer = new byte[64 * 1024];
        private int _offset;
        private int _count;
        public long Remaining { get; private set; } = remaining;

        public int Buffered => _count - _offset;

        public ReadOnlySpan<byte> BufferedSpan => _buffer.AsSpan(_offset, _count - _offset);

        public byte ReadByte(CancellationToken cancellationToken)
        {
            if (Remaining == 0)
            {
                throw new CompressionException(CompressErrorCodes.Truncated, "LZ4 block is truncated.");
            }
            if (_offset == _count)
            {
                Fill(cancellationToken);
            }
            Remaining--;
            return _buffer[_offset++];
        }

        public void Fill(CancellationToken cancellationToken)
        {
            if (Remaining == 0)
            {
                throw new CompressionException(CompressErrorCodes.Truncated, "LZ4 block is truncated.");
            }
            _count = input.Read(_buffer, 0, (int)Math.Min(_buffer.Length, Remaining));
            _offset = 0;
            if (_count == 0)
            {
                throw new CompressionException(CompressErrorCodes.Truncated, "LZ4 block is truncated.");
            }
        }

        public void Advance(int count)
        {
            _offset += count;
            Remaining -= count;
        }
    }

    private sealed class HistoryWriter(Stream output)
    {
        private readonly byte[] _history = new byte[HistorySize];
        private readonly byte[] _outputBuffer = new byte[128 * 1024];
        private int _historyPosition;
        private int _bufferCount;
        public long Written { get; private set; }

        public void CopyLiterals(BoundedByteReader reader, long length, CancellationToken cancellationToken)
        {
            while (length > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.Buffered == 0)
                {
                    reader.Fill(cancellationToken);
                }
                var count = (int)Math.Min(length, reader.Buffered);
                Write(reader.BufferedSpan[..count], cancellationToken);
                reader.Advance(count);
                length -= count;
            }
        }

        public void CopyMatch(int offset, long length, CancellationToken cancellationToken)
        {
            while (length > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = (_historyPosition - offset) & (HistorySize - 1);
                var run = Math.Min(Math.Min(HistorySize - source, HistorySize - _historyPosition), offset);
                var count = (int)Math.Min(length, Math.Min(run, _outputBuffer.Length - _bufferCount));
                SimdOps.CopyNonOverlapping(
                    _outputBuffer.AsSpan(_bufferCount, count),
                    _history.AsSpan(source, count));
                SimdOps.CopyNonOverlapping(
                    _history.AsSpan(_historyPosition, count),
                    _outputBuffer.AsSpan(_bufferCount, count));
                _historyPosition = (_historyPosition + count) & (HistorySize - 1);
                _bufferCount += count;
                Written += count;
                length -= count;
                if (_bufferCount == _outputBuffer.Length)
                {
                    Flush(cancellationToken);
                }
            }
        }

        public void Flush(CancellationToken cancellationToken)
        {
            if (_bufferCount > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.Write(_outputBuffer, 0, _bufferCount);
                _bufferCount = 0;
            }
        }

        private void Write(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
        {
            while (!data.IsEmpty)
            {
                var count = Math.Min(data.Length, _outputBuffer.Length - _bufferCount);
                SimdOps.CopyNonOverlapping(_outputBuffer.AsSpan(_bufferCount, count), data[..count]);
                AppendHistory(data[..count]);
                _bufferCount += count;
                Written += count;
                data = data[count..];
                if (_bufferCount == _outputBuffer.Length)
                {
                    Flush(cancellationToken);
                }
            }
        }

        private void AppendHistory(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var count = Math.Min(data.Length, HistorySize - _historyPosition);
                SimdOps.CopyNonOverlapping(_history.AsSpan(_historyPosition, count), data[..count]);
                _historyPosition = (_historyPosition + count) & (HistorySize - 1);
                data = data[count..];
            }
        }
    }
}