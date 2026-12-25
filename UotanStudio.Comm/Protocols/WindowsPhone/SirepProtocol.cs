using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// One decoded Windows Phone 8.1 Sirep frame: the request or response kind, the four-character operation,
/// the transaction id and the payload that follows the 20-byte header.
/// <para>一条解码后的 Windows Phone 8.1 Sirep 帧：请求或应答种类、四字符操作、事务 ID，以及 20 字节头之后的负载。</para>
/// </summary>
/// <param name="Kind">"Rqst" or "Rspn". <para>"Rqst" 或 "Rspn"。</para></param>
/// <param name="Operation">The four-character operation, for example "Eci0". <para>四字符操作，例如 "Eci0"。</para></param>
/// <param name="TransactionId">The transaction id echoed by the reply. <para>应答回显的事务 ID。</para></param>
/// <param name="Payload">The bytes after the 20-byte header. <para>20 字节头之后的字节。</para></param>
internal readonly record struct SirepPacket(string Kind, string Operation, uint TransactionId, byte[] Payload);

/// <summary>
/// The attributes and size returned by a Sirep <c>Gfi0</c> file-information reply.
/// <para>Sirep <c>Gfi0</c> 文件信息应答返回的属性与大小。</para>
/// </summary>
/// <param name="Attributes">File attributes at payload offset 4. <para>负载偏移 4 的文件属性。</para></param>
/// <param name="Size">File size at payload offset 36. <para>负载偏移 36 的文件大小。</para></param>
internal readonly record struct SirepFileInfo(uint Attributes, uint Size);

/// <summary>
/// The role a Sirep <c>Gfl0</c> reply plays in the streamed file download.
/// <para>Sirep <c>Gfl0</c> 应答在流式文件下载中承担的角色。</para>
/// </summary>
internal enum SirepFileChunkKind
{
    /// <summary>A <c>Dton</c> reply: data follows the four-byte marker. <para><c>Dton</c> 应答：四字节标记之后是数据。</para></summary>
    Data,

    /// <summary>A <c>Last</c> reply: a status at offset 4 is followed by the final data at offset 8. <para><c>Last</c> 应答：偏移 4 的状态之后是偏移 8 的最终数据。</para></summary>
    Last,

    /// <summary>A status-only reply: a successful HRESULT at offset 0 ends the file with no further data. <para>仅状态应答：偏移 0 的成功 HRESULT 结束文件，不再有数据。</para></summary>
    Complete,
}

/// <summary>
/// One parsed <c>Gfl0</c> reply: its role and the data bytes it contributes.
/// <para>一条解析后的 <c>Gfl0</c> 应答：其角色与贡献的数据字节。</para>
/// </summary>
/// <param name="Kind">The reply role. <para>应答角色。</para></param>
/// <param name="Data">The data carried by the reply, empty for <see cref="SirepFileChunkKind.Complete"/>. <para>应答携带的数据；<see cref="SirepFileChunkKind.Complete"/> 时为空。</para></param>
internal readonly record struct SirepFileChunk(SirepFileChunkKind Kind, byte[] Data);

/// <summary>
/// Thrown when a Sirep operation reports a negative little-endian HRESULT, or when a Sirep frame cannot be decoded.
/// <para>当 Sirep 操作报告负的小端 HRESULT，或 Sirep 帧无法解码时抛出。</para>
/// </summary>
internal sealed class SirepException : IOException
{
    /// <summary>
    /// Initializes the exception with the failed operation and its negative HRESULT.
    /// <para>使用失败的操作与其负 HRESULT 初始化异常。</para>
    /// </summary>
    /// <param name="operation">The four-character operation, for example "Gfi0". <para>四字符操作，例如 "Gfi0"。</para></param>
    /// <param name="hResult">The negative HRESULT returned by the phone. <para>手机返回的负 HRESULT。</para></param>
    public SirepException(string operation, int hResult)
        : base($"Sirep {operation} failed with HRESULT 0x{unchecked((uint)hResult):X8}.")
    {
        Operation = operation;
        HResult = hResult;
    }

    /// <summary>Gets the four-character operation that failed. <para>获取失败的四个字符操作。</para></summary>
    public string Operation { get; }
}

/// <summary>
/// Builds and parses the Windows Phone 8.1 Sirep wire format: <c>Srp0</c>, a little-endian total length,
/// <c>Rqst</c> or <c>Rspn</c>, a four-character operation, a little-endian transaction id and the payload, with
/// a default single-packet limit of 4096 bytes. The operation bodies are exposed separately so callers and tests
/// can compose frames without a transport, while <see cref="SirepClient"/> drives a duplex <see cref="Stream"/>.
/// <para>构造并解析 Windows Phone 8.1 Sirep 线格式：<c>Srp0</c>、小端总长度、<c>Rqst</c> 或 <c>Rspn</c>、四字符操作、
/// 小端事务 ID 与负载，默认单包上限 4096 字节。各操作载荷单独公开，使调用方与测试无需传输层即可组帧；
/// <see cref="SirepClient"/> 则在双工 <see cref="Stream"/> 上驱动请求。</para>
/// </summary>
internal static class SirepProtocol
{
    /// <summary>Size in bytes of the fixed Sirep frame header. <para>Sirep 固定帧头字节数。</para></summary>
    public const int HeaderLength = 20;

    /// <summary>Default maximum size of one Sirep packet including the header. <para>单个 Sirep 包（含头）的默认最大字节数。</para></summary>
    public const int MaxPacketLength = 0x1000;

