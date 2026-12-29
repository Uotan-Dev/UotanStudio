using System.Buffers;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Edl;

public sealed partial class SaharaProtocol
{
    private const int ZeroLengthReadRetryDelayMs = 5;

    private const int PacketBurstBufferBytes = 1024;

    private byte[]? _carryOver = new byte[PacketBurstBufferBytes];

    private int _carryOverBytes;

    private int _carryOverPosition;

    /// <summary>
    /// Reads up to <paramref name="length"/> bytes, returning only the bytes actually received.
    /// <para>读取最多 <paramref name="length"/> 个字节，仅返回实际收到的字节。</para>
    /// </summary>
    /// <param name="length">The maximum number of bytes to read. <para>最多读取的字节数。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The bytes actually read. <para>实际读取的字节。</para></returns>
    private async Task<byte[]> ReadChunkAsync(int length, int timeoutMs, CancellationToken cancellationToken)
    {
        var buffer = new byte[length];
        int n;
        try
        {
            n = await _transport.ReadAsync(buffer, 0, length, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new EdlException(EdlErrorCode.ReadPortTimeout, ex.Message, ex);
        }
        if (n < 0 || n > length)
        {
            throw new SaharaException("The transport returned an invalid receive length.");
        }
        if (n == 0)
        {
            return [];
        }

        if (n == length)
        {
            return buffer;
        }

        var result = new byte[n];
        Array.Copy(buffer, result, n);
        return result;
    }

    /// <summary>
    /// Reads the first packet of a link into one buffer that can hold a whole burst of packets, returning the prefix
    /// this host dispatches, and spending the whole budget a zero-length read would otherwise end.
    /// <para>把链路上的首个数据包读入一个足以容纳一整批数据包的缓冲区，返回本主机分发所需的包头前缀，并耗尽零长度读
    /// 本会提前结束的整段预算。</para>
    /// </summary>
    /// <remarks>
    /// The read handed to the transport is <see cref="PacketBurstBufferBytes"/> wide, not <paramref name="bound"/>:
    /// a bootrom that answers with more bytes than the request describes makes the host controller abort the transfer
    /// as a babble, which the host reports as a transfer overflow and the transport raises as a failed transfer,
    /// so a request sized to the 48-byte HELLO alone kills the flash the moment the target has queued a second copy of
    /// it. Sizing the request for a whole burst keeps that case a normal read. Only the leading packet is returned;
    /// once its header names a known packet length, bytes past that packet are handed back to the transport so the next
    /// read replays them in order, and when the transport cannot replay them they are dropped with a log line.
    /// <para>交给传输的读取宽度是 <see cref="PacketBurstBufferBytes"/> 而不是 <paramref name="bound"/>：bootrom 应答的
    /// 字节多于请求所描述的字节时，主机会以 babble 中止该次传输，主机将其报告为传输溢出，
    /// 传输层再把它抛成传输失败——因此只按 48 字节 HELLO 取宽度的请求，会在目标多排了一份 HELLO 时直接终止烧录。
    /// 按一整批取宽度可以让这种情况仍是一次正常读取。只返回首个数据包；一旦其包头声明了已知包长，该包之后的字节
    /// 会交还传输层供下一次读取按序回放，传输层无法回放时则记录一行日志后丢弃。</para>
    /// </remarks>
    /// <param name="bound">Upper bound for the prefix in bytes.
    /// <para>前缀字节数上限。</para></param>
    /// <param name="timeoutMs">Total budget in milliseconds for the whole read.
    /// <para>整次读取的毫秒总预算。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Between one and <paramref name="bound"/> bytes, in the order the target sent them.
    /// <para>1 到 <paramref name="bound"/> 字节，按目标发送顺序排列。</para></returns>
    /// <exception cref="EdlException">The budget expired before any byte arrived, reported as
    /// <see cref="EdlErrorCode.ReadPortTimeout"/> so the Sahara recovery paths treat it as a silent link.
    /// <para>在任何字节到达之前预算已耗尽，以 <see cref="EdlErrorCode.ReadPortTimeout"/> 上报，使 Sahara 恢复路径
    /// 将其视为静默链路。</para></exception>
    /// <exception cref="SaharaException">The transport reported an invalid receive length.
    /// <para>传输报告了无效的接收长度。</para></exception>
    private async Task<byte[]> ReadPacketPrefixAsync(int bound, int timeoutMs, CancellationToken cancellationToken)
    {
        var buf = ArrayPool<byte>.Shared.Rent(PacketBurstBufferBytes);
        try
        {
            var total = 0;
            var zeroLengthReads = 0;
            var started = Environment.TickCount64;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remainingMs = timeoutMs - (Environment.TickCount64 - started);
                if (remainingMs <= 0)
                {
                    throw new EdlException(EdlErrorCode.ReadPortTimeout,
                        $"The Sahara packet receive deadline expired after {timeoutMs} ms with {total} of {bound} bytes received" +
                        (zeroLengthReads == 0 ? "." : $" and {zeroLengthReads} zero-length read(s)."));
                }

                int n;
                try
                {
                    n = await _transport.ReadAsync(buf, total, PacketBurstBufferBytes - total, (int)remainingMs, cancellationToken);
                }
                catch (TimeoutException ex)
                {
                    throw new EdlException(EdlErrorCode.ReadPortTimeout, ex.Message, ex);
                }
                if (n < 0 || n > PacketBurstBufferBytes - total)
                {
                    throw new SaharaException("The transport returned an invalid receive length.");
                }
                if (n == 0)
                {
                    zeroLengthReads++;
                    Log($"Read returned 0 byte(s) with {remainingMs} ms of budget left " +
                        $"(occurrence {zeroLengthReads}); retrying instead of reporting a timeout.");
                    await Task.Delay(ZeroLengthReadRetryDelayMs, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                total += n;
                if (total < Marshal.SizeOf<SaharaPacketHeader>())
                {
                    continue;
                }

                var header = BytesToStruct<SaharaPacketHeader>(buf);
                var expected = EdlProbeTransport.ExpectedSaharaPacketLength(header.Command);
                var keep = expected != 0 && header.Length == (uint)expected && expected <= bound
                    ? expected
                    : Math.Min(bound, total);
                if (total > keep)
                {
                    var surplus = buf.AsSpan(keep, total - keep);
                    if (_transport is ICommTransportPushBack pushBack)
                    {
                        pushBack.PushBack(surplus);
                        Log($"The target answered with {total} byte(s); keeping the {keep}-byte leading packet and " +
                            $"pushing the {total - keep}-byte surplus back for the next read.");
                    }
                    else
                    {
                        Log($"The target answered with {total} byte(s); keeping the {keep}-byte leading packet and " +
                            $"dropping the {total - keep}-byte queued surplus.");
                    }

                    total = keep;
                }

                return buf.AsSpan(0, total).ToArray();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    /// <summary>
    /// Reads an exact number of bytes from the transport, spending the whole budget a zero-length read would
    /// otherwise end.
    /// <para>从传输中读取精确数量的字节；零长度读只会消耗预算而不再结束读取。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <param name="timeoutMs">Total budget in milliseconds for the whole read. <para>整次读取的毫秒总预算。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The read bytes. <para>读取的字节。</para></returns>
    /// <exception cref="EdlException">The budget expired before <paramref name="length"/> bytes arrived, reported as
    /// <see cref="EdlErrorCode.ReadPortTimeout"/> so the Sahara recovery paths recognise it as a silent link rather
    /// than as a protocol violation they must not retry.
    /// <para>在 <paramref name="length"/> 字节到达之前预算已耗尽，以 <see cref="EdlErrorCode.ReadPortTimeout"/> 上报，
    /// 使 Sahara 恢复路径把它识别为静默链路，而不是它们不得重试的协议违规。</para></exception>
    /// <exception cref="SaharaException">The packet was truncated or the transport reported an invalid length.
    /// <para>数据包被截断，或传输报告了无效长度。</para></exception>
    private async Task<byte[]> ReadExactAsync(int length, int timeoutMs, CancellationToken cancellationToken)
    {
        var result = new byte[length];
        var total = 0;

        if (_carryOverBytes > 0)
        {
            var fromCarry = Math.Min(_carryOverBytes, length);
            Array.Copy(_carryOver!, _carryOverPosition, result, 0, fromCarry);
            _carryOverPosition += fromCarry;
            _carryOverBytes -= fromCarry;
            if (_carryOverBytes == 0)
            {
                _carryOverPosition = 0;
            }

            total = fromCarry;
        }

        var buf = ArrayPool<byte>.Shared.Rent(PacketBurstBufferBytes);
        try
        {
            var zeroLengthReads = 0;
            var started = Environment.TickCount64;
            while (total < length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remainingMs = timeoutMs - (Environment.TickCount64 - started);
                if (remainingMs <= 0)
                {
                    throw new EdlException(EdlErrorCode.ReadPortTimeout,
                        $"The Sahara packet receive deadline expired after {timeoutMs} ms with {total} of {length} bytes received" +
                        (zeroLengthReads == 0 ? "." : $" and {zeroLengthReads} zero-length read(s)."));
                }

                var want = PacketBurstBufferBytes;
                int n;
                try
                {
                    n = await _transport.ReadAsync(buf, 0, want, (int)remainingMs, cancellationToken);
                }
                catch (TimeoutException ex)
                {
                    throw new EdlException(EdlErrorCode.ReadPortTimeout, ex.Message, ex);
                }
                if (n == 0)
                {
                    if (total != 0)
                    {
                        throw new SaharaException("The Sahara packet was truncated.");
                    }

                    zeroLengthReads++;
                    Log($"Read returned 0 byte(s) with {remainingMs} ms of budget left " +
                        $"(occurrence {zeroLengthReads}); retrying instead of reporting a timeout.");
                    continue;
                }
                if (n < 0 || n > want)
                {
                    throw new SaharaException("The transport returned an invalid receive length.");
                }

                var take = Math.Min(n, length - total);
                Array.Copy(buf, 0, result, total, take);
                total += take;
                if (n > take)
                {
                    _carryOver ??= new byte[PacketBurstBufferBytes];
                    Array.Copy(buf, take, _carryOver, 0, n - take);
                    _carryOverBytes = n - take;
                    _carryOverPosition = 0;
                    Log($"Kept {n - take} byte(s) beyond the {length}-byte packet for the next read.");
                }
            }

            return result;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    /// <summary>
    /// Writes data to the transport.
    /// <para>将数据写入传输。</para>
    /// </summary>
    /// <param name="data">The data to write. <para>要写入的数据。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>A task representing the asynchronous operation. <para>表示异步操作的任务。</para></returns>
    private async Task WriteDataAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var buf = ArrayPool<byte>.Shared.Rent(data.Length);
        try
        {
            data.CopyTo(buf);
            long w;
            try
            {
                w = await _transport.WriteAsync(buf, 0, data.Length, _timeoutMs, cancellationToken);
            }
            catch (TimeoutException ex)
            {
                throw new EdlException(EdlErrorCode.WritePortTimeout, ex.Message, ex);
            }
            if (w != data.Length)
            {
                throw new EdlException(EdlErrorCode.WritePortTimeout);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    /// <summary>
    /// Writes a struct to the transport.
    /// <para>将结构体写入传输。</para>
    /// </summary>
    /// <param name="p">The struct to write. <para>要写入的结构体。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>A task representing the asynchronous operation. <para>表示异步操作的任务。</para></returns>
    private async Task WriteStructAsync<T>(T p, CancellationToken ct) where T : struct => await WriteDataAsync(StructToBytes(p), ct);

    /// <summary>
    /// Reads the remaining bytes of a packet after the header.
    /// <para>读取包头之后的剩余字节。</para>
    /// </summary>
    /// <param name="hd">The header bytes. <para>包头字节。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The complete packet bytes. <para>完整的包字节。</para></returns>
    private async Task<byte[]> ReadRemainingPacket<T>(byte[] hd, CancellationToken ct) where T : struct
    {
        var sz = Marshal.SizeOf<T>();
        var header = BytesToStruct<SaharaPacketHeader>(hd);
        if (header.Length != sz)
        {
            throw new SaharaException($"Invalid packet length for {header.Command}: expected {sz}, got {header.Length}.");
        }
        var fd = new byte[sz];
        Array.Copy(hd, fd, Math.Min(hd.Length, sz));
        var rem = sz - hd.Length;
        if (rem > 0)
        {
            var r = await ReadExactAsync(rem, _timeoutMs, ct);
            Array.Copy(r, 0, fd, hd.Length, Math.Min(r.Length, rem));
        }
        return fd;
    }

    /// <summary>
    /// Completes a packet whose already-read header declared its length, so a first packet that carries a
    /// known Sahara command is consumed to its boundary before the dispatch loop reuses it.
    /// <para>补读一个包头已读且已声明长度的数据包，使携带已知 Sahara 命令的首包在分发循环复用它之前被
    /// 消费到包边界。</para>
    /// </summary>
    /// <param name="declaredLength">The length the packet header declared; the caller has already bounded it.
    /// <para>包头声明的长度；调用方已对其设限。</para></param>
    /// <param name="headerBytes">The already-read prefix, which can already span the whole packet.
    /// <para>已读取的前缀；它可能已经覆盖整个数据包。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The complete packet bytes, header included.<para>含包头的完整包字节。</para></returns>
    private async Task<byte[]> ReadRemainingKnownLengthAsync(uint declaredLength, byte[] headerBytes, CancellationToken ct)
    {
        var remaining = (int)declaredLength - headerBytes.Length;
        if (remaining <= 0)
        {
            return headerBytes.Length == declaredLength ? headerBytes : headerBytes[..(int)declaredLength];
        }

        var body = await ReadExactAsync(remaining, _timeoutMs, ct).ConfigureAwait(false);
        var full = new byte[declaredLength];
        headerBytes.CopyTo(full, 0);
        body.CopyTo(full, headerBytes.Length);
        return full;
    }

    /// <summary>
    /// Validates that the actual command and length match expected values.
    /// <para>验证实际命令和长度是否与预期值匹配。</para>
    /// </summary>
    /// <param name="act">The actual command. <para>实际命令。</para></param>
    /// <param name="exp">The expected command. <para>预期命令。</para></param>
    /// <param name="len">The actual length. <para>实际长度。</para></param>
    /// <param name="expLen">The expected length. <para>预期长度。</para></param>
    /// <exception cref="SaharaException">Thrown on mismatch. <para>不匹配时抛出。</para></exception>
    private static void ValidateCommand(SaharaCommand act, SaharaCommand exp, uint len, uint expLen)
    {
        if (act != exp)
        {
            throw new SaharaException($"Expected {exp}, got {act}.");
        }

        if (len != expLen)
        {
            throw new SaharaException($"Invalid packet length: expected {expLen}, got {len}.");
        }
    }

    /// <summary>
    /// Converts a byte array to a struct.
    /// <para>将字节数组转换为结构体。</para>
    /// </summary>
    /// <param name="d">The byte array. <para>字节数组。</para></param>
    /// <returns>The converted struct. <para>转换后的结构体。</para></returns>
    /// <exception cref="SaharaException">Thrown if data is too short. <para>数据太短时抛出。</para></exception>
    private static T BytesToStruct<T>(byte[] d) where T : struct
    {
        return d.Length < Marshal.SizeOf<T>()
            ? throw new SaharaException($"Packet too short for {typeof(T).Name}: {d.Length}.")
            : MemoryMarshal.Read<T>(d);
    }

    /// <summary>
    /// Converts a struct to a byte array.
    /// <para>将结构体转换为字节数组。</para>
    /// </summary>
    /// <param name="s">The struct to convert. <para>要转换的结构体。</para></param>
    /// <returns>The byte array. <para>字节数组。</para></returns>
    private static byte[] StructToBytes<T>(T s) where T : struct
    {
        var size = Marshal.SizeOf<T>();
        var b = new byte[size];
        var h = GCHandle.Alloc(b, GCHandleType.Pinned);
        try { Marshal.StructureToPtr(s, h.AddrOfPinnedObject(), false); } finally { h.Free(); }
        return b;
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaPacketHeader
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaHelloPacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The protocol version. <para>协议版本。</para></summary>
    public uint Version;
    /// <summary>The minimum supported version. <para>最低支持版本。</para></summary>
    public uint MinVersion;
    /// <summary>The maximum command length (Sahara spec field max_cmd_len; NOT a packet size).
    /// <para>最大命令长度（Sahara 规范的 max_cmd_len；不是包长）。</para></summary>
    public uint MaxCommandLength;
    /// <summary>The operating mode. <para>操作模式。</para></summary>
    public SaharaMode Mode;
    /// <summary>Reserved word 0. <para>保留字 0。</para></summary>
    public uint Reserved0;
    /// <summary>Reserved word 1. <para>保留字 1。</para></summary>
    public uint Reserved1;
    /// <summary>Reserved word 2. <para>保留字 2。</para></summary>
    public uint Reserved2;
    /// <summary>Reserved word 3. <para>保留字 3。</para></summary>
    public uint Reserved3;
    /// <summary>Reserved word 4. <para>保留字 4。</para></summary>
    public uint Reserved4;
    /// <summary>Reserved word 5. <para>保留字 5。</para></summary>
    public uint Reserved5;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaHelloResponsePacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The protocol version. <para>协议版本。</para></summary>
    public uint Version;
    /// <summary>The minimum host protocol version (Sahara spec min_version).
    /// <para>主机最低协议版本（Sahara 规范的 min_version）。</para></summary>
    public uint MinVersion;
    /// <summary>The host status word (Sahara spec status; 0 means success).
    /// <para>主机状态字（Sahara 规范的 status；0 表示成功）。</para></summary>
    public uint Status;
    /// <summary>The operating mode. <para>操作模式。</para></summary>
    public SaharaMode Mode;
    /// <summary>Reserved word 0. <para>保留字 0。</para></summary>
    public uint Reserved0;
    /// <summary>Reserved word 1. <para>保留字 1。</para></summary>
    public uint Reserved1;
    /// <summary>Reserved word 2. <para>保留字 2。</para></summary>
    public uint Reserved2;
    /// <summary>Reserved word 3. <para>保留字 3。</para></summary>
    public uint Reserved3;
    /// <summary>Reserved word 4. <para>保留字 4。</para></summary>
    public uint Reserved4;
    /// <summary>Reserved word 5. <para>保留字 5。</para></summary>
    public uint Reserved5;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaReadDataPacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The image identifier. <para>镜像标识。</para></summary>
    public uint ImageId;
    /// <summary>The data offset. <para>数据偏移。</para></summary>
    public uint DataOffset;
    /// <summary>The data length. <para>数据长度。</para></summary>
    public uint DataLength;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaReadData64Packet
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The image identifier (64-bit). <para>镜像标识（64 位）。</para></summary>
    public ulong ImageId;
    /// <summary>The data offset (64-bit). <para>数据偏移（64 位）。</para></summary>
    public ulong DataOffset;
    /// <summary>The data length (64-bit). <para>数据长度（64 位）。</para></summary>
    public ulong DataLength;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaEndOfImagePacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The image identifier. <para>镜像标识。</para></summary>
    public uint ImageId;
    /// <summary>The status code. <para>状态码。</para></summary>
    public uint Status;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaDonePacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaDoneResponsePacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The status code. <para>状态码。</para></summary>
    public uint Status;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaResetPacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaResetResponsePacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaMemoryDebugPacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The memory address of the region table. <para>区域表的内存地址。</para></summary>
    public uint MemoryTableAddress;
    /// <summary>The byte length of the region table. <para>区域表的字节长度。</para></summary>
    public uint MemoryTableLength;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaMemoryDebug64Packet
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The memory address of the region table. <para>区域表的内存地址。</para></summary>
    public ulong MemoryTableAddress;
    /// <summary>The byte length of the region table. <para>区域表的字节长度。</para></summary>
    public ulong MemoryTableLength;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaMemoryReadPacket
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The memory address to read. <para>要读取的内存地址。</para></summary>
    public uint MemoryAddress;
    /// <summary>The number of bytes to read. <para>要读取的字节数。</para></summary>
    public uint MemoryLength;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SaharaMemoryRead64Packet
{
    /// <summary>The command identifier. <para>命令标识。</para></summary>
    public SaharaCommand Command;
    /// <summary>The packet length. <para>包长度。</para></summary>
    public uint Length;
    /// <summary>The memory address to read. <para>要读取的内存地址。</para></summary>
    public ulong MemoryAddress;
    /// <summary>The number of bytes to read. <para>要读取的字节数。</para></summary>
    public ulong MemoryLength;
}