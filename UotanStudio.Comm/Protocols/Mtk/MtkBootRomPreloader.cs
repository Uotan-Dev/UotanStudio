using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Firmware.Formats.Mtk;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>
/// Reads the preloader image the Boot ROM keeps at <c>0x200000</c> through the read-only READ32 command and
/// extracts its EMI parameters.
/// <para>通过只读 READ32 命令读取 Boot ROM 保存在 <c>0x200000</c> 的 preloader 镜像，并从中提取 EMI 参数。</para>
/// </summary>
/// <remarks>
/// Only read exchanges are issued: this type never writes memory, jumps, resets or attempts authentication.
/// The MMM header length field bounds the recovered image to at most 16 MiB, and the image is read in 64 KiB
/// blocks whose exchanges each stay within <see cref="MtkDaMemoryAccess.MaximumWordLoopReadBytes"/>.
/// The method requires the observed USB classification to be <see cref="MtkUsbMode.BootRom"/> and rejects any other session before reading; see <see cref="MtkBootRomPreloader.IsBootRom"/>.
/// <para>此处只发出读取交换：绝不写入内存、跳转、复位或尝试认证。MMM 头部的长度字段把已恢复镜像限制在最多
/// 16 MiB，并按 64 KiB 分块读取，每次交换都保持在 <see cref="MtkDaMemoryAccess.MaximumWordLoopReadBytes"/> 内。
/// 方法要求已观测的 USB 分类为 <see cref="MtkUsbMode.BootRom"/>，并在读取前拒绝任何其他会话；参见
/// <see cref="MtkBootRomPreloader.IsBootRom"/>。</para>
/// At the declared 16 MiB ceiling the first block plus continuation blocks require up to 4096 4 KiB exchanges, each bounded by the session transfer timeout; the caller cancellation token is observed between exchanges.
/// <para>在声明的 16 MiB 上限下，首块与续块最多需要 4096 次 4 KiB 交换，每次受会话传输超时约束；调用方的取消令牌在交换之间被观察。</para>
/// </remarks>
public static class MtkBootRomPreloader
{
    internal const uint LoadAddress = 0x0020_0000;

    internal const int ReadBlockBytes = 0x10000;

    internal const int MinimumImageLength = 0x100;

    internal const int MaximumImageLength = 16 * 1024 * 1024;

    private const int HeaderLengthFieldOffset = 0x20;
    private const int HeaderReadBytes = HeaderLengthFieldOffset + sizeof(uint);
    private static readonly byte[] MmmMagic = [0x4D, 0x4D, 0x4D, 0x01, 0x38, 0x00, 0x00, 0x00];

    /// <summary>Reports whether the session's observed USB classification is Boot ROM, falling back to the
    /// transport's USB descriptors when no classification was recorded.
    /// <para>报告会话已记录的 USB 分类是否为 Boot ROM；未记录分类时回退到传输的 USB 描述符。</para></summary>
    /// <param name="session">The session to inspect. <para>要检查的会话。</para></param>
    /// <returns><see langword="true"/> only when the classification is positively Boot ROM.
    /// <para>仅当分类确定为 Boot ROM 时为 <see langword="true"/>。</para></returns>
    internal static bool IsBootRom(MtkSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.DiscoveredUsbMode is { } classification)
        {
            return classification.Mode == MtkUsbMode.BootRom;
        }

