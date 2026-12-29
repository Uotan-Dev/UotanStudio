using System.Globalization;
using UotanStudio.Comm.Protocols.Fastboot;

namespace UotanStudio.Comm.Protocols.SpacemiT;

/// <summary>
/// Reads partition content back from a SpacemiT U-Boot fastboot gadget with the device's
/// <c>oem read:&lt;partition&gt; [offset]</c> + <c>upload</c> protocol: each round stages at most
/// <c>min(partition remaining, CONFIG_FASTBOOT_BUF_SIZE)</c> bytes and answers OKAY with the staged
/// byte count as a hexadecimal string (with or without a <c>0x</c> prefix), after which the host
/// pulls the payload with a plain <c>upload</c> exchange.
/// <para>用设备端 <c>oem read:&lt;分区&gt; [offset]</c> + <c>upload</c> 协议从 SpacemiT U-Boot
/// fastboot gadget 回读分区内容：每轮设备暂存至多
/// <c>min(分区剩余, CONFIG_FASTBOOT_BUF_SIZE)</c> 字节，并以十六进制字符串（带或不带 <c>0x</c>
/// 前缀）的暂存字节数应答 OKAY，随后宿主以普通 <c>upload</c> 交换取回负载。</para>
/// </summary>
/// <remarks>
/// Before the first round the partition is probed through <c>getvar partition-size</c>: the gadget
/// answers a partition name missing from its GPT by falling back to the whole storage instead of
/// failing, so a partition the device does not report is refused and an open-ended read is bounded
/// at the device-reported size.
/// <para>首轮之前经 <c>getvar partition-size</c> 探测分区：gadget 对其 GPT 中不存在的分区名的应答是
/// 回退读整盘而不是报错，因此设备未上报的分区会被拒绝，未限定的回读也会按设备上报的大小限定。</para>
/// K1 parses the byte offset into a 32-bit unsigned integer. A read may cover at most the first
/// 4 GiB, and every upload must match the staged length before the offset advances.
/// <para>K1 用 32 位无符号整数保存字节偏移。读取范围最多覆盖前 4 GiB，且每轮上传长度必须与
/// 暂存长度一致才能推进偏移。</para>
/// </remarks>
public static class SpacemiTPartitionReader
{
    private const int MaxPartitionNameLength = 64;

    private const int MaxReadRounds = 4096;
    private const long MaxReadBytes = (long)uint.MaxValue + 1;
    private const long MaxStagedBytesPerRound = 256L * 1024 * 1024;