    /// <summary>Maximum payload bytes one packet can carry. <para>单个包可承载的最大负载字节数。</para></summary>
    public const int MaxBodyLength = MaxPacketLength - HeaderLength;

    /// <summary>
    /// Bytes the first <c>Pfl0</c> packet budgets for the UTF-16LE path plus data: the 0x1000-byte packet limit
    /// minus the 20-byte Sirep header and the 8-byte <c>Frst</c> marker and overwrite flag.
    /// <para>第一条 <c>Pfl0</c> 包为 UTF-16LE 路径加数据预留的字节数：0x1000 字节包上限减去 20 字节 Sirep 头及
    /// 8 字节 <c>Frst</c> 标记与覆盖标志。</para>
    /// </summary>
    public const int FirstPutPathAndDataBudget = 0xFE4;

    /// <summary>
    /// Data bytes each following <c>Pfl0</c> <c>Mddl</c> or <c>Last</c> packet carries: the 0x1000-byte packet
    /// limit minus the 20-byte Sirep header and the 4-byte chunk marker.
    /// <para>后续 <c>Pfl0</c> <c>Mddl</c> 或 <c>Last</c> 包携带的数据字节数：0x1000 字节包上限减去 20 字节
    /// Sirep 头与 4 字节分块标记。</para>
    /// </summary>
    public const int PutDataChunkSize = 0xFE8;

    /// <summary>Request frame kind. <para>请求帧种类。</para></summary>
    public const string RequestKind = "Rqst";

    /// <summary>Response frame kind. <para>应答帧种类。</para></summary>
    public const string ResponseKind = "Rspn";

    /// <summary>Operation that exchanges the client identifier. <para>交换客户端标识的操作。</para></summary>
    public const string EciOperation = "Eci0";

    /// <summary>Operation that queries file attributes and size. <para>查询文件属性与大小的操作。</para></summary>
    public const string GfiOperation = "Gfi0";

    /// <summary>Operation that downloads a file in chunks. <para>分块下载文件的操作。</para></summary>
    public const string GflOperation = "Gfl0";

    /// <summary>Operation that uploads a file in chunks. <para>分块上传文件的操作。</para></summary>
    public const string PflOperation = "Pfl0";

    /// <summary>Operation that launches a process. <para>启动进程的操作。</para></summary>
    public const string SprOperation = "Spr0";

    /// <summary>Default launch flags: 0x10, the value the reference client sends. <para>默认启动标志：0x10，参考客户端发送的值。</para></summary>
    public const uint LaunchFlags = 0x10;

    /// <summary>Default client identifier sent with <c>Eci0</c>. <para>随 <c>Eci0</c> 发送的默认客户端标识。</para></summary>
    public const string DefaultClientId = "wpdeploy";

    /// <summary>Default per-request timeout used by <see cref="SirepClient"/>. <para><see cref="SirepClient"/> 使用的默认单请求超时。</para></summary>
    public const int DefaultTimeoutMs = 30000;

    /// <summary>Size in bytes the reference documents for the <c>Eci0</c> reply payload. <para>参考文档记载的 <c>Eci0</c> 应答负载字节数。</para></summary>
    public const int EciReplyLength = 32;