        return session.Transport.TryGetUsbSession(out var usb)
            && MtkModeClassifier.Classify(usb.DeviceInfo).Mode == MtkUsbMode.BootRom;
    }

    /// <summary>Locates the MMM header and its declared image length inside the first 64 KiB block.
    /// <para>在首个 64 KiB 分块中定位 MMM 头部及其声明的镜像长度。</para></summary>
    /// <param name="firstBlock">The block read from <see cref="LoadAddress"/>.
    /// <para>从 <see cref="LoadAddress"/> 读取的分块。</para></param>
    /// <returns>The header offset inside the block and the declared image length.
    /// <para>头部在分块内的偏移与声明的镜像长度。</para></returns>
    /// <exception cref="InvalidDataException">The block has no MMM header, the header lacks its length field, or the declared length is outside the supported bounds.
    /// <para>分块不含 MMM 头部、头部缺少长度字段，或声明长度超出支持边界。</para></exception>
    internal static (int HeaderOffset, int ImageLength) ParseImageHeader(ReadOnlySpan<byte> firstBlock)
    {
        var headerOffset = firstBlock.IndexOf(MmmMagic);
        if (headerOffset < 0)
        {
            throw new InvalidDataException(
                $"The first {ReadBlockBytes / 1024} KiB read from the Boot ROM at 0x{LoadAddress:X8} contains no MMM preloader header.");
        }

        if (headerOffset > firstBlock.Length - HeaderReadBytes)
        {
            throw new InvalidDataException(
                "The MMM preloader header starts too close to the end of the 64 KiB Boot ROM block to carry its image length field.");
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(
            firstBlock.Slice(headerOffset + HeaderLengthFieldOffset, sizeof(uint)));
        if (declaredLength < MinimumImageLength || declaredLength > MaximumImageLength)
        {
            throw new InvalidDataException(
                $"The MMM preloader header declares an unsupported image length 0x{declaredLength:X}; " +
                $"supported lengths are 0x{MinimumImageLength:X} through 0x{MaximumImageLength:X}.");
        }

        return (headerOffset, (int)declaredLength);
    }

    /// <summary>Reads the MMM preloader image from the Boot ROM and extracts its EMI parameters.
    /// <para>从 Boot ROM 读取 MMM preloader 镜像并提取其 EMI 参数。</para></summary>
    /// <param name="session">A session in the preloader command stage whose transport is connected.
    /// <para>处于 preloader 命令阶段且传输已连接的会话。</para></param>
    /// <param name="cancellationToken">The operation cancellation token. <para>操作取消令牌。</para></param>
    /// <returns>The recovered preloader bytes and the extracted EMI parameters.
    /// <para>已恢复的 preloader 字节与提取出的 EMI 参数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage or its observed USB classification is not Boot ROM, so no byte was sent.
    /// <para>会话不处于 preloader 命令阶段，或其已观测的 USB 分类不是 Boot ROM，因此未发送任何字节。</para></exception>
    /// <exception cref="InvalidDataException">The first block has no valid MMM header, the declared length is outside the supported bounds, the image leaves the 32-bit address space, or no supported EMI payload can be extracted.
    /// <para>首个分块没有有效 MMM 头部、声明长度超出支持边界、镜像越出 32 位地址空间，或无法提取受支持的 EMI 负载。</para></exception>
    /// <exception cref="MtkProtocolException">A read exchange was refused, malformed or short; the session faults.
    /// <para>某次读取交换被拒绝、格式错误或过短；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at any cooperative point.
    /// <para>调用方在任一协作点取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session is disposed. <para>会话已被释放。</para></exception>
    public static async Task<MtkBootRomPreloaderImage> ReadAsync(MtkSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsBootRom(session))
        {
            throw new InvalidOperationException(
                "Boot ROM preloader recovery requires a session whose observed USB classification is positively Boot ROM; no byte was sent.");
        }

        var first = await session.ReadBootRomMemoryAsync(LoadAddress, ReadBlockBytes, cancellationToken)
            .ConfigureAwait(false);
        var (headerOffset, imageLength) = ParseImageHeader(first);
        var end = checked(headerOffset + imageLength);
        if ((ulong)LoadAddress + (ulong)end > 0x1_0000_0000UL)
        {
            throw new InvalidDataException("The MMM preloader image leaves the 32-bit Boot ROM address space.");
        }

        var alignedEnd = (end + 3) & ~3;
        var region = new byte[alignedEnd];
        first.AsSpan(0, Math.Min(first.Length, region.Length)).CopyTo(region);
        for (var offset = first.Length; offset < alignedEnd; offset += ReadBlockBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = Math.Min(ReadBlockBytes, alignedEnd - offset);
            var block = await session.ReadBootRomMemoryAsync(checked(LoadAddress + (uint)offset), chunk,
                cancellationToken).ConfigureAwait(false);
            block.CopyTo(region, offset);
        }

        var preloader = region.AsSpan(headerOffset, imageLength).ToArray();
        return new MtkBootRomPreloaderImage(preloader, ExtractEmi(preloader, cancellationToken));
    }

    /// <summary>Extracts EMI parameters from a recovered preloader image, trying the BootloaderInfo layout first
    /// and the BinaryParameters layout second.
    /// <para>从已恢复的 preloader 镜像提取 EMI 参数，先尝试 BootloaderInfo 布局，再尝试 BinaryParameters 布局。</para></summary>
    /// <param name="preloader">The preloader image beginning at its MMM header.
    /// <para>从 MMM 头部开始的 preloader 镜像。</para></param>
    /// <param name="cancellationToken">The operation cancellation token. <para>操作取消令牌。</para></param>
    /// <returns>The extracted EMI parameters. <para>提取出的 EMI 参数。</para></returns>
    /// <exception cref="InvalidDataException">Neither layout yields a supported EMI payload.
    /// <para>两种布局都无法提取受支持的 EMI 负载。</para></exception>
    internal static MtkEmiParameters ExtractEmi(byte[] preloader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preloader);
        using var stream = new MemoryStream(preloader, writable: false);
        try
        {
            return MtkEmiReader.ReadPreloader(stream, 0, MtkEmiPayloadLayout.BootloaderInfo, cancellationToken);
        }
        catch (InvalidDataException)
        {
        }

        stream.Position = 0;
        try
        {
            return MtkEmiReader.ReadPreloader(stream, 0, MtkEmiPayloadLayout.BinaryParameters, cancellationToken);
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                "The preloader recovered from the Boot ROM contains no supported EMI parameters.", error);
        }
    }
}

/// <summary>The preloader image recovered from the Boot ROM and the EMI parameters extracted from it.
/// <para>从 Boot ROM 恢复出的 preloader 镜像以及从中提取的 EMI 参数。</para></summary>
/// <param name="Preloader">The recovered image bytes beginning at the MMM header.
/// <para>从 MMM 头部开始的已恢复镜像字节。</para></param>
/// <param name="Emi">The bounded EMI parameters extracted with the BootloaderInfo layout first and the
/// BinaryParameters layout second. <para>先按 BootloaderInfo 布局、再按 BinaryParameters 布局提取出的有界 EMI 参数。</para></param>
public sealed record MtkBootRomPreloaderImage(byte[] Preloader, MtkEmiParameters Emi);