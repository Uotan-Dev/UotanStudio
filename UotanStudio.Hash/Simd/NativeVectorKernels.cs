using System.Runtime.InteropServices;

namespace UotanStudio.Hash.Simd;

/// <summary>
/// Publishes the hand-written LoongArch64 LSX/LASX, RiscV64 RVV and RiscV64 Zbc machine-code kernels into executable
/// memory and exposes them as function pointers; the sources live in <c>Simd/Native/loongarch64.S</c>,
/// <c>Simd/Native/riscv64.S</c> and <c>Simd/Native/riscv64_zbc.S</c>.
/// <para>把手写的 LoongArch64 LSX/LASX 与 RiscV64 RVV 机器码内核发布到可执行内存并以函数指针暴露；
/// 汇编源位于 <c>Simd/Native/loongarch64.S</c>、<c>Simd/Native/riscv64.S</c> 与
/// <c>Simd/Native/riscv64_zbc.S</c>。</para>
/// </summary>
/// <remarks>
/// .NET has no JIT vector backend on LoongArch64 and RiscV64, so the managed intrinsics fall back to scalar loops
/// there. These kernels close that gap by executing real vector instructions assembled from the <c>Simd/Native</c>
/// sources: the byte arrays below are the exact <c>.text</c> of those files, published through
/// <see cref="ExecutableCodePage"/> and invoked via blittable function pointers. Every routine is a leaf function with
/// no literal pools or absolute addresses, so
/// the bytes are position independent. Activation runs once: hardware capabilities are read via
/// <see cref="NativeCpuFeatures"/>, the kernels are emitted, and a deterministic self-test compares each native
/// kernel against the local scalar implementation; any failure leaves the pointers unset and dispatch stays on
/// the scalar software kernels. The LoongArch kernels require naturally aligned pointers and whole-block lengths, which the
/// managed callers guarantee; the RISC-V RVV kernels accept any length and element-aligned pointers, and the Zbc
/// Rockchip CRC kernel requires an eight-byte-aligned buffer and a length multiple of eight, which its managed caller
/// guarantees by peeling the head and tail.
/// <para>.NET 在 LoongArch64 与 RiscV64 上没有 JIT 向量后端，托管 intrinsic 在那里退化为标量循环。这些内核通过
/// 执行由 <c>Simd/Native</c> 源汇编出的真实向量指令补上缺口：下方字节数组是这些汇编文件的确切 <c>.text</c>，
/// 经 <see cref="ExecutableCodePage"/> 发布并通过无混编函数指针调用。
/// 每个例程都是无字面池、无绝对地址的叶子函数，字节与位置无关。激活只执行一次：经 <see cref="NativeCpuFeatures"/>
/// 读取硬件能力、发射内核，再以确定性自测把每个原生内核与本地标量实现比对；任何失败都保持指针为空，分派继续走
/// 标量软件内核。LoongArch 内核要求自然对齐的指针与整块长度，由托管调用方保证；RISC-V RVV 内核接受任意长度与
/// 元素对齐的指针，Zbc Rockchip CRC 内核要求八字节对齐的缓冲区与八的倍数长度，其托管调用方通过剥离头尾保证。</para>
/// </remarks>
internal static unsafe class NativeVectorKernels
{
    private const int RiscVXorOffset = 0;
    private const int RiscVXorConstantOffset = 32;
    private const int RiscVSumOffset = 66;
    private const int RiscVXorFoldOffset = 136;
    private const int RiscVSumWords32Offset = 190;
    private const int RiscVAddBytesOffset = 240;
    private const int RiscVSubBytesOffset = 272;
    private const int RiscVAdler32Offset = 304;
    private const int RiscVGfMulXorOffset = 456;

    private const int LoongArchXor256Offset = 0;
    private const int LoongArchXorConstant256Offset = 44;
    private const int LoongArchSum256Offset = 84;
    private const int LoongArchXorFold256Offset = 304;
    private const int LoongArchXor128Offset = 496;
    private const int LoongArchXorConstant128Offset = 540;
    private const int LoongArchSum128Offset = 580;
    private const int LoongArchXorFold128Offset = 736;
    private const int LoongArchExtraSumWords32WideOffset = 0;
    private const int LoongArchExtraSumWords32NarrowOffset = 96;
    private const int LoongArchExtraAddWideOffset = 160;
    private const int LoongArchExtraSubWideOffset = 204;
    private const int LoongArchExtraAddNarrowOffset = 248;
    private const int LoongArchExtraSubNarrowOffset = 292;
    private const int LoongArchExtraAdlerWideOffset = 336;
    private const int LoongArchExtraAdlerNarrowOffset = 624;
    private const int LoongArchExtraGfWideOffset = 944;
    private const int LoongArchExtraGfNarrowOffset = 1028;

    /// <summary>The <c>.text</c> of <c>Simd/Native/riscv64.S</c> up to the last production kernel.
    /// <para><c>Simd/Native/riscv64.S</c> 到最后一个生产内核为止的 <c>.text</c>。</para></summary>
    private static readonly byte[] RiscVMachineCode =
    [
        0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02, 0x57, 0x00, 0x04, 0x2e,
        0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40, 0x75, 0xf2, 0x82, 0x80,
        0xd7, 0x7e, 0x30, 0x0c, 0x57, 0xcc, 0x05, 0x5e, 0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02,
        0x57, 0x00, 0x0c, 0x2e, 0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x33, 0x06, 0x56, 0x40, 0x6d, 0xf6,
        0x82, 0x80, 0xd7, 0x7e, 0x30, 0x0d, 0x57, 0x38, 0x00, 0x5e, 0xd7, 0xf2, 0x15, 0x0c, 0x07, 0x00,
        0x05, 0x02, 0x57, 0x32, 0x00, 0x5e, 0x57, 0x24, 0x02, 0xc2, 0xd7, 0xfe, 0xa2, 0x0c, 0x57, 0x36,
        0x00, 0x5e, 0x57, 0x2c, 0x86, 0xc2, 0xd7, 0xfe, 0x32, 0x0d, 0x57, 0x08, 0x0c, 0x03, 0x16, 0x95,
        0xb3, 0x85, 0x55, 0x40, 0xf9, 0xf9, 0xd7, 0x7e, 0x30, 0x0d, 0x57, 0x3c, 0x00, 0x5e, 0x57, 0x20,
        0x0c, 0x03, 0x57, 0x25, 0x00, 0x42, 0x82, 0x80, 0xd7, 0x7e, 0xb0, 0x0c, 0x57, 0x38, 0x00, 0x5e,
        0xd7, 0xf2, 0xb5, 0x0c, 0x07, 0x50, 0x05, 0x02, 0x57, 0x08, 0x00, 0x2f, 0x13, 0x9e, 0x12, 0x00,
        0x72, 0x95, 0xb3, 0x85, 0x55, 0x40, 0xed, 0xf5, 0xd7, 0x7e, 0x80, 0x0c, 0x57, 0x3c, 0x00, 0x5e,
        0xd7, 0x7e, 0xb0, 0x0c, 0x57, 0x20, 0x0c, 0x0f, 0x57, 0x25, 0x00, 0x42, 0x82, 0x80, 0xd7, 0x7e,
        0x00, 0x0d, 0x57, 0x34, 0x00, 0x5e, 0xd7, 0xf2, 0x05, 0x0d, 0x07, 0x60, 0x05, 0x02, 0x57, 0x04,
        0x80, 0x02, 0x13, 0x9e, 0x22, 0x00, 0x72, 0x95, 0xb3, 0x85, 0x55, 0x40, 0xed, 0xf5, 0xd7, 0x7e,
        0x00, 0x0d, 0x57, 0x38, 0x00, 0x5e, 0x57, 0x20, 0x88, 0x02, 0x57, 0x25, 0x00, 0x42, 0x82, 0x80,
        0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02, 0x57, 0x00, 0x04, 0x02,
        0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40, 0x75, 0xf2, 0x82, 0x80,
        0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02, 0x57, 0x00, 0x04, 0x0a,
        0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40, 0x75, 0xf2, 0x82, 0x80,
        0xd7, 0x7e, 0xa0, 0x0c, 0x57, 0x36, 0x00, 0x5e, 0xc9, 0xc5, 0x13, 0x0f, 0x00, 0x02, 0xd7, 0x72,
        0x1f, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x57, 0x62, 0x00, 0xc2, 0xd7, 0x7e, 0xaf, 0x0c, 0x57, 0x34,
        0x00, 0x5e, 0x85, 0x4f, 0x57, 0x08, 0x46, 0xc6, 0xd7, 0x7e, 0x00, 0x0d, 0x57, 0x23, 0x00, 0x43,
        0xd7, 0x7e, 0xaf, 0x0c, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34,
        0x00, 0x5e, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34, 0x00, 0x5e,
        0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34, 0x00, 0x5e, 0x57, 0xc4,
        0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34, 0x00, 0x5e, 0x57, 0xc4, 0x4f, 0x3a,
        0x57, 0x02, 0x44, 0x02, 0x57, 0x08, 0x46, 0xc6, 0xd7, 0x7e, 0x00, 0x0d, 0xd7, 0x23, 0x00, 0x43,
        0x13, 0x1e, 0x56, 0x00, 0x1e, 0x9e, 0xf2, 0x96, 0x1a, 0x96, 0x13, 0x05, 0x05, 0x02, 0x81, 0x15,
        0xbd, 0xfd, 0x10, 0xc3, 0x54, 0xc3, 0x82, 0x80, 0x31, 0xc3, 0x41, 0x4f, 0xd7, 0x7e, 0x0f, 0x0c,
        0x07, 0x08, 0x06, 0x02, 0x87, 0x88, 0x06, 0x02, 0xbd, 0x4f, 0xd7, 0x72, 0x07, 0x0c, 0x07, 0x80,
        0x05, 0x02, 0xd7, 0xc0, 0x0f, 0x26, 0x57, 0x31, 0x02, 0xa2, 0xd7, 0x81, 0x00, 0x33, 0x57, 0x02,
        0x11, 0x33, 0xd7, 0x01, 0x32, 0x2e, 0x07, 0x04, 0x05, 0x02, 0xd7, 0x01, 0x34, 0x2e, 0xa7, 0x01,
        0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x07, 0x57, 0x40, 0x61, 0xfb, 0x82, 0x80,
    ];

