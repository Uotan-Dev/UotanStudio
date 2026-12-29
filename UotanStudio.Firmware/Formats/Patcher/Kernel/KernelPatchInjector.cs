using System.Buffers.Binary;
using System.Text;

using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Firmware.Formats.Patcher.Kernel;

internal static class KernelPatchInjector
{
    private const int PageAlignment = 0x1000;
    private const int SetupOffset = 0x40;
    private const int SetupKimgSize = SetupOffset + 0x08;
    private const int SetupKpimgSize = SetupOffset + 0x10;
    private const int SetupKernelSize = SetupOffset + 0x18;
    private const int SetupPageShift = SetupOffset + 0x20;
    private const int SetupImageOffset = SetupOffset + 0x28;
    private const int SetupStartOffset = SetupOffset + 0x30;
    private const int SetupExtraSize = SetupOffset + 0x38;
    private const int SetupHeaderBackup = SetupOffset + 0xA0;
    private const int SetupSuperKey = SetupOffset + 0xA8;
    private const int SetupRootSuperKey = SetupOffset + 0xE8;
    private const int ExtraItemSentinelSize = 0x80;

    /// <summary>Appends <c>kpimg</c> to the kernel image and redirects the entry point to its trampoline.
    /// <para>把 <c>kpimg</c> 追加到内核镜像末尾并将入口重定向至跳板。</para></summary>
    /// <param name="kernel">Original Android arm64 kernel image.<para>原始 Android arm64 Image 内核字节。</para></param>
    /// <param name="kpimg">Patch image bytes.<para>补丁镜像字节。</para></param>
    /// <param name="superKey">Superkey for generating the Supervisor/root key.<para>用于生成 Supervisor/root 密钥的超级密码。</para></param>
    /// <returns>Combined kernel image bytes.<para>组合后的补丁内核镜像字节。</para></returns>
    /// <exception cref="InvalidDataException">The kernel is too small, lacks kallsyms, is already patched, or the patch image is invalid.<para>内核过小、缺少 kallsyms、已被补丁或 kpimg 无效时抛出。</para></exception>
    /// <exception cref="NotSupportedException">The patch architecture or kernel format is unsupported.<para>kpimg 目标架构或内核格式不受支持时抛出。</para></exception>
    /// <remarks>
    /// The in-memory image_size can exceed the bytes actually present, so it is used only as an in-file prefix; kernel_size mirrors the arm64 Image header field rather than the trimmed prefix, and start_offset is an address-space value where the tail alignment wins once extra items push the file past it.
    /// <para>image_size 描述内存中的镜像大小，可能超过引导镜像实际存在的字节数，故只用于文件内前缀；kernel_size 与 arm64 Image 头部同字段一致，而不采用裁剪后的文件前缀；start_offset 是地址空间值，指向取整后 kernel_size 之后的内核区结尾，当末尾附加项把文件推过该点时以末尾对齐为准。</para>
    /// </remarks>
    public static byte[] Patch(ReadOnlySpan<byte> kernel, ReadOnlySpan<byte> kpimg, string superKey)
    {
        if (kernel.Length < 0x40) throw ErrorCodeTag.Tag(new InvalidDataException("Kernel image is too small for APatch."), FirmwareErrorCodes.SignatureInvalid);
        if (!HasKallsyms(kernel))
            throw ErrorCodeTag.Tag(new InvalidDataException("APatch requires CONFIG_KALLSYMS=y in the kernel."), FirmwareErrorCodes.SignatureInvalid);
        if (kernel.IndexOf("KP1158"u8) >= 0)
            throw ErrorCodeTag.Tag(new InvalidDataException("The kernel already contains a KernelPatch image; start from the original kernel."), FirmwareErrorCodes.SignatureInvalid);
        if (kpimg.Length < 0x1000 || !kpimg[..6].SequenceEqual("KP1158"u8))
            throw ErrorCodeTag.Tag(new InvalidDataException("The selected APatch package does not contain a valid kpimg."), FirmwareErrorCodes.SignatureInvalid);
        var kpConfig = BinaryPrimitives.ReadUInt64LittleEndian(kpimg[0x10..]);
        if ((kpConfig & 0x4) != 0)
            throw ErrorCodeTag.Tag(new NotSupportedException("The selected APatch kpimg targets x86_64, while this kernel is arm64."), FirmwareErrorCodes.SignatureInvalid);

        var entryOffset = kernel[..2].SequenceEqual("MZ"u8) ? 4 : 0;
        if (!Arm64ImageHeader.TryParse(kernel, out var header) || !IsBranchInstruction(kernel, entryOffset))
            throw ErrorCodeTag.Tag(new NotSupportedException("APatch currently supports Android arm64 Image kernels only."), FirmwareErrorCodes.SignatureInvalid);
        var imageSize = header.ImageSize;
        var pageShift = header.PageSizeShift;

        var originalLength = imageSize is > 0 and <= int.MaxValue && imageSize <= (ulong)kernel.Length
            ? (int)imageSize : kernel.Length;
        if (originalLength < 0x40)
            throw ErrorCodeTag.Tag(new InvalidDataException("The arm64 kernel image is too small."), FirmwareErrorCodes.SignatureInvalid);
        var alignedKernelLength = Align(originalLength, PageAlignment);
        var alignedKpimgLength = Align(kpimg.Length, 0x10);
        var output = new byte[checked(alignedKernelLength + alignedKpimgLength + ExtraItemSentinelSize)];
        kernel[..originalLength].CopyTo(output);
        kpimg.CopyTo(output.AsSpan(alignedKernelLength));

        var preset = output.AsSpan(alignedKernelLength, alignedKpimgLength);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupKimgSize..], originalLength);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupKpimgSize..], alignedKpimgLength);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupKernelSize..], (long)imageSize);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupPageShift..], pageShift);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupImageOffset..], alignedKernelLength);
        var startOffset = Align64(imageSize, PageAlignment);
        var outAllLength = checked(alignedKernelLength + alignedKpimgLength + ExtraItemSentinelSize);
        if (outAllLength > startOffset) startOffset = Align(outAllLength, PageAlignment);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupStartOffset..], startOffset);
        BinaryPrimitives.WriteInt64LittleEndian(preset[SetupExtraSize..], ExtraItemSentinelSize);
        kernel[..Math.Min(8, kernel.Length)].CopyTo(preset[SetupHeaderBackup..]);
        var keyBytes = Encoding.UTF8.GetBytes(superKey);
        if (keyBytes.Length is 0 or >= 0x40) throw ErrorCodeTag.Tag(new InvalidDataException("APatch SuperKey is too long."), FirmwareErrorCodes.SignatureInvalid);
        if (superKey.Equals("su", StringComparison.Ordinal))
        {
            keyBytes.CopyTo(preset[SetupSuperKey..]);
            preset[SetupSuperKey + keyBytes.Length] = 0;
        }
        else
        {
            Sha256.ComputeHash(keyBytes).CopyTo(preset[SetupRootSuperKey..]);
            preset[SetupSuperKey..(SetupSuperKey + 0x40)].Clear();
        }

        var target = checked(alignedKernelLength + PageAlignment);
        var branch = EncodeBranch(entryOffset, target);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(entryOffset, 4), branch);
        return output;
    }

    private static bool IsBranchInstruction(ReadOnlySpan<byte> kernel, int offset)
        => (BinaryPrimitives.ReadUInt32LittleEndian(kernel[offset..]) & 0xfc000000) == 0x14000000;

    private static uint EncodeBranch(int from, int to)
    {
        var delta = (long)to - from;
        if ((delta & 3) != 0 || delta < -(128L * 1024 * 1024) || delta >= 128L * 1024 * 1024)
            throw ErrorCodeTag.Tag(new InvalidDataException("KernelPatch trampoline is outside the arm64 branch range."), FirmwareErrorCodes.SignatureInvalid);
        return 0x14000000u | ((uint)(delta >> 2) & 0x03ffffffu);
    }

    private static int Align(int value, int alignment) => checked((value + alignment - 1) / alignment * alignment);

    private static long Align64(ulong value, int alignment) => checked(((long)((value + (ulong)alignment - 1) / (ulong)alignment)) * alignment);

    /// <summary>
    /// Reports whether the kernel advertises CONFIG_KALLSYMS, either as plaintext bytes or inside the gzip payload framed by the IKCFG_ST and IKCFG_ED markers.
    /// <para>判断内核是否声明 CONFIG_KALLSYMS，既接受明文匹配，也解压 IKCFG_ST 与 IKCFG_ED 标记包裹的 gzip 配置块后判断。</para>
    /// </summary>
    /// <param name="kernel">Kernel image bytes to inspect.<para>待检测的内核镜像字节。</para></param>
    /// <returns>True if the kernel or decompressed IKCFG contains CONFIG_KALLSYMS=y.<para>内核明文或解压后的 IKCFG 配置块中存在 CONFIG_KALLSYMS=y 时为 true。</para></returns>
    /// <remarks>
    /// The payload is decoded through CompressionService.CreateDecompressionStream, the compression stream entry point. A malformed gzip stream surfaces either as an InvalidDataException from the reader or as a CompressionException when the codec fails, and both simply mean the kernel carries no usable IKCFG config, so they are reported as false instead of propagating.
    /// <para>该数据块经由压缩流入口 CompressionService.CreateDecompressionStream 解码。损坏的 gzip 流会以读取器抛出的 InvalidDataException 或编解码失败时抛出的 CompressionException 呈现，两者都说明内核没有可用的 IKCFG 配置，因此返回 false 而不是继续向上抛出。</para>
    /// </remarks>
    internal static bool HasKallsyms(ReadOnlySpan<byte> kernel)
    {
        if (kernel.IndexOf("CONFIG_KALLSYMS=y"u8) >= 0) return true;
        var start = kernel.IndexOf("IKCFG_ST"u8);
        if (start < 0) return false;
        start += "IKCFG_ST"u8.Length;
        var endRelative = kernel[start..].IndexOf("IKCFG_ED"u8);
        if (endRelative <= 0) return false;
        try
        {
            using var input = new MemoryStream(kernel.Slice(start, endRelative).ToArray(), writable: false);
            using var gzip = CompressionService.CreateDecompressionStream(input, CompressionFormat.Gzip);
            using var config = new MemoryStream();
            gzip.CopyTo(config);
            return config.GetBuffer().AsSpan(0, checked((int)config.Length)).IndexOf("CONFIG_KALLSYMS=y"u8) >= 0;
        }
        catch (InvalidDataException) { return false; }
        catch (CompressionException) { return false; }
    }
}