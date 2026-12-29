using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal readonly record struct CoreConHeader(uint Command, int HResult, uint Length)
{
    /// <summary>
    /// Resolves the reply body length: a length field of at least 28 is a total
    /// length including the header, anything smaller is a body length. Bodies of 28 or more bytes therefore cannot
    /// be distinguished when a reply uses the body-length convention.
    /// <para>解析应答负载长度：长度字段不小于 28 时视为包含头的总长度，更小时视为负载长度。
    /// 因此当应答使用负载长度约定且负载达到 28 字节以上时无法区分。</para>
    /// </summary>
    /// <returns>The reply body length in bytes. <para>应答负载字节数。</para></returns>
    /// <exception cref="InvalidDataException">The resolved length does not fit into a byte array. <para>解析出的长度无法装入字节数组。</para></exception>
    public int GetReplyBodyLength()
    {
        if (Length < CoreConProtocol.HeaderLength)
        {
            return (int)Length;
        }

        var bodyLength = Length - CoreConProtocol.HeaderLength;
        if (bodyLength > int.MaxValue - CoreConProtocol.HeaderLength)
        {
            throw new InvalidDataException($"The CoreCon reply body length {bodyLength} is too large.");
        }

        return (int)bodyLength;
    }
}

internal readonly record struct CoreConMessage(CoreConHeader Header, byte[] Body);

internal readonly record struct CoreConSystemInfo(uint OsMajor, uint OsMinor, uint OsBuild, uint CpuArchitecture);

internal sealed class CoreConException : IOException
{
    /// <summary>
    /// Initializes the exception with the failed command and HRESULT.
    /// <para>使用失败的命令与 HRESULT 初始化异常。</para>
    /// </summary>
    /// <param name="command">The command number. <para>命令号。</para></param>
    /// <param name="hResult">The negative HRESULT returned by the phone. <para>手机返回的负 HRESULT。</para></param>
    public CoreConException(uint command, int hResult)
        : base($"CoreCon command {command} failed with HRESULT 0x{unchecked((uint)hResult):X8}.")
    {
        Command = command;
        HResult = hResult;
    }

    /// <summary>Gets the command number that failed. <para>获取失败的命令号。</para></summary>
    public uint Command { get; }
}

internal static class CoreConProtocol
{
    /// <summary>Little-endian message magic, wired as <c>FF 56 53 44</c>. <para>小端消息魔数，线上为 <c>FF 56 53 44</c>。</para></summary>
    public const uint Magic = 0x445356FF;

    /// <summary>Size in bytes of the message header. <para>消息头字节数。</para></summary>
    public const int HeaderLength = 28;

    /// <summary>Command that requests the OS and CPU information. <para>请求操作系统与 CPU 信息的命令。</para></summary>
    public const uint GetSystemInfoCommand = 1;

    /// <summary>Command that sends a file to the phone. <para>向手机发送文件的命令。</para></summary>
    public const uint SendFileCommand = 2;

    /// <summary>Command that downloads a file from the phone. <para>从手机下载文件的命令。</para></summary>
    public const uint ReceiveFileCommand = 4;

    /// <summary>Command that installs a XAP package on the phone. <para>在手机上安装 XAP 包的命令。</para></summary>
    public const uint InstallCommand = 22;

    /// <summary>Command that updates an installed XAP package while keeping its data. <para>更新已安装 XAP 包并保留其数据的命令。</para></summary>
    public const uint UpdateCommand = 25;

    /// <summary>Deployment flag for a sideloaded XAP: <c>0x20</c>. <para>旁加载 XAP 的部署标志：<c>0x20</c>。</para></summary>
    public const uint SideloadFlag = 0x20;

    /// <summary>Package type value for a XAP: 0. <para>XAP 的包类型值：0。</para></summary>
    public const uint XapPackageType = 0;

    /// <summary>TCP port the CoreCon proxy listens on after the Sirep bootstrap. <para>Sirep 引导后 CoreCon 代理监听的 TCP 端口。</para></summary>
    public const int DefaultPort = 6791;

    /// <summary>Single byte exchanged by the client handshake after the transport handshake. <para>传输握手之后客户端握手交换的单个字节。</para></summary>
    public const byte ClientHandshakeByte = 0x01;