    /// <summary>The <c>.text</c> of <c>Simd/Native/loongarch64.S</c> up to the last production kernel.
    /// <para><c>Simd/Native/loongarch64.S</c> 到最后一个生产内核为止的 <c>.text</c>。</para></summary>
    private static readonly byte[] LoongArchMachineCode =
    [
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c,
        0x00, 0x04, 0x27, 0x75, 0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02,
        0xc6, 0x80, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0xa3, 0x00, 0x9f, 0x76,
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x1c, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0x00, 0x0c, 0x27, 0x75,
        0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xc6, 0x80, 0xff, 0x02, 0xff, 0xe7, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x18, 0x00, 0x9f, 0x76, 0x08, 0x08, 0x9f, 0x76, 0x09, 0x08, 0x9f, 0x76,
        0x0a, 0x08, 0x9f, 0x76, 0x0b, 0x08, 0x9f, 0x76, 0x14, 0x80, 0xc0, 0x02, 0xb4, 0x3c, 0x00, 0x68,
        0x80, 0x00, 0x80, 0x2c, 0x02, 0x03, 0x1a, 0x75, 0x03, 0x03, 0x1c, 0x75, 0x04, 0x8b, 0x1a, 0x75,
        0x05, 0x8b, 0x1c, 0x75, 0x06, 0x8f, 0x1a, 0x75, 0x07, 0x8f, 0x1c, 0x75, 0x08, 0x11, 0x0b, 0x74,
        0x29, 0x15, 0x0b, 0x74, 0x4a, 0x19, 0x0b, 0x74, 0x6b, 0x1d, 0x0b, 0x74, 0x84, 0x80, 0xc0, 0x02,
        0xa5, 0x80, 0xff, 0x02, 0xff, 0xc7, 0xff, 0x53, 0x08, 0x29, 0x0b, 0x74, 0x29, 0x2d, 0x0b, 0x74,
        0x0c, 0xc1, 0xef, 0x76, 0x0d, 0xc5, 0xef, 0x76, 0x0e, 0xc9, 0xef, 0x76, 0x0f, 0xcd, 0xef, 0x76,
        0x10, 0xd1, 0xef, 0x76, 0x11, 0xd5, 0xef, 0x76, 0x12, 0xd9, 0xef, 0x76, 0x13, 0xdd, 0xef, 0x76,
        0x84, 0xb5, 0x10, 0x00, 0x84, 0xb8, 0x10, 0x00, 0x84, 0xbc, 0x10, 0x00, 0x84, 0xc0, 0x10, 0x00,
        0x84, 0xc4, 0x10, 0x00, 0x84, 0xc8, 0x10, 0x00, 0x84, 0xcc, 0x10, 0x00, 0x2c, 0xc1, 0xef, 0x76,
        0x2d, 0xc5, 0xef, 0x76, 0x2e, 0xc9, 0xef, 0x76, 0x2f, 0xcd, 0xef, 0x76, 0x30, 0xd1, 0xef, 0x76,
        0x31, 0xd5, 0xef, 0x76, 0x32, 0xd9, 0xef, 0x76, 0x33, 0xdd, 0xef, 0x76, 0x84, 0xb0, 0x10, 0x00,
        0x84, 0xb4, 0x10, 0x00, 0x84, 0xb8, 0x10, 0x00, 0x84, 0xbc, 0x10, 0x00, 0x84, 0xc0, 0x10, 0x00,
        0x84, 0xc4, 0x10, 0x00, 0x84, 0xc8, 0x10, 0x00, 0x84, 0xcc, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x04, 0x04, 0x9f, 0x76, 0x14, 0x40, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c,
        0x84, 0x00, 0x27, 0x75, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0xc0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x8c, 0xc0, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0xa4, 0xb9, 0x15, 0x00,
        0x8c, 0xc4, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xc8, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xcc, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xd0, 0xef, 0x76,
        0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00,
        0x8c, 0xd4, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xd8, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xdc, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c, 0xa1, 0x00, 0x00, 0x2c,
        0x00, 0x04, 0x27, 0x71, 0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02,
        0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0xa3, 0x00, 0x9f, 0x72,
        0x14, 0x40, 0xc0, 0x02, 0xd4, 0x1c, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c, 0x00, 0x0c, 0x27, 0x71,
        0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xe7, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x18, 0x00, 0x9f, 0x72, 0x08, 0x08, 0x9f, 0x72, 0x09, 0x08, 0x9f, 0x72,
        0x0a, 0x08, 0x9f, 0x72, 0x0b, 0x08, 0x9f, 0x72, 0x14, 0x40, 0xc0, 0x02, 0xb4, 0x3c, 0x00, 0x68,
        0x80, 0x00, 0x00, 0x2c, 0x02, 0x03, 0x1a, 0x71, 0x03, 0x03, 0x1c, 0x71, 0x04, 0x8b, 0x1a, 0x71,
        0x05, 0x8b, 0x1c, 0x71, 0x06, 0x8f, 0x1a, 0x71, 0x07, 0x8f, 0x1c, 0x71, 0x08, 0x11, 0x0b, 0x70,
        0x29, 0x15, 0x0b, 0x70, 0x4a, 0x19, 0x0b, 0x70, 0x6b, 0x1d, 0x0b, 0x70, 0x84, 0x40, 0xc0, 0x02,
        0xa5, 0xc0, 0xff, 0x02, 0xff, 0xc7, 0xff, 0x53, 0x08, 0x29, 0x0b, 0x70, 0x29, 0x2d, 0x0b, 0x70,
        0x0c, 0xe1, 0xef, 0x72, 0x0d, 0xe5, 0xef, 0x72, 0x0e, 0xe9, 0xef, 0x72, 0x0f, 0xed, 0xef, 0x72,
        0x84, 0xb5, 0x10, 0x00, 0x84, 0xb8, 0x10, 0x00, 0x84, 0xbc, 0x10, 0x00, 0x2c, 0xe1, 0xef, 0x72,
        0x2d, 0xe5, 0xef, 0x72, 0x2e, 0xe9, 0xef, 0x72, 0x2f, 0xed, 0xef, 0x72, 0x84, 0xb0, 0x10, 0x00,
        0x84, 0xb4, 0x10, 0x00, 0x84, 0xb8, 0x10, 0x00, 0x84, 0xbc, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x04, 0x04, 0x9f, 0x72, 0x14, 0x20, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0x84, 0x00, 0x27, 0x71, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0xe0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x8c, 0xe0, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0xa4, 0xb9, 0x15, 0x00,
        0x8c, 0xe4, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xe8, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xec, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x20, 0x00, 0x00, 0x4c,
    ];

