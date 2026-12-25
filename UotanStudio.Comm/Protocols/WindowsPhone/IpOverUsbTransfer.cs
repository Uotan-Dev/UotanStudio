using System.Buffers.Binary;
using UotanStudio.Hash.Crc32Ieee;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// One IpOverUsb command: command number, tag (stream id, sequence or handshake tag) and payload.
/// <para>一条 IpOverUsb 命令：命令号、标签（流 ID、序号或握手标签）与负载。</para>
/// </summary>
/// <param name="Command">The command number defined in <see cref="IpOverUsbConstants"/>. <para><see cref="IpOverUsbConstants"/> 定义的命令号。</para></param>
/// <param name="Tag">The stream id, transfer sequence or handshake tag. <para>流 ID、传输序号或握手标签。</para></param>
/// <param name="Payload">The command payload; must not be <see langword="null"/> when packing. <para>命令负载；打包时不得为 <see langword="null"/>。</para></param>
internal readonly record struct IpOverUsbCommand(byte Command, uint Tag, byte[] Payload);

/// <summary>
/// One decoded IpOverUsb transfer: the sequence byte and the commands in wire order.
/// <para>一条解码后的 IpOverUsb 传输：序号字节与按线上顺序排列的命令。</para>
/// </summary>
/// <param name="Sequence">0 for an unreliable transfer, 1 to 255 for a reliable one. <para>0 表示不可靠传输，1 到 255 表示可靠传输。</para></param>
/// <param name="Commands">The commands carried by the transfer. <para>该传输承载的命令。</para></param>
internal readonly record struct IpOverUsbTransferFrame(byte Sequence, IpOverUsbCommand[] Commands);