    /// <summary>
    /// Builds one CoreCon message: the 28-byte header followed by the body. The length field carries the body
    /// length, the form requests use; the reserved words are zero.
    /// <para>构造一条 CoreCon 消息：28 字节头后跟负载。长度字段携带请求使用的负载长度；保留字为 0。</para>
    /// </summary>
    /// <param name="command">The command number. <para>命令号。</para></param>
    /// <param name="body">The request payload, possibly empty. <para>请求负载，可为空。</para></param>
    /// <param name="hResult">The HRESULT field; zero for requests. <para>HRESULT 字段；请求为 0。</para></param>
    /// <returns>The encoded message. <para>编码后的消息。</para></returns>
    /// <exception cref="ArgumentException">The message would not fit into a byte array. <para>消息无法装入字节数组。</para></exception>
    public static byte[] BuildMessage(uint command, ReadOnlySpan<byte> body, int hResult = 0)
    {
        if (body.Length > int.MaxValue - HeaderLength)
        {
            throw new ArgumentException($"The CoreCon body of {body.Length} bytes is too large.", nameof(body));
        }

        var message = new byte[HeaderLength + body.Length];
        var span = message.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], command);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], hResult);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)body.Length);
        body.CopyTo(span[HeaderLength..]);
        return message;
    }

    /// <summary>
    /// Builds the command 1 message that requests the phone's system information.
    /// <para>构造请求手机系统信息的命令 1 消息。</para>
    /// </summary>
    /// <returns>The encoded request message. <para>编码后的请求消息。</para></returns>
    public static byte[] BuildGetSystemInfoMessage() => BuildMessage(GetSystemInfoCommand, []);

    /// <summary>
    /// Parses the 28-byte CoreCon header and verifies the magic.
    /// <para>解析 28 字节 CoreCon 头并校验魔数。</para>
    /// </summary>
    /// <param name="source">At least 28 header bytes. <para>至少 28 字节的头数据。</para></param>
    /// <returns>The decoded header. <para>解码后的头。</para></returns>
    /// <exception cref="InvalidDataException">The buffer is shorter than the header or the magic does not match. <para>缓冲区短于头或魔数不匹配。</para></exception>
    public static CoreConHeader ParseHeader(ReadOnlySpan<byte> source)
    {
        if (source.Length < HeaderLength)
        {
            throw new InvalidDataException($"A CoreCon message needs at least {HeaderLength} header bytes; {source.Length} were supplied.");
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(source);
        if (magic != Magic)
        {
            throw new InvalidDataException($"A CoreCon message starts with magic 0x{Magic:X8}; got 0x{magic:X8}.");
        }

        return new CoreConHeader(
            BinaryPrimitives.ReadUInt32LittleEndian(source[4..]),
            BinaryPrimitives.ReadInt32LittleEndian(source[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[24..]));
    }

    /// <summary>
    /// Parses exactly one complete CoreCon reply: the header, then the number of body bytes resolved from the length
    /// field. Truncated or trailing bytes are rejected. A negative HRESULT is left for the caller to check with
    /// <see cref="ThrowIfFailed"/> so the body can still be inspected.
    /// <para>解析恰好一条完整的 CoreCon 应答：头，以及由长度字段解析出的负载字节。截断或尾随字节都会被拒绝。
    /// 负 HRESULT 留给调用方用 <see cref="ThrowIfFailed"/> 检查，以便仍能检查负载。</para>
    /// </summary>
    /// <param name="source">Wire bytes of one reply. <para>一条应答的线上字节。</para></param>
    /// <returns>The decoded header and body. <para>解码后的头与负载。</para></returns>
    /// <exception cref="InvalidDataException">The header is invalid, or the buffer is truncated or has trailing bytes. <para>头非法，或缓冲区被截断/含尾随字节。</para></exception>
    public static CoreConMessage ParseReply(ReadOnlySpan<byte> source)
    {
        var header = ParseHeader(source);
        var bodyLength = header.GetReplyBodyLength();
        var expectedLength = HeaderLength + bodyLength;
        if (source.Length < expectedLength)
        {
            throw new InvalidDataException($"The CoreCon reply declares a {expectedLength}-byte message; only {source.Length} were supplied (truncated).");
        }

        if (source.Length > expectedLength)
        {
            throw new InvalidDataException($"The CoreCon reply declares a {expectedLength}-byte message; {source.Length} were supplied (trailing bytes).");
        }

        return new CoreConMessage(header, source[HeaderLength..expectedLength].ToArray());
    }

    /// <summary>
    /// Throws <see cref="CoreConException"/> when an HRESULT has its failure bit (the sign bit of the little-endian
    /// 32-bit value) set.
    /// <para>当 HRESULT 置位失败位（小端 32 位值的符号位）时抛出 <see cref="CoreConException"/>。</para>
    /// </summary>
    /// <param name="command">The command number for the exception. <para>异常中的命令号。</para></param>
    /// <param name="hResult">The HRESULT from the reply header. <para>应答头中的 HRESULT。</para></param>
    public static void ThrowIfFailed(uint command, int hResult)
    {
        if (hResult < 0)
        {
            throw new CoreConException(command, hResult);
        }
    }

    /// <summary>
    /// Parses the body of a command 1 reply: OS major, minor and build as little-endian 32-bit words at offsets 0,
    /// 4 and 8, then the CPU architecture word at offset 12.
    /// <para>解析命令 1 应答负载：偏移 0、4、8 处的小端 32 位操作系统主版本、次版本与构建号，随后是偏移 12 的
    /// CPU 架构字。</para>
    /// </summary>
    /// <param name="body">The reply body, at least 16 bytes. <para>应答负载，至少 16 字节。</para></param>
    /// <returns>The parsed system information. <para>解析出的系统信息。</para></returns>
    /// <remarks>The CPU architecture field is interpreted as a little-endian 32-bit value. <para>CPU 架构字段按小端 32 位值解析。</para></remarks>
    /// <exception cref="InvalidDataException">The body is shorter than 16 bytes. <para>负载短于 16 字节。</para></exception>
    public static CoreConSystemInfo ParseSystemInfoReply(ReadOnlySpan<byte> body)
    {
        if (body.Length < 16)
        {
            throw new InvalidDataException($"A CoreCon system-information body needs at least 16 bytes; {body.Length} were supplied.");
        }

        return new CoreConSystemInfo(
            BinaryPrimitives.ReadUInt32LittleEndian(body),
            BinaryPrimitives.ReadUInt32LittleEndian(body[4..]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[12..]));
    }

    /// <summary>
    /// Builds the command 22 or 25 body: product GUID (16 bytes), instance GUID (16 bytes), flags, package type,
    /// path length in bytes, then the UTF-16LE path with a terminating NUL. GUIDs use the mixed-endian layout of
    /// <c>Guid.ToByteArray()</c> (Python <c>bytes_le</c>), and the path length includes the two NUL bytes.
    /// <para>构造命令 22 或 25 的负载：产品 GUID（16 字节）、实例 GUID（16 字节）、标志、包类型、路径字节长度，
    /// 随后是 UTF-16LE 编码并带结尾 NUL 的路径。GUID 使用 <c>Guid.ToByteArray()</c>（Python <c>bytes_le</c>）
    /// 的混合端序布局，路径长度包含两个 NUL 字节。</para>
    /// </summary>
    /// <param name="productId">The product GUID of the XAP. <para>XAP 的产品 GUID。</para></param>
    /// <param name="instanceId">The instance GUID. <para>实例 GUID。</para></param>
    /// <param name="packagePath">The XAP path on the phone. <para>手机上的 XAP 路径。</para></param>
    /// <param name="flags">The deployment flags; <see cref="SideloadFlag"/> by default. <para>部署标志；默认 <see cref="SideloadFlag"/>。</para></param>
    /// <param name="packageType">The package type; <see cref="XapPackageType"/> by default. <para>包类型；默认 <see cref="XapPackageType"/>。</para></param>
    /// <returns>The encoded install/update payload. <para>编码后的安装/更新负载。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="packagePath"/> is <see langword="null"/>. <para><paramref name="packagePath"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The encoded payload is too large for a byte array. <para>编码后的负载过大，无法装入字节数组。</para></exception>
    public static byte[] BuildInstallPayload(
        Guid productId,
        Guid instanceId,
        string packagePath,
        uint flags = SideloadFlag,
        uint packageType = XapPackageType)
    {
        ArgumentNullException.ThrowIfNull(packagePath);
        var path = SirepProtocol.EncodeWideString(packagePath);
        if (path.Length > int.MaxValue - 44)
        {
            throw new ArgumentException("The encoded XAP path is too large for a message body.", nameof(packagePath));
        }

        var body = new byte[44 + path.Length];
        productId.ToByteArray().CopyTo(body, 0);
        instanceId.ToByteArray().CopyTo(body, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(32), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(36), packageType);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(40), (uint)path.Length);
        path.CopyTo(body, 44);
        return body;
    }

    /// <summary>
    /// Builds the install/update payload for a XAP whose instance GUID equals its product GUID.
    /// <para>为实例 GUID 等于产品 GUID 的 XAP 构造安装/更新负载。</para>
    /// </summary>
    /// <param name="productId">The product GUID of the XAP. <para>XAP 的产品 GUID。</para></param>
    /// <param name="packagePath">The XAP path on the phone. <para>手机上的 XAP 路径。</para></param>
    /// <param name="flags">The deployment flags; <see cref="SideloadFlag"/> by default. <para>部署标志；默认 <see cref="SideloadFlag"/>。</para></param>
    /// <returns>The encoded install/update payload. <para>编码后的安装/更新负载。</para></returns>
    public static byte[] BuildXapInstallPayload(Guid productId, string packagePath, uint flags = SideloadFlag)
        => BuildInstallPayload(productId, productId, packagePath, flags, XapPackageType);

    /// <summary>
    /// Builds a complete install (command 22) or update (command 25) message for a sideloaded XAP.
    /// <para>为旁加载的 XAP 构造完整的安装（命令 22）或更新（命令 25）消息。</para>
    /// </summary>
    /// <param name="productId">The product GUID of the XAP. <para>XAP 的产品 GUID。</para></param>
    /// <param name="packagePath">The XAP path on the phone. <para>手机上的 XAP 路径。</para></param>
    /// <param name="update"><see langword="true"/> for command 25, <see langword="false"/> for command 22. <para><see langword="true"/> 使用命令 25，<see langword="false"/> 使用命令 22。</para></param>
    /// <returns>The encoded message. <para>编码后的消息。</para></returns>
    public static byte[] BuildXapInstallMessage(Guid productId, string packagePath, bool update)
        => BuildMessage(update ? UpdateCommand : InstallCommand, BuildXapInstallPayload(productId, packagePath));

    /// <summary>
    /// Builds the PC side of the CoreCon transport handshake: the phone sends one byte, the PC echoes that byte
    /// followed by a little-endian 32-bit zero (one accepted connection).
    /// <para>构造 CoreCon 传输握手的 PC 侧数据：手机发送一个字节，PC 回显该字节并后跟小端 32 位零（接受一个连接）。</para>
    /// </summary>
    /// <param name="phoneByte">The byte the phone sent. <para>手机发送的字节。</para></param>
    /// <returns>Five bytes: the echo and the zero count. <para>五个字节：回显字节与零计数。</para></returns>
    public static byte[] BuildTransportHandshake(byte phoneByte)
    {
        var handshake = new byte[5];
        handshake[0] = phoneByte;
        return handshake;
    }

    /// <summary>
    /// Validates the phone's client handshake byte and returns the reply: the phone sends <c>0x01</c> and the PC
    /// sends <c>0x01</c> back.
    /// <para>校验手机的客户端握手字节并返回应答：手机发送 <c>0x01</c>，PC 回送 <c>0x01</c>。</para>
    /// </summary>
    /// <param name="phoneByte">The byte the phone sent. <para>手机发送的字节。</para></param>
    /// <returns>One byte, <c>0x01</c>. <para>一个字节，<c>0x01</c>。</para></returns>
    /// <exception cref="InvalidDataException">The phone sent a byte other than <c>0x01</c>. <para>手机发送的不是 <c>0x01</c>。</para></exception>
    public static byte[] BuildClientHandshakeReply(byte phoneByte)
    {
        if (phoneByte != ClientHandshakeByte)
        {
            throw new InvalidDataException($"The CoreCon client handshake expects 0x{ClientHandshakeByte:X2} from the phone; received 0x{phoneByte:X2}.");
        }

        return [phoneByte];
    }
}