    /// <summary>The <c>.text</c> of the additional <c>Simd/Native/loongarch64.S</c> kernels, starting at
    /// <c>la256_sum_words32</c>; emitted as a second page so a failure cannot affect the original kernels.
    /// <para><c>Simd/Native/loongarch64.S</c> 中附加内核的 <c>.text</c>，从 <c>la256_sum_words32</c> 开始；
    /// 作为第二个页发射，失败不会影响原有内核。</para></summary>
    private static readonly byte[] LoongArchExtraMachineCode =
    [
        0x10, 0x08, 0x9f, 0x76, 0x14, 0x20, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c,
        0x10, 0x02, 0x0b, 0x74, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0xe0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x0c, 0xc2, 0xef, 0x76, 0x0d, 0xc6, 0xef, 0x76, 0x0e, 0xca, 0xef, 0x76, 0x0f, 0xce, 0xef, 0x76,
        0x10, 0xd2, 0xef, 0x76, 0x11, 0xd6, 0xef, 0x76, 0x12, 0xda, 0xef, 0x76, 0x13, 0xde, 0xef, 0x76,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x84, 0x40, 0x10, 0x00,
        0x84, 0x44, 0x10, 0x00, 0x84, 0x48, 0x10, 0x00, 0x84, 0x4c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x10, 0x08, 0x9f, 0x72, 0x14, 0x10, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0x10, 0x02, 0x0b, 0x70, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0xf0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x0c, 0xe2, 0xef, 0x72, 0x0d, 0xe6, 0xef, 0x72, 0x0e, 0xea, 0xef, 0x72, 0x0f, 0xee, 0xef, 0x72,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c,
        0x00, 0x04, 0x0a, 0x74, 0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02,
        0xc6, 0x80, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0x14, 0x80, 0xc0, 0x02,
        0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c, 0x00, 0x04, 0x0c, 0x74,
        0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02, 0xc6, 0x80, 0xff, 0x02,
        0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68,
        0x80, 0x00, 0x00, 0x2c, 0xa1, 0x00, 0x00, 0x2c, 0x00, 0x04, 0x0a, 0x70, 0x80, 0x00, 0x40, 0x2c,
        0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0xa1, 0x00, 0x00, 0x2c, 0x00, 0x04, 0x0c, 0x70, 0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02,
        0xa5, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c,
        0x18, 0x00, 0x9f, 0x76, 0x10, 0x08, 0x9f, 0x76, 0x12, 0x08, 0x9f, 0x76, 0xa0, 0x08, 0x01, 0x40,
        0x14, 0x80, 0xc0, 0x02, 0xb4, 0x00, 0x01, 0x68, 0x80, 0x00, 0x80, 0x2c, 0x04, 0x01, 0x80, 0x2c,
        0x02, 0x03, 0x1a, 0x75, 0x03, 0x03, 0x1c, 0x75, 0x05, 0x13, 0x1a, 0x75, 0x06, 0x13, 0x1c, 0x75,
        0x47, 0x94, 0x84, 0x74, 0x68, 0x98, 0x84, 0x74, 0x09, 0x9f, 0x1a, 0x75, 0x0a, 0x9f, 0x1c, 0x75,
        0x0b, 0xa3, 0x1a, 0x75, 0x0c, 0xa3, 0x1c, 0x75, 0x10, 0x26, 0x0b, 0x74, 0x10, 0x2a, 0x0b, 0x74,
        0x10, 0x2e, 0x0b, 0x74, 0x10, 0x32, 0x0b, 0x74, 0x0d, 0x8b, 0x1a, 0x75, 0x0e, 0x8b, 0x1c, 0x75,
        0x0f, 0x8f, 0x1a, 0x75, 0x11, 0x8f, 0x1c, 0x75, 0x52, 0x36, 0x0b, 0x74, 0x52, 0x3a, 0x0b, 0x74,
        0x52, 0x3e, 0x0b, 0x74, 0x52, 0x46, 0x0b, 0x74, 0x0c, 0xc2, 0xef, 0x76, 0x0d, 0xc6, 0xef, 0x76,
        0x0e, 0xca, 0xef, 0x76, 0x0f, 0xce, 0xef, 0x76, 0x10, 0xd2, 0xef, 0x76, 0x11, 0xd6, 0xef, 0x76,
        0x12, 0xda, 0xef, 0x76, 0x13, 0xde, 0xef, 0x76, 0x8c, 0x35, 0x10, 0x00, 0x8c, 0x39, 0x10, 0x00,
        0x8c, 0x3d, 0x10, 0x00, 0x8c, 0x41, 0x10, 0x00, 0x8c, 0x45, 0x10, 0x00, 0x8c, 0x49, 0x10, 0x00,
        0x8c, 0x4d, 0x10, 0x00, 0x4d, 0xc2, 0xef, 0x76, 0x4e, 0xc6, 0xef, 0x76, 0x4f, 0xca, 0xef, 0x76,
        0x50, 0xce, 0xef, 0x76, 0x51, 0xd2, 0xef, 0x76, 0x52, 0xd6, 0xef, 0x76, 0x53, 0xda, 0xef, 0x76,
        0x54, 0xde, 0xef, 0x76, 0xad, 0x39, 0x10, 0x00, 0xad, 0x3d, 0x10, 0x00, 0xad, 0x41, 0x10, 0x00,
        0xad, 0x45, 0x10, 0x00, 0xad, 0x49, 0x10, 0x00, 0xad, 0x4d, 0x10, 0x00, 0xad, 0x51, 0x10, 0x00,
        0xd4, 0x14, 0x41, 0x00, 0x94, 0xb2, 0x10, 0x00, 0xe7, 0xd0, 0x10, 0x00, 0xc6, 0xb4, 0x10, 0x00,
        0x10, 0x08, 0x9f, 0x76, 0x12, 0x08, 0x9f, 0x76, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xff, 0x02,
        0xff, 0x03, 0xff, 0x53, 0x26, 0x01, 0x80, 0x29, 0x27, 0x11, 0x80, 0x29, 0x20, 0x00, 0x00, 0x4c,
        0x18, 0x00, 0x9f, 0x72, 0x10, 0x08, 0x9f, 0x72, 0x12, 0x08, 0x9f, 0x72, 0xa0, 0x28, 0x01, 0x40,
        0x14, 0x80, 0xc0, 0x02, 0xb4, 0x20, 0x01, 0x68, 0x80, 0x00, 0x00, 0x2c, 0x81, 0x40, 0x00, 0x2c,
        0x04, 0x01, 0x00, 0x2c, 0x05, 0x41, 0x00, 0x2c, 0x02, 0x03, 0x1a, 0x71, 0x03, 0x03, 0x1c, 0x71,
        0x06, 0x13, 0x1a, 0x71, 0x07, 0x13, 0x1c, 0x71, 0x48, 0x98, 0x84, 0x70, 0x69, 0x9c, 0x84, 0x70,
        0x0a, 0xa3, 0x1a, 0x71, 0x0b, 0xa3, 0x1c, 0x71, 0x0c, 0xa7, 0x1a, 0x71, 0x0d, 0xa7, 0x1c, 0x71,
        0x10, 0x2a, 0x0b, 0x70, 0x10, 0x2e, 0x0b, 0x70, 0x10, 0x32, 0x0b, 0x70, 0x10, 0x36, 0x0b, 0x70,
        0x0e, 0x8b, 0x1a, 0x71, 0x0f, 0x8b, 0x1c, 0x71, 0x11, 0x8f, 0x1a, 0x71, 0x13, 0x8f, 0x1c, 0x71,
        0x52, 0x3a, 0x0b, 0x70, 0x52, 0x3e, 0x0b, 0x70, 0x52, 0x46, 0x0b, 0x70, 0x52, 0x4e, 0x0b, 0x70,
        0x02, 0x07, 0x1a, 0x71, 0x03, 0x07, 0x1c, 0x71, 0x06, 0x17, 0x1a, 0x71, 0x07, 0x17, 0x1c, 0x71,
        0x48, 0x98, 0x84, 0x70, 0x69, 0x9c, 0x84, 0x70, 0x0a, 0xa3, 0x1a, 0x71, 0x0b, 0xa3, 0x1c, 0x71,
        0x0c, 0xa7, 0x1a, 0x71, 0x0d, 0xa7, 0x1c, 0x71, 0x10, 0x2a, 0x0b, 0x70, 0x10, 0x2e, 0x0b, 0x70,
        0x10, 0x32, 0x0b, 0x70, 0x10, 0x36, 0x0b, 0x70, 0x0e, 0x8b, 0x1a, 0x71, 0x0f, 0x8b, 0x1c, 0x71,
        0x11, 0x8f, 0x1a, 0x71, 0x13, 0x8f, 0x1c, 0x71, 0x52, 0x3a, 0x0b, 0x70, 0x52, 0x3e, 0x0b, 0x70,
        0x52, 0x46, 0x0b, 0x70, 0x52, 0x4e, 0x0b, 0x70, 0x0c, 0xe2, 0xef, 0x72, 0x0d, 0xe6, 0xef, 0x72,
        0x0e, 0xea, 0xef, 0x72, 0x0f, 0xee, 0xef, 0x72, 0x8c, 0x35, 0x10, 0x00, 0x8c, 0x39, 0x10, 0x00,
        0x8c, 0x3d, 0x10, 0x00, 0x4d, 0xe2, 0xef, 0x72, 0x4e, 0xe6, 0xef, 0x72, 0x4f, 0xea, 0xef, 0x72,
        0x50, 0xee, 0xef, 0x72, 0xad, 0x39, 0x10, 0x00, 0xad, 0x3d, 0x10, 0x00, 0xad, 0x41, 0x10, 0x00,
        0xd4, 0x14, 0x41, 0x00, 0x94, 0xb2, 0x10, 0x00, 0xe7, 0xd0, 0x10, 0x00, 0xc6, 0xb4, 0x10, 0x00,
        0x10, 0x08, 0x9f, 0x72, 0x12, 0x08, 0x9f, 0x72, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xff, 0x02,
        0xff, 0xe3, 0xfe, 0x53, 0x26, 0x01, 0x80, 0x29, 0x27, 0x11, 0x80, 0x29, 0x20, 0x00, 0x00, 0x4c,
        0x00, 0x51, 0x00, 0x40, 0xd0, 0x00, 0x80, 0x2c, 0xf1, 0x00, 0x80, 0x2c, 0x14, 0x3c, 0xc0, 0x02,
        0x85, 0x02, 0x9f, 0x76, 0x14, 0x80, 0xc0, 0x02, 0x14, 0x39, 0x00, 0x68, 0xa0, 0x00, 0x80, 0x2c,
        0x01, 0x14, 0x26, 0x75, 0x02, 0x30, 0x30, 0x77, 0x03, 0xc2, 0x60, 0x0d, 0x24, 0x46, 0x61, 0x0d,
        0x63, 0x10, 0x27, 0x75, 0x86, 0x00, 0x80, 0x2c, 0x63, 0x18, 0x27, 0x75, 0x83, 0x00, 0xc0, 0x2c,
        0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02, 0x08, 0x81, 0xff, 0x02, 0xff, 0xcb, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x00, 0x51, 0x00, 0x40, 0xd0, 0x00, 0x00, 0x2c, 0xf1, 0x00, 0x00, 0x2c,
        0x14, 0x3c, 0xc0, 0x02, 0x85, 0x02, 0x9f, 0x72, 0x14, 0x40, 0xc0, 0x02, 0x14, 0x39, 0x00, 0x68,
        0xa0, 0x00, 0x00, 0x2c, 0x01, 0x14, 0x26, 0x71, 0x02, 0x30, 0x30, 0x73, 0x03, 0xc2, 0x50, 0x0d,
        0x24, 0x46, 0x51, 0x0d, 0x63, 0x10, 0x27, 0x71, 0x86, 0x00, 0x00, 0x2c, 0x63, 0x18, 0x27, 0x71,
        0x83, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02, 0x08, 0xc1, 0xff, 0x02,
        0xff, 0xcb, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c,
    ];