    /// <summary>
    /// Encodes a string the way Sirep paths and identifiers travel: UTF-16LE with a terminating NUL.
    /// <para>按 Sirep 路径与标识的传输方式编码字符串：UTF-16LE 并带结尾 NUL。</para>
    /// </summary>
    /// <param name="value">The string to encode. <para>要编码的字符串。</para></param>
    /// <returns>UTF-16LE bytes ending in two zero bytes. <para>以两个零字节结尾的 UTF-16LE 字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>. <para><paramref name="value"/> 为 <see langword="null"/>。</para></exception>
    public static byte[] EncodeWideString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Encoding.Unicode.GetBytes(value + "\0");
    }

    /// <summary>
    /// Builds one complete Sirep frame. The total length includes the 20-byte header.
    /// <para>构造一条完整的 Sirep 帧。总长度包含 20 字节头。</para>
    /// </summary>
    /// <param name="kind"><see cref="RequestKind"/> or <see cref="ResponseKind"/>. <para><see cref="RequestKind"/> 或 <see cref="ResponseKind"/>。</para></param>
    /// <param name="operation">Exactly four ASCII characters. <para>恰好四个 ASCII 字符。</para></param>
    /// <param name="transactionId">The transaction id. <para>事务 ID。</para></param>
    /// <param name="body">The payload after the header. <para>头之后的负载。</para></param>
    /// <returns>The encoded frame. <para>编码后的帧。</para></returns>
    /// <exception cref="ArgumentException">The kind or operation is invalid, or the frame would exceed <see cref="MaxPacketLength"/>. <para>种类或操作非法，或帧长将超过 <see cref="MaxPacketLength"/>。</para></exception>
    public static byte[] BuildPacket(string kind, string operation, uint transactionId, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(operation);
        if (!string.Equals(kind, RequestKind, StringComparison.Ordinal) && !string.Equals(kind, ResponseKind, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A Sirep frame kind is \"{RequestKind}\" or \"{ResponseKind}\"; got \"{kind}\".", nameof(kind));
        }

        if (!IsFourAsciiCharacters(operation))
        {
            throw new ArgumentException("A Sirep operation is exactly four ASCII characters, for example \"Eci0\".", nameof(operation));
        }

        if (body.Length > MaxBodyLength)
        {
            throw new ArgumentException(
                $"The Sirep frame would be {HeaderLength + (long)body.Length} bytes; the limit is {MaxPacketLength}.",
                nameof(body));
        }

        var totalLength = HeaderLength + body.Length;
        var packet = new byte[totalLength];
        var span = packet.AsSpan();
        "Srp0"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)totalLength);
        _ = Encoding.ASCII.GetBytes(kind, span[8..12]);
        _ = Encoding.ASCII.GetBytes(operation, span[12..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], transactionId);
        body.CopyTo(span[HeaderLength..]);
        return packet;
    }

    /// <summary>
    /// Parses exactly one complete Sirep frame. The declared length must match the buffer exactly and stay within
    /// the 4096-byte packet limit.
    /// <para>解析恰好一条完整的 Sirep 帧。声明长度必须与缓冲区完全一致，且不超过 4096 字节包上限。</para>
    /// </summary>
    /// <param name="source">The wire bytes of one frame. <para>一条帧的线上字节。</para></param>
    /// <returns>The decoded frame. <para>解码后的帧。</para></returns>
    /// <exception cref="InvalidDataException">The magic is wrong, the length is out of range or does not match the buffer, or the kind or operation is malformed. <para>魔数错误、长度越界或与缓冲区不匹配，或种类/操作格式非法。</para></exception>
    public static SirepPacket ParsePacket(ReadOnlySpan<byte> source)
    {
        if (source.Length < HeaderLength)
        {
            throw new InvalidDataException($"A Sirep frame needs at least {HeaderLength} header bytes; {source.Length} were supplied.");
        }

        if (!source[..4].SequenceEqual("Srp0"u8))
        {
            throw new InvalidDataException($"A Sirep frame starts with \"Srp0\"; got 0x{Convert.ToHexString(source[..4])}.");
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        if (declaredLength < HeaderLength || declaredLength > MaxPacketLength)
        {
            throw new InvalidDataException($"A Sirep frame length is between {HeaderLength} and {MaxPacketLength} bytes; got {declaredLength}.");
        }

        var totalLength = (int)declaredLength;
        if (source.Length < totalLength)
        {
            throw new InvalidDataException($"The Sirep frame declares {totalLength} bytes; only {source.Length} were supplied (truncated).");
        }

        if (source.Length > totalLength)
        {
            throw new InvalidDataException($"The Sirep frame declares {totalLength} bytes; {source.Length} were supplied (trailing bytes).");
        }

        var kind = ParseKind(source.Slice(8, 4));
        var operation = ParseOperation(source.Slice(12, 4));
        var transactionId = BinaryPrimitives.ReadUInt32LittleEndian(source[16..]);
        return new SirepPacket(kind, operation, transactionId, source[HeaderLength..totalLength].ToArray());
    }

    /// <summary>
    /// Reads one complete Sirep frame from a duplex stream: the 20-byte header, then the remainder of the declared
    /// length. Reaching the end of the stream before the frame is complete throws.
    /// <para>从双工流读取一条完整的 Sirep 帧：先读 20 字节头，再读声明长度的其余部分。帧未完整即到流末尾时抛出异常。</para>
    /// </summary>
    /// <param name="stream">The stream carrying Sirep frames. <para>承载 Sirep 帧的流。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>The decoded frame. <para>解码后的帧。</para></returns>
    /// <exception cref="EndOfStreamException">The stream ended before the frame was complete. <para>帧完整前流已结束。</para></exception>
    /// <exception cref="InvalidDataException">The header magic or declared length is invalid. <para>头部魔数或声明长度非法。</para></exception>
    public static async Task<SirepPacket> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[HeaderLength];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (!header.AsSpan(0, 4).SequenceEqual("Srp0"u8))
        {
            throw new InvalidDataException($"A Sirep frame starts with \"Srp0\"; got 0x{Convert.ToHexString(header.AsSpan(0, 4))}.");
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
        if (declaredLength < HeaderLength || declaredLength > MaxPacketLength)
        {
            throw new InvalidDataException($"A Sirep frame length is between {HeaderLength} and {MaxPacketLength} bytes; got {declaredLength}.");
        }

        var packet = new byte[(int)declaredLength];
        header.CopyTo(packet, 0);
        if (packet.Length > HeaderLength)
        {
            await stream.ReadExactlyAsync(packet.AsMemory(HeaderLength), cancellationToken).ConfigureAwait(false);
        }

        return ParsePacket(packet);
    }

    /// <summary>
    /// Builds the <c>Eci0</c> body: the client identifier as UTF-16LE with a terminating NUL.
    /// <para>构造 <c>Eci0</c> 负载：UTF-16LE 编码并带结尾 NUL 的客户端标识。</para>
    /// </summary>
    /// <param name="clientId">The client identifier. <para>客户端标识。</para></param>
    /// <returns>The payload bytes. <para>负载字节。</para></returns>
    /// <exception cref="ArgumentException">The encoded identifier exceeds the single-packet payload budget. <para>编码后的标识超过单包负载预算。</para></exception>
    public static byte[] BuildEciBody(string clientId = DefaultClientId)
    {
        var body = EncodeWideString(clientId);
        EnsureBodyLength(body.Length, nameof(clientId));
        return body;
    }

    /// <summary>
    /// Builds the <c>Gfi0</c> body: the path as UTF-16LE with a terminating NUL.
    /// <para>构造 <c>Gfi0</c> 负载：UTF-16LE 编码并带结尾 NUL 的路径。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <returns>The payload bytes. <para>负载字节。</para></returns>
    /// <exception cref="ArgumentException">The encoded path exceeds the single-packet payload budget. <para>编码后的路径超过单包负载预算。</para></exception>
    public static byte[] BuildGfiBody(string path)
    {
        var body = EncodeWideString(path);
        EnsureBodyLength(body.Length, nameof(path));
        return body;
    }

    /// <summary>
    /// Builds the <c>Gfl0</c> request body: the <c>Strt</c> marker followed by the UTF-16LE path with a terminating NUL.
    /// <para>构造 <c>Gfl0</c> 请求负载：<c>Strt</c> 标记后跟 UTF-16LE 编码并带结尾 NUL 的路径。</para>
    /// </summary>
    /// <param name="path">The file path to download. <para>要下载的文件路径。</para></param>
    /// <returns>The payload bytes. <para>负载字节。</para></returns>
    /// <exception cref="ArgumentException">The encoded path exceeds the single-packet payload budget. <para>编码后的路径超过单包负载预算。</para></exception>
    public static byte[] BuildGflBody(string path)
    {
        var pathBytes = EncodeWideString(path);
        var body = new byte[4 + pathBytes.Length];
        "Strt"u8.CopyTo(body);
        pathBytes.CopyTo(body, 4);
        EnsureBodyLength(body.Length, nameof(path));
        return body;
    }

    /// <summary>
    /// Builds the <c>Spr0</c> body: little-endian flags, then the executable and arguments each as UTF-16LE with a
    /// terminating NUL.
    /// <para>构造 <c>Spr0</c> 负载：小端标志，随后是可执行文件与参数，各自按 UTF-16LE 编码并带结尾 NUL。</para>
    /// </summary>
    /// <param name="executable">The executable path. <para>可执行文件路径。</para></param>
    /// <param name="arguments">The command-line arguments, possibly empty. <para>命令行参数，可为空。</para></param>
    /// <param name="flags">The launch flags; 0x10 by default. <para>启动标志；默认 0x10。</para></param>
    /// <returns>The payload bytes. <para>负载字节。</para></returns>
    /// <exception cref="ArgumentException">The encoded strings exceed the single-packet payload budget. <para>编码后的字符串超过单包负载预算。</para></exception>
    public static byte[] BuildSprBody(string executable, string arguments = "", uint flags = LaunchFlags)
    {
        var executableBytes = EncodeWideString(executable);
        var argumentBytes = EncodeWideString(arguments);
        var body = new byte[4 + executableBytes.Length + argumentBytes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(body, flags);
        executableBytes.CopyTo(body, 4);
        argumentBytes.CopyTo(body, 4 + executableBytes.Length);
        EnsureBodyLength(body.Length, nameof(executable));
        return body;
    }

    /// <summary>
    /// Builds the complete sequence of <c>Pfl0</c> bodies that uploads one file: one <c>Frst</c> body with the
    /// overwrite flag, the path and as much leading data as fits, then <c>Mddl</c> bodies of exactly 0xFE8 data
    /// bytes, ending with a <c>Last</c> body (which may carry no data when the file divides evenly).
    /// <para>构造上传一个文件所需的完整 <c>Pfl0</c> 负载序列：一条 <c>Frst</c> 负载（覆盖标志、路径与尽可能多的前导
    /// 数据），随后是恰好 0xFE8 数据字节的 <c>Mddl</c> 负载，并以一条 <c>Last</c> 负载结束（文件恰好整除时该负载
    /// 可不带数据）。</para>
    /// </summary>
    /// <param name="path">The destination path. <para>目标路径。</para></param>
    /// <param name="data">The file contents. <para>文件内容。</para></param>
    /// <param name="overwrite">Whether the phone may overwrite an existing file. <para>手机是否可覆盖已有文件。</para></param>
    /// <returns>The bodies in send order; each fits into one packet. <para>按发送顺序排列的负载；每条均可装入一个包。</para></returns>
    /// <exception cref="ArgumentException">The path is too long for the first packet. <para>路径过长，无法装入首包。</para></exception>
    public static IReadOnlyList<byte[]> BuildPutFileBodies(string path, ReadOnlySpan<byte> data, bool overwrite = true)
    {
        var pathBytes = EncodeWideString(path);
        if (pathBytes.Length > FirstPutPathAndDataBudget)
        {
            throw new ArgumentException(
                $"The UTF-16LE path needs {pathBytes.Length} bytes; the first Pfl0 packet budgets {FirstPutPathAndDataBudget} for path and data.",
                nameof(path));
        }

        var firstRoom = FirstPutPathAndDataBudget - pathBytes.Length;
        var headLength = Math.Min(firstRoom, data.Length);
        var bodies = new List<byte[]>();
        var first = new byte[8 + pathBytes.Length + headLength];
        "Frst"u8.CopyTo(first);
        BinaryPrimitives.WriteUInt32LittleEndian(first.AsSpan(4), overwrite ? 1u : 0u);
        pathBytes.CopyTo(first, 8);
        data[..headLength].CopyTo(first.AsSpan(8 + pathBytes.Length));
        bodies.Add(first);

        var offset = headLength;
        while (true)
        {
            var chunkLength = Math.Min(PutDataChunkSize, data.Length - offset);
            var body = new byte[4 + chunkLength];
            if (chunkLength == PutDataChunkSize)
            {
                "Mddl"u8.CopyTo(body);
            }
            else
            {
                "Last"u8.CopyTo(body);
            }

            data.Slice(offset, chunkLength).CopyTo(body.AsSpan(4));
            bodies.Add(body);
            offset += chunkLength;
            if (chunkLength < PutDataChunkSize)
            {
                return bodies;
            }
        }
    }

    /// <summary>
    /// Reads the little-endian HRESULT at <paramref name="offset"/> and throws <see cref="SirepException"/> when
    /// it is negative.
    /// <para>读取 <paramref name="offset"/> 处的小端 HRESULT，为负值时抛出 <see cref="SirepException"/>。</para>
    /// </summary>
    /// <param name="operation">The operation name used in the exception. <para>异常中使用的操作名。</para></param>
    /// <param name="payload">The frame payload. <para>帧负载。</para></param>
    /// <param name="offset">The byte offset of the four-byte HRESULT. <para>四字节 HRESULT 的字节偏移。</para></param>
    /// <returns>The non-negative HRESULT. <para>非负的 HRESULT。</para></returns>
    /// <exception cref="InvalidDataException">Fewer than four bytes exist at <paramref name="offset"/>. <para><paramref name="offset"/> 处不足四个字节。</para></exception>
    /// <exception cref="SirepException">The HRESULT is negative. <para>HRESULT 为负值。</para></exception>
    public static int EnsureSuccess(string operation, ReadOnlySpan<byte> payload, int offset = 0)
    {
        if (offset < 0 || payload.Length - offset < 4)
        {
            throw new InvalidDataException(
                $"The Sirep {operation} reply needs a four-byte HRESULT at payload offset {offset}; the payload has {payload.Length} bytes.");
        }

        var hResult = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
        if (hResult < 0)
        {
            throw new SirepException(operation, hResult);
        }

        return hResult;
    }

    /// <summary>
    /// Validates the <c>Eci0</c> reply payload: the little-endian HRESULT at offset 0 must not be negative.
    /// <para>校验 <c>Eci0</c> 应答负载：偏移 0 的小端 HRESULT 不得为负值。</para>
    /// </summary>
    /// <param name="payload">The <c>Eci0</c> reply payload. <para><c>Eci0</c> 应答负载。</para></param>
    /// <remarks>
    /// The reference protocol notes describe a 32-byte reply and a status field at offset 20 that is zero on success,
    /// without saying whether that offset counts from the frame or the payload; the reference client only checks the
    /// HRESULT at payload offset 0, which is what this method validates.
    /// <para>参考协议说明记载应答为 32 字节、偏移 20 的状态字段成功时为 0，但未说明该偏移从帧还是负载起算；
    /// 参考客户端只检查负载偏移 0 的 HRESULT，本方法同样只校验该字段。</para>
    /// </remarks>
    /// <exception cref="InvalidDataException">The payload has fewer than four bytes. <para>负载不足四个字节。</para></exception>
    /// <exception cref="SirepException">The HRESULT is negative. <para>HRESULT 为负值。</para></exception>
    public static void ValidateEciReply(ReadOnlySpan<byte> payload)
    {
        _ = EnsureSuccess(EciOperation, payload, 0);
    }

    /// <summary>
    /// Parses a <c>Gfi0</c> reply payload: HRESULT at offset 0, attributes at offset 4 and size at offset 36.
    /// <para>解析 <c>Gfi0</c> 应答负载：偏移 0 的 HRESULT、偏移 4 的属性与偏移 36 的大小。</para>
    /// </summary>
    /// <param name="payload">The reply payload, at least 40 bytes. <para>应答负载，至少 40 字节。</para></param>
    /// <returns>The file attributes and size. <para>文件属性与大小。</para></returns>
    /// <exception cref="InvalidDataException">The payload is shorter than 40 bytes. <para>负载短于 40 字节。</para></exception>
    /// <exception cref="SirepException">The HRESULT is negative. <para>HRESULT 为负值。</para></exception>
    public static SirepFileInfo ParseFileInfoReply(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 40)
        {
            throw new InvalidDataException($"A Gfi0 reply payload needs at least 40 bytes; {payload.Length} were supplied.");
        }

        _ = EnsureSuccess(GfiOperation, payload, 0);
        return new SirepFileInfo(
            BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[36..]));
    }

    /// <summary>
    /// Parses one <c>Gfl0</c> reply payload: <c>Dton</c> carries data from offset 4, <c>Last</c> carries an HRESULT
    /// at offset 4 and data from offset 8, and any other payload carries an HRESULT at offset 0 and ends the file.
    /// <para>解析一条 <c>Gfl0</c> 应答负载：<c>Dton</c> 从偏移 4 起携带数据，<c>Last</c> 在偏移 4 携带 HRESULT、
    /// 从偏移 8 起携带数据，其他负载在偏移 0 携带 HRESULT 并结束文件。</para>
    /// </summary>
    /// <param name="payload">The reply payload. <para>应答负载。</para></param>
    /// <returns>The chunk role and data. <para>分块角色与数据。</para></returns>
    /// <exception cref="InvalidDataException">The payload is too short for its marker or HRESULT. <para>负载相对其标记或 HRESULT 过短。</para></exception>
    /// <exception cref="SirepException">The HRESULT is negative. <para>HRESULT 为负值。</para></exception>
    public static SirepFileChunk ParseGetFileReply(ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 4 && payload[..4].SequenceEqual("Dton"u8))
        {
            return new SirepFileChunk(SirepFileChunkKind.Data, payload[4..].ToArray());
        }

        if (payload.Length >= 4 && payload[..4].SequenceEqual("Last"u8))
        {
            _ = EnsureSuccess(GflOperation, payload, 4);
            return new SirepFileChunk(SirepFileChunkKind.Last, payload[8..].ToArray());
        }

        _ = EnsureSuccess(GflOperation, payload, 0);
        return new SirepFileChunk(SirepFileChunkKind.Complete, []);
    }

    /// <summary>Checks that a body fits into one Sirep packet. <para>检查负载能否装入单个 Sirep 包。</para></summary>
    /// <param name="length">The body length in bytes. <para>负载字节数。</para></param>
    /// <param name="parameterName">The caller parameter name for the exception. <para>异常中的调用方参数名。</para></param>
    /// <exception cref="ArgumentException">The body exceeds <see cref="MaxBodyLength"/>. <para>负载超过 <see cref="MaxBodyLength"/>。</para></exception>
    private static void EnsureBodyLength(int length, string parameterName)
    {
        if (length > MaxBodyLength)
        {
            throw new ArgumentException($"The Sirep payload would be {length} bytes; one packet carries at most {MaxBodyLength}.", parameterName);
        }
    }

    /// <summary>Checks that a string is exactly four ASCII characters. <para>检查字符串是否恰好为四个 ASCII 字符。</para></summary>
    /// <param name="value">The operation text. <para>操作文本。</para></param>
    /// <returns><see langword="true"/> when the text is four ASCII characters. <para>文本为四个 ASCII 字符时为 <see langword="true"/>。</para></returns>
    private static bool IsFourAsciiCharacters(string value)
    {
        if (value.Length != 4)
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            if (!char.IsAscii(value[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Decodes the four-byte frame kind. <para>解码四字节帧种类。</para></summary>
    /// <param name="kind">The kind bytes. <para>种类字节。</para></param>
    /// <returns>"Rqst" or "Rspn". <para>"Rqst" 或 "Rspn"。</para></returns>
    /// <exception cref="InvalidDataException">The bytes are neither kind. <para>字节既非请求也非应答。</para></exception>
    private static string ParseKind(ReadOnlySpan<byte> kind)
    {
        if (kind.SequenceEqual("Rqst"u8))
        {
            return RequestKind;
        }

        if (kind.SequenceEqual("Rspn"u8))
        {
            return ResponseKind;
        }

        throw new InvalidDataException($"A Sirep frame kind is \"{RequestKind}\" or \"{ResponseKind}\"; got 0x{Convert.ToHexString(kind)}.");
    }

    /// <summary>Decodes the four-byte ASCII operation. <para>解码四字节 ASCII 操作。</para></summary>
    /// <param name="operation">The operation bytes. <para>操作字节。</para></param>
    /// <returns>The operation text. <para>操作文本。</para></returns>
    /// <exception cref="InvalidDataException">A byte is not ASCII. <para>存在非 ASCII 字节。</para></exception>
    private static string ParseOperation(ReadOnlySpan<byte> operation)
    {
        for (var index = 0; index < operation.Length; index++)
        {
            if (operation[index] > 0x7F)
            {
                throw new InvalidDataException($"A Sirep operation is four ASCII characters; got 0x{Convert.ToHexString(operation)}.");
            }
        }

        return Encoding.ASCII.GetString(operation);
    }
}

/// <summary>
/// Sirep request client over a duplex stream, for example the tunnel stream returned by
/// <see cref="IpOverUsbSession.OpenStreamAsync"/>. It owns transaction numbering and timeout handling but no USB
/// resource, so tests can drive it with an in-memory stream. Requests time out after <c>timeoutMs</c>; the
/// timeout surfaces as <see cref="TimeoutException"/> while caller cancellation surfaces as
/// <see cref="OperationCanceledException"/>.
/// <para>运行在双工流（例如 <see cref="IpOverUsbSession.OpenStreamAsync"/> 返回的隧道流）上的 Sirep 请求客户端。
/// 它负责事务编号与超时处理但不持有 USB 资源，因此测试可用内存流驱动。请求在 <c>timeoutMs</c> 后超时，
/// 表现为 <see cref="TimeoutException"/>；调用方取消则表现为 <see cref="OperationCanceledException"/>。</para>
/// </summary>
internal sealed class SirepClient
{
    private readonly Stream _stream;
    private readonly int _timeoutMs;
    private uint _transactionId;

    /// <summary>
    /// Initializes a client over a duplex stream.
    /// <para>在双工流上初始化客户端。</para>
    /// </summary>
    /// <param name="stream">The stream carrying Sirep frames. <para>承载 Sirep 帧的流。</para></param>
    /// <param name="timeoutMs">The per-request timeout in milliseconds. <para>单请求超时毫秒数。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>. <para><paramref name="stream"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive. <para><paramref name="timeoutMs"/> 不是正数。</para></exception>
    public SirepClient(Stream stream, int timeoutMs = SirepProtocol.DefaultTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        _stream = stream;
        _timeoutMs = timeoutMs;
    }

    /// <summary>
    /// Sends <c>Eci0</c> with the client identifier and validates the reply.
    /// <para>发送带客户端标识的 <c>Eci0</c> 并校验应答。</para>
    /// </summary>
    /// <param name="clientId">The client identifier. <para>客户端标识。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>A task that completes when the phone accepts the client. <para>手机接受客户端时完成的任务。</para></returns>
    /// <exception cref="SirepException">The reply carries a negative HRESULT. <para>应答携带负 HRESULT。</para></exception>
    /// <exception cref="TimeoutException">The request did not complete within the timeout. <para>请求未在超时内完成。</para></exception>
    public async Task ConnectAsync(string clientId = SirepProtocol.DefaultClientId, CancellationToken cancellationToken = default)
    {
        var reply = await ExchangeAsync(SirepProtocol.EciOperation, SirepProtocol.BuildEciBody(clientId), cancellationToken).ConfigureAwait(false);
        SirepProtocol.ValidateEciReply(reply.Payload);
    }

    /// <summary>
    /// Sends <c>Gfi0</c> and parses the attributes and size of a file.
    /// <para>发送 <c>Gfi0</c> 并解析文件的属性与大小。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The file attributes and size. <para>文件属性与大小。</para></returns>
    /// <exception cref="SirepException">The reply carries a negative HRESULT. <para>应答携带负 HRESULT。</para></exception>
    /// <exception cref="TimeoutException">The request did not complete within the timeout. <para>请求未在超时内完成。</para></exception>
    public async Task<SirepFileInfo> GetFileInfoAsync(string path, CancellationToken cancellationToken = default)
    {
        var reply = await ExchangeAsync(SirepProtocol.GfiOperation, SirepProtocol.BuildGfiBody(path), cancellationToken).ConfigureAwait(false);
        return SirepProtocol.ParseFileInfoReply(reply.Payload);
    }

    /// <summary>
    /// Uploads a file with <c>Pfl0</c>: one <c>Frst</c> packet, then <c>Mddl</c> packets and a final <c>Last</c>
    /// packet, all sharing one transaction id; then reads the single HRESULT reply.
    /// <para>用 <c>Pfl0</c> 上传文件：一条 <c>Frst</c> 包，随后是 <c>Mddl</c> 包与最终的 <c>Last</c> 包，全部共享
    /// 同一事务 ID；随后读取唯一一条 HRESULT 应答。</para>
    /// </summary>
    /// <param name="path">The destination path. <para>目标路径。</para></param>
    /// <param name="data">The file contents. <para>文件内容。</para></param>
    /// <param name="overwrite">Whether the phone may overwrite an existing file. <para>手机是否可覆盖已有文件。</para></param>
    /// <param name="cancellationToken">Cancels the upload. <para>取消上传。</para></param>
    /// <returns>A task that completes when the phone reports success. <para>手机报告成功时完成的任务。</para></returns>
    /// <exception cref="SirepException">The reply carries a negative HRESULT. <para>应答携带负 HRESULT。</para></exception>
    /// <exception cref="TimeoutException">The upload did not complete within the timeout. <para>上传未在超时内完成。</para></exception>
    public Task PutFileAsync(string path, ReadOnlyMemory<byte> data, bool overwrite = true, CancellationToken cancellationToken = default)
    {
        var bodies = SirepProtocol.BuildPutFileBodies(path, data.Span, overwrite);
        return WithTimeoutAsync(async token =>
        {
            var transactionId = NextTransactionId();
            foreach (var body in bodies)
            {
                var packet = SirepProtocol.BuildPacket(SirepProtocol.RequestKind, SirepProtocol.PflOperation, transactionId, body);
                await _stream.WriteAsync(packet, token).ConfigureAwait(false);
            }

            await _stream.FlushAsync(token).ConfigureAwait(false);
            var reply = await SirepProtocol.ReadPacketAsync(_stream, token).ConfigureAwait(false);
            ValidateReply(reply, transactionId);
            _ = SirepProtocol.EnsureSuccess(SirepProtocol.PflOperation, reply.Payload, 0);
        }, cancellationToken);
    }

    /// <summary>
    /// Downloads a file with <c>Gfl0</c>: sends <c>Strt</c> plus the path, then reads <c>Dton</c> data replies
    /// until a <c>Last</c> or status-only reply ends the transfer.
    /// <para>用 <c>Gfl0</c> 下载文件：发送 <c>Strt</c> 加路径，随后读取 <c>Dton</c> 数据应答，直到 <c>Last</c>
    /// 或仅状态应答结束传输。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the download. <para>取消下载。</para></param>
    /// <returns>The complete file contents. <para>完整的文件内容。</para></returns>
    /// <exception cref="SirepException">A reply carries a negative HRESULT. <para>某条应答携带负 HRESULT。</para></exception>
    /// <exception cref="TimeoutException">The download did not complete within the timeout. <para>下载未在超时内完成。</para></exception>
    public Task<byte[]> GetFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var body = SirepProtocol.BuildGflBody(path);
        return WithTimeoutAsync(async token =>
        {
            var transactionId = NextTransactionId();
            var packet = SirepProtocol.BuildPacket(SirepProtocol.RequestKind, SirepProtocol.GflOperation, transactionId, body);
            await _stream.WriteAsync(packet, token).ConfigureAwait(false);
            await _stream.FlushAsync(token).ConfigureAwait(false);
            using var output = new MemoryStream();
            while (true)
            {
                var reply = await SirepProtocol.ReadPacketAsync(_stream, token).ConfigureAwait(false);
                ValidateReply(reply, transactionId);
                var chunk = SirepProtocol.ParseGetFileReply(reply.Payload);
                if (chunk.Kind == SirepFileChunkKind.Data)
                {
                    output.Write(chunk.Data);
                    continue;
                }

                if (chunk.Kind == SirepFileChunkKind.Last)
                {
                    output.Write(chunk.Data);
                }

                return output.ToArray();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Launches a process with <c>Spr0</c>: 0x10 flags, then the executable and arguments as UTF-16LE strings
    /// with terminating NULs; the reply's HRESULT must not be negative.
    /// <para>用 <c>Spr0</c> 启动进程：0x10 标志，随后是 UTF-16LE 编码并带结尾 NUL 的可执行文件与参数；
    /// 应答 HRESULT 不得为负值。</para>
    /// </summary>
    /// <param name="executable">The executable path. <para>可执行文件路径。</para></param>
    /// <param name="arguments">The command-line arguments. <para>命令行参数。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>A task that completes when the phone accepts the launch. <para>手机接受启动请求时完成的任务。</para></returns>
    /// <exception cref="SirepException">The reply carries a negative HRESULT. <para>应答携带负 HRESULT。</para></exception>
    /// <exception cref="TimeoutException">The request did not complete within the timeout. <para>请求未在超时内完成。</para></exception>
    public async Task LaunchAsync(string executable, string arguments = "", CancellationToken cancellationToken = default)
    {
        var reply = await ExchangeAsync(SirepProtocol.SprOperation, SirepProtocol.BuildSprBody(executable, arguments), cancellationToken).ConfigureAwait(false);
        _ = SirepProtocol.EnsureSuccess(SirepProtocol.SprOperation, reply.Payload, 0);
    }

    /// <summary>Runs one request/reply exchange and validates the reply envelope. <para>执行一次请求/应答交互并校验应答信封。</para></summary>
    /// <param name="operation">The four-character operation. <para>四字符操作。</para></param>
    /// <param name="body">The request payload. <para>请求负载。</para></param>
    /// <param name="cancellationToken">The caller cancellation token. <para>调用方取消令牌。</para></param>
    /// <returns>The reply frame. <para>应答帧。</para></returns>
    private Task<SirepPacket> ExchangeAsync(string operation, byte[] body, CancellationToken cancellationToken)
    {
        return WithTimeoutAsync(async token =>
        {
            var transactionId = NextTransactionId();
            var request = SirepProtocol.BuildPacket(SirepProtocol.RequestKind, operation, transactionId, body);
            await _stream.WriteAsync(request, token).ConfigureAwait(false);
            await _stream.FlushAsync(token).ConfigureAwait(false);
            var reply = await SirepProtocol.ReadPacketAsync(_stream, token).ConfigureAwait(false);
            ValidateReply(reply, transactionId);
            return reply;
        }, cancellationToken);
    }

    /// <summary>Allocates the next transaction id, starting at 1. <para>分配下一个事务 ID，从 1 开始。</para></summary>
    /// <returns>The new transaction id. <para>新的事务 ID。</para></returns>
    private uint NextTransactionId() => unchecked((uint)Interlocked.Increment(ref _transactionId));

    /// <summary>Runs a request under the per-request timeout, mapping expiry to <see cref="TimeoutException"/>. <para>在单请求超时下运行请求，把超时映射为 <see cref="TimeoutException"/>。</para></summary>
    /// <typeparam name="T">The result type. <para>结果类型。</para></typeparam>
    /// <param name="action">The request body. <para>请求主体。</para></param>
    /// <param name="cancellationToken">The caller cancellation token. <para>调用方取消令牌。</para></param>
    /// <returns>The request result. <para>请求结果。</para></returns>
    private async Task<T> WithTimeoutAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeoutMs);
        try
        {
            return await action(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The Sirep request did not complete within {_timeoutMs} ms.");
        }
    }

    /// <summary>Runs a request under the per-request timeout, mapping expiry to <see cref="TimeoutException"/>. <para>在单请求超时下运行请求，把超时映射为 <see cref="TimeoutException"/>。</para></summary>
    /// <param name="action">The request body. <para>请求主体。</para></param>
    /// <param name="cancellationToken">The caller cancellation token. <para>调用方取消令牌。</para></param>
    /// <returns>A task that completes when the request completes. <para>请求完成时完成的任务。</para></returns>
    private async Task WithTimeoutAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeoutMs);
        try
        {
            await action(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The Sirep request did not complete within {_timeoutMs} ms.");
        }
    }

    /// <summary>
    /// Validates the reply kind and transaction id. The reply operation tag is deliberately not compared: the phone
    /// answers with its own tag (a Lumia 925 replies to <c>Eci0</c> with <c>Rspn</c> operation <c>Ger0</c> and a
    /// non-negative status payload), and the reference client ignores that tag, so requiring it would reject a valid
    /// reply.
    /// <para>校验应答种类与事务 ID。特意不比较应答操作标记：手机以自身标记作答（Lumia 925 对 <c>Eci0</c> 回复 <c>Rspn</c>
    /// 操作 <c>Ger0</c> 与非负状态负载），参考客户端忽略该标记，强制比较会拒绝合法应答。</para>
    /// </summary>
    /// <param name="reply">The reply frame. <para>应答帧。</para></param>
    /// <param name="transactionId">The expected transaction id. <para>期望的事务 ID。</para></param>
    /// <exception cref="InvalidDataException">The reply is not a response or echoes another transaction id. <para>应答不是响应帧或回显了另一个事务 ID。</para></exception>
    private static void ValidateReply(SirepPacket reply, uint transactionId)
    {
        if (!string.Equals(reply.Kind, SirepProtocol.ResponseKind, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected a Sirep {SirepProtocol.ResponseKind} frame; received {reply.Kind}.");
        }

        if (reply.TransactionId != transactionId)
        {
            throw new InvalidDataException($"Expected the Sirep reply for transaction {transactionId}; received {reply.TransactionId}.");
        }
    }
}