/// <summary>
/// Packs and unpacks the IpOverUsb transfer framing: a 9-byte header with length, CRC-32 and sequence,
/// back-to-back commands with 9-byte headers, and the one-byte zero pad after transfers whose length is a
/// multiple of 512. The CRC-32 is the standard zlib form (initial register all ones, final complement) over
/// the declared length with the CRC field zeroed, computed through <see cref="Crc32Ieee"/>.
/// <para>打包与解包 IpOverUsb 传输帧：9 字节头（长度、CRC-32、序号）、带 9 字节头的连续命令，以及传输长度是
/// 512 倍数时追加的一个零填充字节。CRC-32 为 zlib 标准形式（寄存器初值全 1、最终取反），对声明长度内、
/// CRC 字段置零的数据经 <see cref="Crc32Ieee"/> 计算。</para>
/// </summary>
internal static class IpOverUsbTransfer
{
    /// <summary>
    /// Packs a transfer for USB bulk OUT. One transfer carries the header and all commands; when the declared
    /// length is a multiple of 512 the returned buffer has one extra zero byte.
    /// <para>为 USB 批量 OUT 打包一条传输。一个传输承载头与全部命令；声明长度是 512 的倍数时返回的缓冲区
    /// 末尾追加一个零字节。</para>
    /// </summary>
    /// <param name="sequence">0 for an unreliable transfer, 1 to 255 for a reliable one. <para>0 表示不可靠传输，1 到 255 表示可靠传输。</para></param>
    /// <param name="commands">Commands to pack; their payloads must not be <see langword="null"/>. <para>要打包的命令；其负载不得为 <see langword="null"/>。</para></param>
    /// <returns>The wire bytes of the transfer. <para>传输的线上字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands"/> is <see langword="null"/>. <para><paramref name="commands"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">A command payload is <see langword="null"/> or the declared transfer length exceeds the 65535-byte limit. <para>某条命令负载为 <see langword="null"/>，或声明长度超过 65535 字节上限。</para></exception>
    public static byte[] PackTransfer(byte sequence, IReadOnlyList<IpOverUsbCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        var totalLength = IpOverUsbConstants.TransferHeaderSize;
        for (var index = 0; index < commands.Count; index++)
        {
            var payload = commands[index].Payload;
            if (payload is null)
            {
                throw new ArgumentException($"Command {index} has a null payload.", nameof(commands));
            }

            totalLength += IpOverUsbConstants.CommandHeaderSize + payload.Length;
            if (totalLength > IpOverUsbConstants.MaxTransferLength)
            {
                throw new ArgumentException(
                    $"The transfer exceeds the {IpOverUsbConstants.MaxTransferLength}-byte limit while packing command {index}.",
                    nameof(commands));
            }
        }

        var padded = totalLength % IpOverUsbConstants.PadAlignment == 0;
        var raw = new byte[padded ? totalLength + 1 : totalLength];
        var span = raw.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)totalLength);
        span[8] = sequence;

        var offset = IpOverUsbConstants.TransferHeaderSize;
        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];
            var commandLength = IpOverUsbConstants.CommandHeaderSize + command.Payload.Length;
            var destination = span[offset..];
            BinaryPrimitives.WriteUInt32LittleEndian(destination, (uint)commandLength);
            destination[4] = command.Command;
            BinaryPrimitives.WriteUInt32LittleEndian(destination[5..], command.Tag);
            command.Payload.CopyTo(destination[IpOverUsbConstants.CommandHeaderSize..]);
            offset += commandLength;
        }

        var crc = ComputeCrcWithZeroedField(span[..totalLength]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], crc);
        return raw;
    }

    /// <summary>
    /// Unpacks one complete transfer. Exactly the declared length plus the mandatory pad byte (when the length is a
    /// multiple of 512) must be supplied; truncated buffers, trailing bytes, non-zero pad bytes, bad CRCs, malformed
    /// lengths and commands crossing the transfer boundary are rejected.
    /// <para>解包一条完整传输。必须恰好提供声明长度，以及长度是 512 倍数时要求的填充字节；截断缓冲区、尾随字节、
    /// 非零填充字节、错误 CRC、非法长度与越过传输边界的命令都会被拒绝。</para>
    /// </summary>
    /// <param name="raw">Wire bytes of exactly one transfer. <para>恰好一条传输的线上字节。</para></param>
    /// <returns>The sequence and commands of the transfer. <para>该传输的序号与命令。</para></returns>
    /// <exception cref="InvalidDataException">The buffer is shorter than the header, the declared length is out of range, the buffer is truncated or has trailing bytes, the pad byte is non-zero, the CRC does not match, or a command header or command length is malformed. <para>缓冲区短于头、声明长度越界、缓冲区截断或含尾随字节、填充字节非零、CRC 不匹配，或命令头/命令长度非法。</para></exception>
    public static IpOverUsbTransferFrame UnpackTransfer(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < IpOverUsbConstants.TransferHeaderSize)
        {
            throw new InvalidDataException(
                $"An IpOverUsb transfer needs at least {IpOverUsbConstants.TransferHeaderSize} header bytes; {raw.Length} were supplied.");
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        if (declaredLength < IpOverUsbConstants.TransferHeaderSize)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer length {declaredLength} is smaller than the {IpOverUsbConstants.TransferHeaderSize}-byte header.");
        }

        if (declaredLength > IpOverUsbConstants.MaxTransferLength)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer length {declaredLength} exceeds the {IpOverUsbConstants.MaxTransferLength}-byte limit.");
        }

        var totalLength = (int)declaredLength;
        var wireLength = totalLength % IpOverUsbConstants.PadAlignment == 0 ? totalLength + 1 : totalLength;
        if (raw.Length < wireLength)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer declares {totalLength} bytes and needs {wireLength} wire bytes; only {raw.Length} were supplied (truncated).");
        }

        if (raw.Length > wireLength)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer declares {totalLength} bytes ({wireLength} wire bytes) but {raw.Length} bytes were supplied (trailing bytes).");
        }

        if (wireLength > totalLength && raw[totalLength] != IpOverUsbConstants.PadByte)
        {
            throw new InvalidDataException(
                $"The IpOverUsb pad byte after a {totalLength}-byte transfer must be 0x00; found 0x{raw[totalLength]:X2}.");
        }

        var declaredCrc = BinaryPrimitives.ReadUInt32LittleEndian(raw[4..]);
        var computedCrc = ComputeCrcWithZeroedField(raw[..totalLength]);
        if (computedCrc != declaredCrc)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer CRC-32 does not match: declared 0x{declaredCrc:X8}, computed 0x{computedCrc:X8}.");
        }

        return ParseCommands(raw, totalLength);
    }

    /// <summary>
    /// Unpacks one transfer received from the phone. The declared length drives the CRC and command walk; any bytes
    /// after the declared length are the phone's pad byte or bulk-read padding and are ignored, matching the reference
    /// receiver's <c>raw[:length]</c>. A declared length that is a multiple of 512 is accepted with or without the
    /// trailing pad byte.
    /// <para>解包从手机收到的一条传输。声明长度决定 CRC 与命令遍历；声明长度之后的字节视为手机的填充字节或批量读取
    /// 填充并忽略，与参考接收方的 <c>raw[:length]</c> 一致。声明长度为 512 的倍数时，无论是否带有尾随填充字节都能接受。</para>
    /// </summary>
    /// <param name="raw">Wire bytes of one received transfer, possibly followed by padding. <para>一条收到的传输线上字节，后面可能带有填充。</para></param>
    /// <returns>The sequence and commands of the transfer. <para>该传输的序号与命令。</para></returns>
    /// <exception cref="InvalidDataException">The buffer is shorter than the declared transfer, the declared length is out of range, the CRC does not match, or a command header or command length is malformed. <para>缓冲区短于声明的传输、声明长度越界、CRC 不匹配，或命令头/命令长度非法。</para></exception>
    public static IpOverUsbTransferFrame UnpackReceivedTransfer(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < IpOverUsbConstants.TransferHeaderSize)
        {
            throw new InvalidDataException(
                $"An IpOverUsb transfer needs at least {IpOverUsbConstants.TransferHeaderSize} header bytes; {raw.Length} were supplied.");
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        if (declaredLength < IpOverUsbConstants.TransferHeaderSize)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer length {declaredLength} is smaller than the {IpOverUsbConstants.TransferHeaderSize}-byte header.");
        }

        if (declaredLength > IpOverUsbConstants.MaxTransferLength)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer length {declaredLength} exceeds the {IpOverUsbConstants.MaxTransferLength}-byte limit.");
        }

        var totalLength = (int)declaredLength;
        if (raw.Length < totalLength)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer declares {totalLength} bytes; only {raw.Length} were supplied (truncated).");
        }

        var declaredCrc = BinaryPrimitives.ReadUInt32LittleEndian(raw[4..]);
        var computedCrc = ComputeCrcWithZeroedField(raw[..totalLength]);
        if (computedCrc != declaredCrc)
        {
            throw new InvalidDataException(
                $"The IpOverUsb transfer CRC-32 does not match: declared 0x{declaredCrc:X8}, computed 0x{computedCrc:X8}.");
        }

        return ParseCommands(raw, totalLength);
    }

    /// <summary>
    /// Walks the commands inside the declared transfer bytes. <para>遍历声明传输字节内的命令。</para>
    /// </summary>
    /// <param name="raw">The received bytes, at least <paramref name="totalLength"/> long. <para>收到的字节，至少长 <paramref name="totalLength"/>。</para></param>
    /// <param name="totalLength">The validated declared transfer length. <para>已校验的声明传输长度。</para></param>
    /// <returns>The sequence and commands of the transfer. <para>该传输的序号与命令。</para></returns>
    /// <exception cref="InvalidDataException">A command header or command length is malformed. <para>命令头或命令长度非法。</para></exception>
    private static IpOverUsbTransferFrame ParseCommands(ReadOnlySpan<byte> raw, int totalLength)
    {
        var commands = new List<IpOverUsbCommand>();
        var offset = IpOverUsbConstants.TransferHeaderSize;
        while (offset < totalLength)
        {
            var remaining = totalLength - offset;
            if (remaining < IpOverUsbConstants.CommandHeaderSize)
            {
                throw new InvalidDataException(
                    $"The IpOverUsb command at offset {offset} is truncated: {remaining} bytes remain, but its header needs {IpOverUsbConstants.CommandHeaderSize}.");
            }

            var declaredCommandLength = BinaryPrimitives.ReadUInt32LittleEndian(raw[offset..]);
            if (declaredCommandLength < IpOverUsbConstants.CommandHeaderSize)
            {
                throw new InvalidDataException(
                    $"The IpOverUsb command at offset {offset} declares length {declaredCommandLength}, smaller than the {IpOverUsbConstants.CommandHeaderSize}-byte command header.");
            }

            if (declaredCommandLength > (uint)remaining)
            {
                throw new InvalidDataException(
                    $"The IpOverUsb command at offset {offset} declares {declaredCommandLength} bytes, but only {remaining} remain in the transfer.");
            }

            var commandLength = (int)declaredCommandLength;
            var command = raw[offset + 4];
            var tag = BinaryPrimitives.ReadUInt32LittleEndian(raw[(offset + 5)..]);
            var payload = raw.Slice(offset + IpOverUsbConstants.CommandHeaderSize, commandLength - IpOverUsbConstants.CommandHeaderSize).ToArray();
            commands.Add(new IpOverUsbCommand(command, tag, payload));
            offset += commandLength;
        }

        return new IpOverUsbTransferFrame(raw[8], commands.ToArray());
    }

    /// <summary>
    /// Computes the transfer CRC-32 over the declared bytes with the CRC field at offset 4..8 replaced by four zero
    /// bytes, without copying the transfer.
    /// <para>在不复制传输的前提下，把偏移 4..8 的 CRC 字段视为四个零字节，对声明长度内的数据计算传输 CRC-32。</para>
    /// </summary>
    /// <param name="declared">The transfer bytes up to the declared length. <para>声明长度内的传输字节。</para></param>
    /// <returns>The standard CRC-32. <para>标准 CRC-32。</para></returns>
    private static uint ComputeCrcWithZeroedField(ReadOnlySpan<byte> declared)
    {
        var accumulator = new Crc32IeeeAccumulator();
        accumulator.Append(declared[..4]);
        ReadOnlySpan<byte> zeroField = [0, 0, 0, 0];
        accumulator.Append(zeroField);
        accumulator.Append(declared[8..]);
        return accumulator.GetCurrentHash();
    }
}