    /// <summary>A <c>vsetvli a0, zero, e8, m8, ta, ma</c> + <c>ret</c> probe whose return value equals the byte
    /// count of one full e8m8 iteration. <para><c>vsetvli a0, zero, e8, m8, ta, ma</c> 加 <c>ret</c> 的探针，
    /// 返回值等于一轮完整 e8m8 迭代的字节数。</para></summary>
    private static readonly byte[] RiscVVectorWidthProbe = [0x57, 0x75, 0x30, 0x0c, 0x82, 0x80];

    /// <summary>The <c>.text</c> of <c>Simd/Native/riscv64_zbc.S</c>, the Zbc Rockchip CRC-32 leaf kernel.
    /// <para><c>Simd/Native/riscv64_zbc.S</c> 的 <c>.text</c>，即 Zbc Rockchip CRC-32 叶子内核。</para></summary>
    private static readonly byte[] RiscVZbcMachineCode =
    [
        0x02, 0x16, 0x01, 0x92, 0xb7, 0xfe, 0x0a, 0x4d, 0x9b, 0x8e, 0xae, 0xa3, 0x37, 0x1f, 0xc1, 0x04,
        0x1b, 0x0f, 0x7f, 0xdb, 0xb7, 0x5f, 0x10, 0x00, 0x9b, 0x8f, 0x1f, 0xd1, 0xb2, 0x0f, 0x93, 0x8f,
        0xef, 0x1d, 0x95, 0xc9, 0x83, 0x32, 0x05, 0x00, 0x93, 0xd2, 0x82, 0x6b, 0x13, 0xd3, 0x02, 0x02,
        0x33, 0x43, 0xc3, 0x00, 0x33, 0x13, 0xd3, 0x0b, 0x93, 0x93, 0x02, 0x02, 0x33, 0x43, 0x73, 0x00,
        0xb3, 0x33, 0xf3, 0x0b, 0x33, 0x9e, 0xe3, 0x0b, 0x33, 0x46, 0xc3, 0x01, 0x02, 0x16, 0x01, 0x92,
        0x21, 0x05, 0xe1, 0x15, 0xf9, 0xf5, 0x1b, 0x05, 0x06, 0x00, 0x82, 0x80,
    ];

    private static bool _loongArchAttempted;
    private static bool _riscVAttempted;
    private static bool _riscVZbcAttempted;
    private static bool _loongArchReady;
    private static bool _loongArchWide;
    private static readonly byte[] LoongArchCopyMachineCode = Convert.FromBase64String(
        "FIDAAtQcAGigAIAsgADALISAwAKlgMACxoD/Av/n/1MgAABMFEDAAtQcAGigAAAsgABALIRAwAKlQMACxsD/Av/n/1MgAABM");