    /// <summary>
    /// Reads the requested prefix or the whole partition if shorter, failing on premature end of data.
    /// <para>读取请求的前缀，若分区更短则读取整个分区；数据提前结束时报错。</para>
    /// </summary>
    /// <param name="session">Connected fastboot session for the U-Boot gadget. <para>连接 U-Boot gadget 的 fastboot 会话。</para></param>
    /// <param name="partition">Partition name; must be non-empty, at most 64 characters and free of whitespace or control characters. <para>分区名；不得为空、不超过 64 字符，且不含空白或控制字符。</para></param>
    /// <param name="output">Stream receiving the raw partition bytes at its current position; the caller retains ownership. <para>在当前位置接收分区原始字节的流；所有权由调用方保留。</para></param>
    /// <param name="maximumBytes">Non-negative byte limit, or <see langword="null"/> for the entire partition. The effective length must not exceed 4 GiB.
    /// <para>非负字节上限；<see langword="null"/> 表示整个分区。实际请求长度不得超过 4 GiB。</para></param>
    /// <param name="progress">Receives the cumulative byte count written to the output; may be <see langword="null"/>.
    /// <para>接收累计写入输出流的字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels between rounds, during the <c>oem read</c> and <c>upload</c> response waits and during payload transfer. <para>在轮次之间、<c>oem read</c> 与 <c>upload</c> 的应答等待期间以及负载传输期间取消。</para></param>
    /// <returns>The cumulative bytes written to <paramref name="output"/>, never above <paramref name="maximumBytes"/>. <para>写入 <paramref name="output"/> 的累计字节数，绝不超过 <paramref name="maximumBytes"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="partition"/> is empty, longer than 64 characters, or contains whitespace or control characters. <para><paramref name="partition"/> 为空、超过 64 字符，或含空白或控制字符。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumBytes"/> is negative. <para><paramref name="maximumBytes"/> 为负。</para></exception>
    /// <exception cref="FastbootException">The partition is unknown, the request exceeds K1 addressing or round limits, a command failed, or a length is inconsistent.
    /// <para>分区未知、请求超过 K1 寻址或轮数上限、命令失败或长度不一致。</para></exception>
    /// <exception cref="EndOfStreamException">The device stopped sending before the announced payload size. <para>设备在声明的负载大小传完前停止发送。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled. <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    public static long Read(
        FastbootSession session,
        string partition,
        Stream output,
        long? maximumBytes,
        IProgress<long>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ValidatePartitionName(partition);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes.GetValueOrDefault(), nameof(maximumBytes));

        var probe = session.ExecuteCommand(
            FastbootConstants.CommandGetVar + FastbootConstants.VarPartitionSizePrefix + partition,
            cancellationToken);
        var deviceSize = probe.State == FastbootResponseState.Success
            ? FastbootSession.ParseDeviceSize(probe.Info)
            : 0;
        if (deviceSize <= 0)
        {
            var reason = probe.State switch
            {
                FastbootResponseState.Fail => probe.Info,
                FastbootResponseState.Timeout => "response timeout",
                _ => $"unexpected answer {probe.State}",
            };
            throw new FastbootException(FastbootResponseState.Fail,
                $"oem read {partition} was refused: the device did not report the partition ({reason}); " +
                "the gadget serves unknown partition names by reading the whole storage instead of failing, " +
                "so the read-back is not attempted");
        }

        var length = Math.Min(maximumBytes ?? deviceSize, deviceSize);
        if (length > MaxReadBytes)
        {
            throw new FastbootException(FastbootResponseState.Fail,
                $"oem read {partition} cannot address {length} bytes with K1 32-bit offsets; request at most {MaxReadBytes} bytes.");
        }

        var offset = 0L;
        var rounds = 0;
        while (offset < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++rounds > MaxReadRounds)
            {
                throw new FastbootException(FastbootResponseState.Fail,
                    $"oem read {partition} exceeded {MaxReadRounds} rounds at offset 0x{offset:x}.");
            }

            var command = offset == 0
                ? $"oem read:{partition}"
                : $"oem read:{partition} 0x{offset:x}";
            var response = session.ExecuteCommand(command, cancellationToken);
            if (response.State != FastbootResponseState.Success)
            {
                throw new FastbootException(response.State,
                    $"oem read {partition} failed at offset 0x{offset:x}: {response.Text}");
            }

            var stagedBytes = ParseStagedSize(response.Info);
            if (stagedBytes <= 0 || stagedBytes > MaxStagedBytesPerRound || stagedBytes > deviceSize - offset)
            {
                throw new FastbootException(FastbootResponseState.Fail,
                    $"oem read {partition} returned invalid staged size '{response.Info}' at offset 0x{offset:x} of {deviceSize} bytes.");
            }

            using var limited = new PrefixWriteStream(output, length - offset, offset, progress);
            session.UploadExact(FastbootConstants.CommandUpload, limited, stagedBytes, null, cancellationToken).ThrowIfFailed();
            offset += limited.Written;
        }

        return offset;
    }

    /// <summary>Rejects partition names that could corrupt or redirect the <c>oem read</c> command line before anything is sent to the device. <para>在向设备发送任何内容之前拒绝可能破坏或劫持 <c>oem read</c> 命令行的分区名。</para></summary>
    private static void ValidatePartitionName(string partition)
    {
        if (partition.Length == 0)
        {
            throw new ArgumentException("Partition name must not be empty.", nameof(partition));
        }

        if (partition.Length > MaxPartitionNameLength)
        {
            throw new ArgumentException(
                $"Partition name '{partition}' exceeds the {MaxPartitionNameLength}-character limit.", nameof(partition));
        }

        foreach (var c in partition)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                throw new ArgumentException(
                    $"Partition name '{partition}' contains whitespace or control characters.", nameof(partition));
            }
        }
    }

    /// <summary>Parses the staged byte count the device reports in the OKAY text: optional surrounding whitespace and an optional <c>0x</c> prefix, hexadecimal digits (some devices pad the field, others do not). <para>解析设备在 OKAY 文本中报告的暂存字节数：可选的首尾空白与可选 <c>0x</c> 前缀，其后为十六进制数字（部分设备补齐字段宽度，部分不补）。</para></summary>
    private static long ParseStagedSize(string text)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }

        return trimmed.Length > 0 &&
            long.TryParse(trimmed, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size)
            ? size
            : 0;
    }

    private sealed class PrefixWriteStream(Stream output, long limit, long baseOffset, IProgress<long>? progress) : Stream
    {
        private long _written;

        public long Written => _written;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _written;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            var remaining = limit - _written;
            if (remaining <= 0 || count <= 0)
            {
                return;
            }

            var take = (int)Math.Min(count, remaining);
            output.Write(buffer, offset, take);
            _written += take;
            progress?.Report(baseOffset + _written);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer.ToArray(), 0, buffer.Length);
            return ValueTask.CompletedTask;
        }
    }
}