    private static bool _loongArchExtraReady;
    private static string? _loongArchExtraFailure;
    private static bool _loongArchCopyAttempted;
    private static bool _loongArchCopyReady;
    private static bool _loongArchCopyWide;
    private static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> _loongArchCopy;
    private static bool _riscVReady;
    private static bool _riscVZbcReady;
    private static int _riscVBlockBytes = 16;
    private static string? _activationFailure;
    private static string? _riscVZbcFailure;

    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchXor256;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> LoongArchXorConstant256;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> LoongArchSum256;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> LoongArchXorFold256;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchXor128;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> LoongArchXorConstant128;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> LoongArchSum128;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> LoongArchXorFold128;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> LoongArchSumWords32Wide;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> LoongArchSumWords32Narrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchAddBytesWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchAddBytesNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchSubBytesWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchSubBytesNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void> LoongArchAdler32Wide;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void> LoongArchAdler32Narrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> LoongArchGfMulXorWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> LoongArchGfMulXorNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVXor;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> RiscVXorConstant;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> RiscVSum;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> RiscVXorFold;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> RiscVSumWords32;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVAddBytes;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVSubBytes;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, uint*, void> RiscVAdler32;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> RiscVGfMulXor;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint> RiscVZbcCrc32;

    /// <summary>Gets whether the LoongArch kernels are emitted and self-tested.
    /// <para>获取 LoongArch 内核是否已发射并通过自测。</para></summary>
    internal static bool LoongArchReady => _loongArchReady;

    /// <summary>Gets whether the active LoongArch kernels use the 256-bit LASX form instead of LSX.
    /// <para>获取激活的 LoongArch 内核是否使用 256 位 LASX 形态而非 LSX。</para></summary>
    internal static bool LoongArchWide => _loongArchWide;

    /// <summary>Gets whether the additional LoongArch kernels were emitted and self-tested.
    /// <para>获取附加 LoongArch 内核是否已发射并通过自测。</para></summary>
    internal static bool LoongArchExtraReady => _loongArchExtraReady;

    /// <summary>Gets why the additional LoongArch kernels are inactive, or <see langword="null"/>.
    /// <para>获取附加 LoongArch 内核未激活的原因；已激活时为 <see langword="null"/>。</para></summary>
    internal static string? LoongArchExtraFailure => _loongArchExtraFailure;

    /// <summary>Gets whether the LoongArch non-overlapping copy kernel was emitted and self-tested.
    /// <para>获取 LoongArch 非重叠复制内核是否已发射并通过自测。</para></summary>
    internal static bool LoongArchCopyReady => _loongArchCopyReady;

    /// <summary>Gets whether the active LoongArch copy kernel uses LASX instead of LSX.
    /// <para>获取当前 LoongArch 复制内核是否使用 LASX 而非 LSX。</para></summary>
    internal static bool LoongArchCopyWide => _loongArchCopyWide;

    /// <summary>Gets whether the RISC-V kernels are emitted and self-tested.
    /// <para>获取 RISC-V 内核是否已发射并通过自测。</para></summary>
    internal static bool RiscVReady => _riscVReady;

    /// <summary>Gets the byte count one full RISC-V vector iteration consumes; only meaningful when
    /// <see cref="RiscVReady"/>. <para>获取 RISC-V 向量一轮完整迭代消费的字节数；仅在 <see cref="RiscVReady"/>
    /// 时有意义。</para></summary>
    internal static int RiscVBlockBytes => _riscVBlockBytes;

    /// <summary>Gets why the native kernels are not active, or <see langword="null"/> when they are active
    /// or the architecture does not use them. <para>获取原生内核未激活的原因；内核已激活或架构不使用
    /// 它们时为 <see langword="null"/>。</para></summary>
    internal static string? ActivationFailure => _activationFailure;

    /// <summary>Gets whether the RISC-V Zbc Rockchip CRC kernel is emitted and self-tested.
    /// <para>获取 RISC-V Zbc Rockchip CRC 内核是否已发射并通过自测。</para></summary>
    internal static bool RiscVZbcReady => _riscVZbcReady;

    /// <summary>Gets why the RISC-V Zbc kernel is not active, or <see langword="null"/> when it is active or was not
    /// attempted yet. <para>获取 RISC-V Zbc 内核未激活的原因；内核已激活或尚未尝试时为 <see langword="null"/>。</para></summary>
    internal static string? RiscVZbcFailure => _riscVZbcFailure;

    /// <summary>
    /// Emits and self-tests the LoongArch kernels once, preferring LASX when the processor advertises it.
    /// <para>一次性发射并自测 LoongArch 内核，处理器宣告 LASX 时优先使用。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernels are ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateLoongArch()
    {
        if (_loongArchAttempted)
        {
            return _loongArchReady;
        }

        _loongArchAttempted = true;
        if (!NativeCpuFeatures.TryGetLoongArchFeatures(out var lsx, out var lasx))
        {
            _activationFailure = "loongarch-hwcap-unavailable";
            return false;
        }

        if (!lsx && !lasx)
        {
            _activationFailure = "loongarch-vector-unsupported";
            return false;
        }

        _loongArchWide = lasx;
        if (!ExecutableCodePage.TryAllocate(LoongArchMachineCode, out var page))
        {
            _activationFailure = "loongarch-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var basePointer = (byte*)page;
        if (_loongArchWide)
        {
            LoongArchXor256 = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + LoongArchXor256Offset);
            LoongArchXorConstant256 = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + LoongArchXorConstant256Offset);
            LoongArchSum256 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + LoongArchSum256Offset);
            LoongArchXorFold256 = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + LoongArchXorFold256Offset);
        }
        else
        {
            LoongArchXor128 = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + LoongArchXor128Offset);
            LoongArchXorConstant128 = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + LoongArchXorConstant128Offset);
            LoongArchSum128 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + LoongArchSum128Offset);
            LoongArchXorFold128 = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + LoongArchXorFold128Offset);
        }

        var selfTestFailure = RunLoongArchSelfTest(_loongArchWide);
        if (selfTestFailure is not null)
        {
            LoongArchXor256 = null;
            LoongArchXorConstant256 = null;
            LoongArchSum256 = null;
            LoongArchXorFold256 = null;
            LoongArchXor128 = null;
            LoongArchXorConstant128 = null;
            LoongArchSum128 = null;
            LoongArchXorFold128 = null;
            _activationFailure = "loongarch-selftest-failed:" + selfTestFailure;
            return false;
        }

        if (ExecutableCodePage.TryAllocate(LoongArchExtraMachineCode, out var extraPage))
        {
            var extraPointer = (byte*)extraPage;
            if (_loongArchWide)
            {
                LoongArchSumWords32Wide = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(extraPointer + LoongArchExtraSumWords32WideOffset);
                LoongArchAddBytesWide = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraAddWideOffset);
                LoongArchSubBytesWide = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraSubWideOffset);
                LoongArchAdler32Wide = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void>)(void*)(extraPointer + LoongArchExtraAdlerWideOffset);
                LoongArchGfMulXorWide = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraGfWideOffset);
            }
            else
            {
                LoongArchSumWords32Narrow = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(extraPointer + LoongArchExtraSumWords32NarrowOffset);
                LoongArchAddBytesNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraAddNarrowOffset);
                LoongArchSubBytesNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraSubNarrowOffset);
                LoongArchAdler32Narrow = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void>)(void*)(extraPointer + LoongArchExtraAdlerNarrowOffset);
                LoongArchGfMulXorNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraGfNarrowOffset);
            }

            var extraFailure = RunLoongArchExtraSelfTest(_loongArchWide);
            if (extraFailure is null)
            {
                _loongArchExtraReady = true;
            }
            else
            {
                LoongArchSumWords32Wide = null;
                LoongArchSumWords32Narrow = null;
                LoongArchAddBytesWide = null;
                LoongArchAddBytesNarrow = null;
                LoongArchSubBytesWide = null;
                LoongArchSubBytesNarrow = null;
                LoongArchAdler32Wide = null;
                LoongArchAdler32Narrow = null;
                LoongArchGfMulXorWide = null;
                LoongArchGfMulXorNarrow = null;
                _loongArchExtraFailure = "loongarch-extra-selftest-failed:" + extraFailure;
            }
        }
        else
        {
            _loongArchExtraFailure = "loongarch-extra-emission-failed:" + ExecutableCodePage.LastFailure;
        }

        _activationFailure = null;
        _loongArchReady = true;
        return true;
    }

    /// <summary>
    /// Emits and self-tests the RISC-V kernels once, measuring the vector width through an emitted probe.
    /// <para>一次性发射并自测 RISC-V 内核，向量宽度经发射的探针实测。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernels are ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateRiscV()
    {
        if (_riscVAttempted)
        {
            return _riscVReady;
        }

        _riscVAttempted = true;
        if (!NativeCpuFeatures.TryGetRiscVVectorFlag(out var vector) || !vector)
        {
            _activationFailure = "riscv-hwcap-unavailable";
            return false;
        }

        if (!ExecutableCodePage.TryAllocate(RiscVVectorWidthProbe, out var probePage))
        {
            _activationFailure = "riscv-probe-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var probe = (delegate* unmanaged[Cdecl]<nuint>)(void*)probePage;
        var blockBytes = probe();
        if (blockBytes < 16)
        {
            _activationFailure = "riscv-vector-width-invalid:" + blockBytes;
            return false;
        }

        if (!ExecutableCodePage.TryAllocate(RiscVMachineCode, out var page))
        {
            _activationFailure = "riscv-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var basePointer = (byte*)page;
        RiscVXor = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVXorOffset);
        RiscVXorConstant = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + RiscVXorConstantOffset);
        RiscVSum = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + RiscVSumOffset);
        RiscVXorFold = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + RiscVXorFoldOffset);
        RiscVSumWords32 = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(basePointer + RiscVSumWords32Offset);
        RiscVAddBytes = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVAddBytesOffset);
        RiscVSubBytes = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVSubBytesOffset);
        RiscVAdler32 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, uint*, void>)(void*)(basePointer + RiscVAdler32Offset);
        RiscVGfMulXor = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(basePointer + RiscVGfMulXorOffset);
        _riscVBlockBytes = (int)blockBytes;

        var selfTestFailure = RunRiscVSelfTest();
        if (selfTestFailure is not null)
        {
            RiscVXor = null;
            RiscVXorConstant = null;
            RiscVSum = null;
            RiscVXorFold = null;
            RiscVSumWords32 = null;
            RiscVAddBytes = null;
            RiscVSubBytes = null;
            RiscVAdler32 = null;
            RiscVGfMulXor = null;
            _activationFailure = "riscv-selftest-failed:" + selfTestFailure;
            return false;
        }

        _activationFailure = null;
        _riscVReady = true;
        return true;
    }

    /// <summary>
    /// Emits and self-tests the RISC-V Zbc Rockchip CRC-32 kernel once. It requires both Zbc and Zbb; any detection,
    /// emission or self-test failure leaves the pointer unset and the managed slice-by-8 path in charge.
    /// <para>一次性发射并自测 RISC-V Zbc Rockchip CRC-32 内核。它同时需要 Zbc 与 Zbb；任何检测、发射或自测失败都
    /// 保持指针为空，由托管的 slice-by-8 路径继续负责。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernel is ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateRiscVZbc()
    {
        if (_riscVZbcAttempted)
        {
            return _riscVZbcReady;
        }

        _riscVZbcAttempted = true;
        if (!NativeCpuFeatures.TryGetRiscVZbcSupport(out var zbc, out var zbb) || !zbc || !zbb)
        {
            _riscVZbcFailure = "riscv-zbc-unsupported";
            return false;
        }

        if (!ExecutableCodePage.TryAllocate(RiscVZbcMachineCode, out var page))
        {
            _riscVZbcFailure = "riscv-zbc-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        RiscVZbcCrc32 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint>)(void*)page;
        var selfTestFailure = RunRiscVZbcSelfTest();
        if (selfTestFailure is not null)
        {
            RiscVZbcCrc32 = null;
            _riscVZbcFailure = "riscv-zbc-selftest-failed:" + selfTestFailure;
            return false;
        }

        _riscVZbcFailure = null;
        _riscVZbcReady = true;
        return true;
    }

    /// <summary>
    /// Compares the Zbc Rockchip CRC kernel against the managed slice-by-8 path on aligned and unaligned spans.
    /// <para>在对齐与非对齐区间上把 Zbc Rockchip CRC 内核与托管 slice-by-8 路径比对。</para>
    /// </summary>
    /// <returns><see langword="null"/> when every span matched, otherwise a short failure code.
    /// <para>全部区间一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunRiscVZbcSelfTest()
    {
        Span<byte> data = stackalloc byte[264];
        Fill(data, 29);
        foreach (var length in new[] { 8, 16, 64, 256 })
        {
            foreach (var seed in new[] { 0u, 0x1234_5678u, 0xFFFF_FFFFu })
            {
                var expected = UotanStudio.Hash.RockchipCrc32.RockchipCrc32.ComputeScalar(data[..length], seed);
                fixed (byte* pointer = data)
                {
                    if (RiscVZbcCrc32(pointer, (nuint)length, seed) != expected)
                    {
                        return "rockchip-" + length + "-" + seed.ToString("x8");
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Compares the LoongArch kernels of the active width against the local scalar implementation on
    /// deterministic patterns.
    /// <para>在确定性数据上把激活宽度的 LoongArch 内核与本地标量实现比对。</para>
    /// </summary>
    /// <param name="wide">Whether the 256-bit LASX pointers were wired.
    /// <para>是否接好 256 位 LASX 指针。</para></param>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunLoongArchSelfTest(bool wide)
    {
        Span<byte> left = stackalloc byte[320 + 32];
        Span<byte> right = stackalloc byte[320 + 32];
        Span<byte> actual = stackalloc byte[320 + 32];
        Span<byte> expectedXor = stackalloc byte[320];
        Span<byte> expectedConstant = stackalloc byte[320];
        Fill(left, 37);
        Fill(right, 91);
        var width = wide ? 32 : 16;
        fixed (byte* leftBase = left)
        fixed (byte* rightBase = right)
        fixed (byte* actualBase = actual)
        {
            var alignOffset = (int)(((nuint)0 - (nuint)leftBase) & (nuint)(wide ? 31u : 15u));
            var leftAligned = left[alignOffset..];
            var rightAligned = right[alignOffset..];
            var actualAligned = actual[alignOffset..];
            fixed (byte* leftPointer = leftAligned)
            fixed (byte* rightPointer = rightAligned)
            fixed (byte* actualPointer = actualAligned)
            {
                foreach (var length in new[] { width, width * 4, 320 })
                {
                    for (var index = 0; index < length; index++)
                    {
                        expectedXor[index] = (byte)(leftAligned[index] ^ rightAligned[index]);
                        expectedConstant[index] = (byte)(expectedXor[index] ^ 0xA5);
                    }

                    leftAligned[..length].CopyTo(actualAligned);
                    if (wide)
                    {
                        LoongArchXor256(actualPointer, rightPointer, (nuint)length);
                    }
                    else
                    {
                        LoongArchXor128(actualPointer, rightPointer, (nuint)length);
                    }

                    if (!Matches(actualAligned, expectedXor, length))
                    {
                        return "xor-" + length;
                    }

                    if (wide)
                    {
                        LoongArchXorConstant256(actualPointer, 0xA5, (nuint)length);
                    }
                    else
                    {
                        LoongArchXorConstant128(actualPointer, 0xA5, (nuint)length);
                    }

                    if (!Matches(actualAligned, expectedConstant, length))
                    {
                        return "xor-const-" + length;
                    }
                }
            }
        }

        Span<byte> sumData = stackalloc byte[1024 + 32];
        Fill(sumData, 13);
        ulong expectedSum = 0;
        fixed (byte* sumBase = sumData)
        {
            var offset = (int)(((nuint)0 - (nuint)sumBase) & (nuint)(wide ? 31u : 15u));
            var aligned = sumData[offset..];
            aligned = aligned[..(aligned.Length / (wide ? 32 : 16) * (wide ? 32 : 16))];
            foreach (var value in aligned)
            {
                expectedSum += value;
            }

            fixed (byte* sumPointer = aligned)
            {
                var actualSum = wide
                    ? LoongArchSum256(sumPointer, (nuint)aligned.Length)
                    : LoongArchSum128(sumPointer, (nuint)aligned.Length);
                if (actualSum != (uint)expectedSum)
                {
                    return "sum:" + actualSum.ToString("x8") + ":" + ((uint)expectedSum).ToString("x8") + ":" + aligned.Length + ":" + (wide ? "w" : "n");
                }
            }
        }

        Span<ushort> words = stackalloc ushort[640 + 16];
        ushort expectedFold = 0;
        fixed (ushort* wordBase = words)
        {
            var wordOffset = (int)(((nuint)0 - (nuint)wordBase) & (nuint)(wide ? 31u : 15u));
            if ((wordOffset & 1) != 0)
            {
                wordOffset += 1;
            }

            var alignedWords = words[wordOffset..];
            alignedWords = alignedWords[..(alignedWords.Length / (wide ? 16 : 8) * (wide ? 16 : 8))];
            for (var index = 0; index < alignedWords.Length; index++)
            {
                alignedWords[index] = (ushort)(index * 37 + 11);
                expectedFold ^= alignedWords[index];
            }

            fixed (ushort* wordPointer = alignedWords)
            {
                var actualFold = wide
                    ? LoongArchXorFold256(wordPointer, (nuint)alignedWords.Length)
                    : LoongArchXorFold128(wordPointer, (nuint)alignedWords.Length);
                return actualFold == expectedFold ? null : "xor-fold";
            }
        }
    }

    /// <summary>
    /// Compares the additional LoongArch kernels (word sums, byte combine, Adler-32 and field multiply) against the
    /// local scalar implementation on deterministic patterns.
    /// <para>在确定性数据上把 LoongArch 内核（字和、字节加减、Adler-32 与域乘法）与本地标量实现比对。</para>
    /// </summary>
    /// <param name="wide">Whether the LASX pointers were wired.<para>是否接好 LASX 指针。</para></param>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunLoongArchExtraSelfTest(bool wide)
    {
        var width = wide ? 32 : 16;
        Span<byte> scratch = stackalloc byte[1664];
        fixed (byte* scratchBase = scratch)
        {
            var align = (int)(((nuint)0 - (nuint)scratchBase) & (nuint)(width - 1));
            var left = scratch.Slice(align, 512);
            var right = scratch.Slice(align + 512, 512);
            var actual = scratch.Slice(align + 1024, 512);
            var tables = scratch.Slice(align + 1536, 64);
            Fill(left, 67);
            Fill(right, 103);

            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(actual);
            var expectedWords = 0u;
            for (var index = 0; index < words.Length; index++)
            {
                words[index] = (uint)(index * 2654435761L + 17);
                expectedWords += words[index];
            }

            fixed (uint* wordPointer = words)
            {
                var sum = wide
                    ? LoongArchSumWords32Wide(wordPointer, (nuint)words.Length)
                    : LoongArchSumWords32Narrow(wordPointer, (nuint)words.Length);
                if (sum != expectedWords)
                {
                    return "sum-words32";
                }
            }

            for (var index = 0; index < actual.Length; index++)
            {
                left[index] = (byte)(index * 7 + 1);
                right[index] = (byte)(index * 13 + 9);
            }

            fixed (byte* leftPointer = left)
            fixed (byte* rightPointer = right)
            fixed (byte* actualPointer = actual)
            {
                left.CopyTo(actual);
                if (wide)
                {
                    LoongArchAddBytesWide(actualPointer, rightPointer, (nuint)actual.Length);
                }
                else
                {
                    LoongArchAddBytesNarrow(actualPointer, rightPointer, (nuint)actual.Length);
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(left[index] + right[index]))
                    {
                        return "add-bytes";
                    }
                }

                left.CopyTo(actual);
                if (wide)
                {
                    LoongArchSubBytesWide(actualPointer, rightPointer, (nuint)actual.Length);
                }
                else
                {
                    LoongArchSubBytesNarrow(actualPointer, rightPointer, (nuint)actual.Length);
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(left[index] - right[index]))
                    {
                        return "sub-bytes";
                    }
                }

                for (var index = 0; index < 32; index++)
                {
                    tables[index] = (byte)(32 - index);
                }

                uint scalarA = 1;
                uint scalarB = 0;
                for (var index = 0; index < 96; index++)
                {
                    scalarA += left[index];
                    scalarB += scalarA;
                }

                Span<uint> adlerOutput = stackalloc uint[2];
                fixed (byte* tablePointer = tables)
                fixed (uint* adlerPointer = adlerOutput)
                {
                    if (wide)
                    {
                        LoongArchAdler32Wide(leftPointer, 96, 1, 0, tablePointer, adlerPointer);
                    }
                    else
                    {
                        LoongArchAdler32Narrow(leftPointer, 96, 1, 0, tablePointer, adlerPointer);
                    }
                }

                if (adlerOutput[0] != scalarA || adlerOutput[1] != scalarB)
                {
                    return "adler32";
                }

                const byte coefficient = 0x1D;
                for (var index = 0; index < 16; index++)
                {
                    tables[index] = GfMultiply(coefficient, (byte)index);
                    tables[index + 16] = tables[index];
                    tables[index + 32] = GfMultiply(coefficient, (byte)(index << 4));
                    tables[index + 48] = tables[index + 32];
                }

                right.CopyTo(actual);
                var high = tables[32..];
                fixed (byte* lowPointer = tables)
                fixed (byte* highPointer = high)
                {
                    if (wide)
                    {
                        LoongArchGfMulXorWide(actualPointer, leftPointer, lowPointer, highPointer, (nuint)actual.Length);
                    }
                    else
                    {
                        LoongArchGfMulXorNarrow(actualPointer, leftPointer, lowPointer, highPointer, (nuint)actual.Length);
                    }
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(right[index] ^ GfMultiply(coefficient, left[index])))
                    {
                        return "gf-multiply";
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Compares the RISC-V kernels against the local scalar implementation on deterministic patterns.
    /// <para>在确定性数据上把 RISC-V 内核与本地标量实现比对。</para>
    /// </summary>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunRiscVSelfTest()
    {
        Span<byte> left = stackalloc byte[1024];
        Span<byte> right = stackalloc byte[1024];
        Span<byte> actual = stackalloc byte[1024];
        Span<byte> expected = stackalloc byte[1024];
        Fill(left, 37);
        Fill(right, 91);
        for (var index = 0; index < left.Length; index++)
        {
            expected[index] = (byte)(left[index] ^ right[index]);
        }

        left.CopyTo(actual);
        fixed (byte* actualPointer = actual)
        fixed (byte* rightPointer = right)
        {
            RiscVXor(actualPointer, rightPointer, (nuint)actual.Length);
            if (!Matches(actual, expected, actual.Length))
            {
                return "xor";
            }

            for (var index = 0; index < expected.Length; index++)
            {
                expected[index] = (byte)(expected[index] ^ 0xA5);
            }

            RiscVXorConstant(actualPointer, 0xA5, (nuint)actual.Length);
        }

        if (!Matches(actual, expected, actual.Length))
        {
            return "xor-const";
        }

        ulong expectedSum = 0;
        foreach (var value in right)
        {
            expectedSum += value;
        }

        fixed (byte* sumPointer = right)
        {
            var sum = RiscVSum(sumPointer, (nuint)right.Length);
            if (sum != (uint)expectedSum)
            {
                return "sum";
            }
        }

        Span<ushort> words = stackalloc ushort[1024];
        ushort expectedFold = 0;
        for (var index = 0; index < words.Length; index++)
        {
            words[index] = (ushort)(index * 37 + 11);
            expectedFold ^= words[index];
        }

        fixed (ushort* wordPointer = words)
        {
            if (RiscVXorFold(wordPointer, (nuint)words.Length) != expectedFold)
            {
                return "xor-fold";
            }
        }

        Span<uint> words32 = stackalloc uint[128];
        var expectedWordsSum = 0u;
        for (var index = 0; index < words32.Length; index++)
        {
            words32[index] = (uint)(index * 2654435761L + 17);
            expectedWordsSum += words32[index];
        }

        fixed (uint* words32Pointer = words32)
        {
            if (RiscVSumWords32(words32Pointer, (nuint)words32.Length) != expectedWordsSum)
            {
                return "sum-words32";
            }
        }

        for (var index = 0; index < expected.Length; index++)
        {
            expected[index] = (byte)(left[index] + right[index]);
        }

        left.CopyTo(actual);
        fixed (byte* actualPointer = actual)
        fixed (byte* rightPointer = right)
        {
            RiscVAddBytes(actualPointer, rightPointer, (nuint)actual.Length);
            if (!Matches(actual, expected, actual.Length))
            {
                return "add-bytes";
            }

            for (var index = 0; index < expected.Length; index++)
            {
                expected[index] = (byte)(left[index] - right[index]);
            }

            left.CopyTo(actual);
            RiscVSubBytes(actualPointer, rightPointer, (nuint)actual.Length);
        }

        if (!Matches(actual, expected, actual.Length))
        {
            return "sub-bytes";
        }

        Span<byte> adlerData = stackalloc byte[96];
        Fill(adlerData, 59);
        uint scalarA = 1;
        uint scalarB = 0;
        foreach (var value in adlerData)
        {
            scalarA += value;
            scalarB += scalarA;
        }

        Span<uint> adlerOutput = stackalloc uint[2];
        fixed (byte* adlerPointer = adlerData)
        fixed (uint* adlerOutPointer = adlerOutput)
        {
            RiscVAdler32(adlerPointer, (nuint)adlerData.Length, 1, 0, adlerOutPointer);
        }

        if (adlerOutput[0] != scalarA || adlerOutput[1] != scalarB)
        {
            return "adler32";
        }

        const byte coefficient = 0x1D;
        Span<byte> lowTable = stackalloc byte[16];
        Span<byte> highTable = stackalloc byte[16];
        for (var index = 0; index < 16; index++)
        {
            lowTable[index] = GfMultiply(coefficient, (byte)index);
            highTable[index] = GfMultiply(coefficient, (byte)(index << 4));
        }

        Span<byte> gfSource = stackalloc byte[96];
        Span<byte> gfDestination = stackalloc byte[96];
        Span<byte> gfExpected = stackalloc byte[96];
        Fill(gfSource, 41);
        Fill(gfDestination, 83);
        for (var index = 0; index < gfExpected.Length; index++)
        {
            gfExpected[index] = (byte)(gfDestination[index] ^ GfMultiply(coefficient, gfSource[index]));
        }

        fixed (byte* gfSourcePointer = gfSource)
        fixed (byte* gfDestinationPointer = gfDestination)
        fixed (byte* lowPointer = lowTable)
        fixed (byte* highPointer = highTable)
        {
            RiscVGfMulXor(gfDestinationPointer, gfSourcePointer, lowPointer, highPointer, (nuint)gfDestination.Length);
        }

        return Matches(gfDestination, gfExpected, gfExpected.Length) ? null : "gf-multiply";
    }

    /// <summary>
    /// Emits and self-tests the LoongArch non-overlapping byte-copy kernel once.
    /// <para>一次性发射并自测 LoongArch 非重叠字节复制内核。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the copy kernel is ready. <para>复制内核可用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateLoongArchCopy()
    {
        if (_loongArchCopyAttempted)
        {
            return _loongArchCopyReady;
        }

        _loongArchCopyAttempted = true;
        if (RuntimeInformation.ProcessArchitecture != Architecture.LoongArch64
            || !NativeCpuFeatures.TryGetLoongArchFeatures(out var lsx, out var lasx)
            || (!lsx && !lasx)
            || !ExecutableCodePage.TryAllocate(LoongArchCopyMachineCode, out var page))
        {
            return false;
        }

        _loongArchCopyWide = lasx;
        var basePointer = (byte*)page;
        var width = _loongArchCopyWide ? 32 : 16;
        var copy = _loongArchCopyWide
            ? (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)basePointer
            : (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + 36);
        _loongArchCopy = copy;

        Span<byte> source = stackalloc byte[width * 4 + width];
        Span<byte> destination = stackalloc byte[width * 4 + width];
        Fill(source, 41);
        destination.Fill(0xA5);
        fixed (byte* sourceBase = source)
        fixed (byte* destinationBase = destination)
        {
            var sourceOffset = (int)(((nuint)0 - (nuint)sourceBase) & (nuint)(width - 1));
            var destinationOffset = (int)(((nuint)0 - (nuint)destinationBase) & (nuint)(width - 1));
            var sourceAligned = source[sourceOffset..];
            var destinationAligned = destination[destinationOffset..];
            fixed (byte* sourcePointer = sourceAligned)
            fixed (byte* destinationPointer = destinationAligned)
            {
                copy(destinationPointer, sourcePointer, (nuint)(width * 4));
            }

            if (!sourceAligned[..(width * 4)].SequenceEqual(destinationAligned[..(width * 4)]))
            {
                return false;
            }
        }

        _loongArchCopyReady = true;
        return true;
    }

    /// <summary>
    /// Copies non-overlapping bytes with the active LoongArch kernel when alignment permits, otherwise using the scalar copy.
    /// <para>在对齐条件允许时使用当前 LoongArch 内核复制非重叠字节，否则使用标量复制。</para>
    /// </summary>
    /// <param name="destination">Destination span. <para>目标区间。</para></param>
    /// <param name="source">Non-overlapping source span of equal length. <para>等长且不重叠的源区间。</para></param>
    internal static unsafe void CopyLoongArch(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length || destination.IsEmpty)
        {
            source.CopyTo(destination);
            return;
        }

        var width = _loongArchCopyWide ? 32 : 16;
        fixed (byte* destinationBase = destination)
        fixed (byte* sourceBase = source)
        {
            var mask = (nuint)(width - 1);
            if ((((nuint)destinationBase ^ (nuint)sourceBase) & mask) != 0)
            {
                source.CopyTo(destination);
                return;
            }

            var head = (int)(((nuint)0 - (nuint)destinationBase) & mask);
            if (head > destination.Length)
            {
                source.CopyTo(destination);
                return;
            }

            source[..head].CopyTo(destination);
            var middle = (destination.Length - head) / width * width;
            if (middle > 0)
            {
                _loongArchCopy(destinationBase + head, sourceBase + head, (nuint)middle);
            }
            source[(head + middle)..].CopyTo(destination[(head + middle)..]);
        }
    }

    private static byte GfMultiply(byte left, byte right)
    {
        var product = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if ((right & 1) != 0)
            {
                product ^= left;
            }

            var carry = left & 0x80;
            left <<= 1;
            if (carry != 0)
            {
                left ^= 0x1D;
            }

            right >>= 1;
        }

        return (byte)product;
    }

    private static void Fill(Span<byte> data, byte seed)
    {
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(seed + index * 31);
        }
    }

    private static bool Matches(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected, int length)
    {
        for (var index = 0; index < length; index++)
        {
            if (actual[index] != expected[index])
            {
                return false;
            }
        }

        return true;
    }
}