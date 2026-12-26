using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ArmSve = System.Runtime.Intrinsics.Arm.Sve;

#pragma warning disable SYSLIB5003
namespace UotanStudio.Hash.Simd;

/// <summary>
/// Byte-block XOR and additive-sum primitives dispatched across an explicit x86 AVX2 intrinsic kernel, AVX-512 and
/// AVX10 fixed-width vectors, ARM SVE, AdvSIMD, runtime-emitted LoongArch LSX/LASX and RISC-V RVV native kernels,
/// and cross-platform vectors, with a scalar software fallback on every processor. The x86 baseline is x86-64-v3, so
/// AVX2 is the minimum x86 kernel.
/// <para>在显式 x86 AVX2 intrinsic 内核、AVX-512 与 AVX10 定宽向量、ARM SVE、AdvSIMD、运行时发射的 LoongArch
/// LSX/LASX 与 RISC-V RVV 原生内核以及跨平台向量之间分派的字节块异或及累加原语，并在所有处理器上提供标量软件回退。
/// x86 基线为 x86-64-v3，因此 AVX2 是最低的 x86 内核。</para>
/// </summary>
/// <remarks>
/// The widest kernel the processor and runtime can execute is selected once. Every kernel consumes whole fixed-width
/// blocks and hands the trailing bytes to the same scalar loop, so results are bit-identical across all kernels, on
/// processors without any vector ISA, and when <see cref="ForceSoftwareFallback"/> is set. ARM SVE uses the
/// runtime-determined <see cref="Vector{T}"/> width instead of a fixed register width. The LoongArch and RISC-V
/// kernels execute machine code emitted at type initialization because the JIT has no vector backend on those
/// architectures; see <see cref="NativeVectorKernels"/>. ARM SVE intrinsics remain experimental in the base class
/// library, so SYSLIB5003 is suppressed locally in this file.
/// <para>处理器与运行时能执行的最宽内核只在类型初始化时选择一次。每个内核消费完整的定宽块，尾部字节交给同一个标量循环，
/// 因此在任意内核、无向量指令集的处理器以及设置 <see cref="ForceSoftwareFallback"/> 时结果都逐位一致。ARM SVE 使用由运行时
/// 决定的 <see cref="Vector{T}"/> 宽度而非固定寄存器宽度。LoongArch 与 RISC-V 内核在类型初始化时发射机器码执行，
/// 因为这两个架构的 JIT 没有向量后端；详见 <see cref="NativeVectorKernels"/>。基础类库仍将 ARM SVE intrinsic 标记为
/// 实验性，故本文件在本地抑制 SYSLIB5003。</para>
/// </remarks>
public static class SimdOps
{
    /// <summary>
    /// Names the concrete implementation behind a byte-block operation.
    /// <para>标识字节块运算背后的具体实现。</para>
    /// </summary>
    internal enum SimdKernel
    {
        /// <summary>Cross-platform byte-at-a-time loop.<para>跨平台的逐字节循环。</para></summary>
        Software,

        /// <summary>Runtime-sized <see cref="Vector{T}"/> loop.<para>运行时定宽的 <see cref="Vector{T}"/> 循环。</para></summary>
        PortableVectors,

        /// <summary>Fixed 128-bit register loop.<para>固定 128 位寄存器循环。</para></summary>
        Vector128,

        /// <summary>Fixed 256-bit register loop.<para>固定 256 位寄存器循环。</para></summary>
        Vector256,

        /// <summary>Fixed 512-bit register loop.<para>固定 512 位寄存器循环。</para></summary>
        Vector512,

        /// <summary>Explicit x86 AVX2 256-bit intrinsic loop.<para>显式 x86 AVX2 256 位 intrinsic 循环。</para></summary>
        Avx2,

        /// <summary>ARM scalable-vector loop.<para>ARM 可伸缩向量循环。</para></summary>
        Sve,

        /// <summary>LoongArch LSX/LASX loop running the runtime-emitted native kernels.
        /// <para>执行运行时发射原生内核的 LoongArch LSX/LASX 循环。</para></summary>
        LoongArchVector,

        /// <summary>RISC-V vector loop running the runtime-emitted native kernels.
        /// <para>执行运行时发射原生内核的 RISC-V 向量循环。</para></summary>
        RiscVVector,
    }

    [ThreadStatic]
    private static bool s_forceSoftwareFallback;

    private static readonly SimdKernel SelectedKernel = SelectKernel();

    private static volatile bool s_processSoftwareFallback;

    private static volatile SimdIsa s_processIsaCeiling;

    /// <summary>
    /// Gets or sets a per-thread switch that forces the scalar software fallback regardless of the detected hardware.
    /// <para>获取或设置一个线程级开关，无论检测到何种硬件都强制使用标量软件回退。</para>
    /// </summary>
    /// <remarks>
    /// The switch is thread-local so that parallel test collections and worker threads cannot change each other's
    /// dispatch; callers that enable it must restore it in a <c>finally</c> block. It composes with
    /// <see cref="ProcessSoftwareFallback"/>: either switch being set routes every operation to the scalar loop.
    /// <para>该开关是线程本地的，因此并行测试集合与工作线程不会改变彼此的分派；启用方必须在 <c>finally</c> 中恢复。
    /// 它与 <see cref="ProcessSoftwareFallback"/> 叠加生效：任一开关打开都会把全部运算导向标量循环。</para>
    /// </remarks>
    public static bool ForceSoftwareFallback
    {
        get => s_forceSoftwareFallback;
        set => s_forceSoftwareFallback = value;
    }

    /// <summary>
    /// Gets or sets a process-wide switch that forces the scalar software fallback on every thread, for hosts that
    /// expose the choice as one application-wide setting.
    /// <para>获取或设置一个进程级开关，在所有线程上强制使用标量软件回退，供把该选择作为应用级设置的宿主使用。</para>
    /// </summary>
    /// <remarks>
    /// Unlike the thread-local switch this needs no installation on worker threads, so a background worker started
    /// before or after the change always observes it. It never alters the kernel selected at type initialization, so
    /// clearing it restores hardware dispatch immediately and results stay bit-identical in both directions.
    /// <para>与线程级开关不同，它无需在工作线程上安装，因此无论工作线程在该变更之前还是之后启动都能观察到它。
    /// 它不会改变类型初始化时选定的内核，因此清除后立即恢复硬件分派，两个方向的结果都逐位一致。</para>
    /// </remarks>
    public static bool ProcessSoftwareFallback
    {
        get => s_processSoftwareFallback;
        set => s_processSoftwareFallback = value;
    }

    /// <summary>
    /// Gets the kernel byte-block operations dispatch to right now, honouring both software fallback switches.
    /// <para>获取字节块运算当前分派到的内核，并遵循两个软件回退开关。</para>
    /// </summary>
    /// <value><see cref="SimdKernel.Software"/> while either switch is set, otherwise the selected kernel.
    /// <para>任一开关打开时为 <see cref="SimdKernel.Software"/>，否则为选定的内核。</para></value>
    internal static SimdKernel DispatchingKernel
        => ForceSoftwareFallback || ProcessSoftwareFallback
            ? SimdKernel.Software
            : SelectWithinCeiling(s_processIsaCeiling);

    /// <summary>
    /// Gets the kernel selected at type initialization for this processor.
    /// <para>获取类型初始化时为本处理器选定的内核。</para>
    /// </summary>
    internal static SimdKernel ActiveKernel => SelectedKernel;

    /// <summary>
    /// Gets or sets a process-wide ceiling on the instruction family byte-block operations may dispatch to, so a host
    /// can deliberately run a narrower kernel than the processor's widest one.
    /// <para>获取或设置进程级的指令族上限，使宿主能够刻意选择比处理器最宽实现更窄的内核。</para>
    /// </summary>
    /// <remarks>
    /// This ceiling governs only the byte-block primitives on this class; algorithm-specific SIMD paths such as
    /// Adler32, Crc32c and AVB FEC keep their own dispatch and are unaffected. <see cref="SimdIsa.None"/> means no
    /// ceiling and restores the kernel selected at type initialization. Any other value restricts dispatch to that
    /// family or a narrower one listed after it in <see cref="DispatchOrder"/>, but only when the processor reports
    /// the family; unreported families are skipped and the next narrower reported, usable kernel runs instead, with the
    /// scalar loop as the final fallback. Because every kernel hands its tail bytes to the same scalar loop, a ceiling
    /// never changes results.
    /// <para>此上限只约束本类的字节块原语；Adler32、Crc32c 与 AVB FEC 等按算法定制的 SIMD 路径保留自身分派，不受影响。
    /// <see cref="SimdIsa.None"/> 表示不设上限，恢复类型初始化时选定的内核。其它取值把分派限制在该指令族或
    /// <see cref="DispatchOrder"/> 中排在它之后更窄的指令族，但要求处理器确实报告该指令族；未报告的族会被跳过，
    /// 改选下一个更窄的已报告且可用内核，标量循环始终是最终回退。因为每个内核都把尾部字节交给同一个标量循环，
    /// 上限绝不改变结果。</para>
    /// </remarks>
    public static SimdIsa ProcessIsaCeiling
    {
        get => s_processIsaCeiling;
        set => s_processIsaCeiling = value;
    }

    /// <summary>
    /// Gets every instruction family in dispatch order, widest first and the scalar loop last.
    /// <para>获取按分派顺序排列的全部指令族，最宽的在前，标量循环在最后。</para>
    /// </summary>
    /// <value>The stable presentation and ceiling order.<para>稳定的呈现与上限顺序。</para></value>
    /// <summary>
    /// Lists every kernel family widest first, ending with the cross-platform vector and scalar kernels.
    /// <para>按从宽到窄列出所有内核指令族，最后是跨平台向量与标量内核。</para>
    /// </summary>
    /// <remarks>
    /// Dispatch walks this order and picks the first family the processor can execute. Exposed so a caller can
    /// enumerate the same ordering the dispatcher uses, for example to offer a downgrade target.
    /// <para>分派按此顺序行进并选取处理器能够执行的第一个指令族。公开它是为了让调用方按分派器的同一顺序枚
    /// 举指令族，例如提供降级目标。</para>
    /// </remarks>
    public static IReadOnlyList<SimdIsa> DispatchOrder { get; } =
    [
        SimdIsa.LoongArchLasx,
        SimdIsa.LoongArchLsx,
        SimdIsa.RiscVVector,
        SimdIsa.Sve2,
        SimdIsa.Sve,
        SimdIsa.Avx10,
        SimdIsa.Avx512,
        SimdIsa.Avx2,
        SimdIsa.AdvSimd,
        SimdIsa.ArmCrc,
        SimdIsa.ArmCrypto,
        SimdIsa.PortableVectors,
        SimdIsa.Scalar,
    ];

    /// <summary>
    /// Picks the kernel a ceiling allows: the first usable kernel at or after the ceiling family in dispatch order.
    /// <para>选取上限允许的内核：分派顺序中位于该指令族或其后的首个可用内核。</para>
    /// </summary>
    /// <param name="ceiling">The ceiling family, or <see cref="SimdIsa.None"/> for the natural selection.
    /// <para>上限指令族；<see cref="SimdIsa.None"/> 表示自然选择。</para></param>
    /// <returns>The kernel to dispatch to.<para>要分派到的内核。</para></returns>
    private static SimdKernel SelectWithinCeiling(SimdIsa ceiling)
    {
        if (ceiling == SimdIsa.None)
        {
            return SelectedKernel;
        }

        var isa = FindUsableIsa(ceiling);
        return KernelOf(isa) ?? SimdKernel.Software;
    }

    /// <summary>
    /// Gets the instruction family byte-block operations dispatch to right now, keeping a family chosen explicitly by
    /// a ceiling even when it shares a kernel with a narrower family.
    /// <para>获取字节块运算此刻实际分派到的指令族；即使某指令族与更窄的指令族共用内核，显式的上限选择仍会被保留。</para>
    /// </summary>
    internal static SimdIsa DispatchingIsa
        => ForceSoftwareFallback || ProcessSoftwareFallback
            ? SimdIsa.Scalar
            : s_processIsaCeiling == SimdIsa.None
                ? SimdCapabilities.ToIsa(SelectedKernel)
                : FindUsableIsa(s_processIsaCeiling);

    /// <summary>
    /// Finds the first usable family at or after <paramref name="ceiling"/> in dispatch order.
    /// <para>按分派顺序找到位于 <paramref name="ceiling"/> 或其后的首个可用指令族。</para>
    /// </summary>
    /// <param name="ceiling">The ceiling family.<para>上限指令族。</para></param>
    /// <returns>The usable family, or <see cref="SimdIsa.Scalar"/> when none remains.
    /// <para>可用的指令族；没有可用族时为 <see cref="SimdIsa.Scalar"/>。</para></returns>
    private static SimdIsa FindUsableIsa(SimdIsa ceiling)
    {
        var start = DispatchOrder.Count;
        for (var index = 0; index < DispatchOrder.Count; index++)
        {
            if (DispatchOrder[index] == ceiling)
            {
                start = index;
                break;
            }
        }

        for (var index = start; index < DispatchOrder.Count; index++)
        {
            if (IsIsaUsable(DispatchOrder[index]))
            {
                return DispatchOrder[index];
            }
        }

        return SimdIsa.Scalar;
    }

    /// <summary>
    /// Reports whether one instruction family is detected on the running processor and maps to a byte-block kernel
    /// that can execute here. A family that merely shares a cross-platform kernel with an unavailable ISA is not usable.
    /// <para>报告某个指令族是否被当前处理器检测到，且映射到可在本机执行的字节块内核。仅与不可用 ISA 共用跨平台内核
    /// 的指令族不算可用。</para>
    /// </summary>
    /// <param name="isa">The instruction family to test.<para>待检测的指令族。</para></param>
    /// <returns><see langword="true"/> when the family is reported and its kernel runs here.
    /// <para>该族已被报告且其内核可在本机运行时为 <see langword="true"/>。</para></returns>
    public static bool IsIsaUsable(SimdIsa isa)
        => (SimdCapabilities.SupportedIsas & isa) != 0
            && KernelOf(isa) is { } kernel
            && IsKernelUsable(kernel);

    /// <summary>
    /// Maps one instruction family to the kernel that executes it.
    /// <para>把一个指令族映射到执行它的内核。</para>
    /// </summary>
    /// <param name="isa">The instruction family.<para>指令族。</para></param>
    /// <returns>The kernel, or <see langword="null"/> when the family has no dedicated block kernel.
    /// <para>执行该族的内核；该族没有专用块内核时为 <see langword="null"/>。</para></returns>
    private static SimdKernel? KernelOf(SimdIsa isa) => isa switch
    {
        SimdIsa.LoongArchLasx or SimdIsa.LoongArchLsx => SimdKernel.LoongArchVector,
        SimdIsa.RiscVVector => SimdKernel.RiscVVector,
        SimdIsa.Sve or SimdIsa.Sve2 => SimdKernel.Sve,
        SimdIsa.Avx10 or SimdIsa.Avx512 => SimdKernel.Vector512,
        SimdIsa.Avx2 => SimdKernel.Avx2,
        SimdIsa.AdvSimd or SimdIsa.ArmCrc or SimdIsa.ArmCrypto => SimdKernel.Vector128,
        SimdIsa.PortableVectors => SimdKernel.PortableVectors,
        SimdIsa.Scalar => SimdKernel.Software,
        _ => null,
    };

    /// <summary>
    /// Reports whether one kernel can execute on the running processor, mirroring the checks in
    /// <see cref="SelectKernel"/> so a ceiling never selects an unusable kernel.
    /// <para>报告某个内核能否在当前处理器上执行，与 <see cref="SelectKernel"/> 的判定一致，使上限绝不会选中不可用的内核。</para>
    /// </summary>
    /// <param name="kernel">Kernel to check.<para>待检查的内核。</para></param>
    /// <returns><see langword="true"/> when the kernel can run here.
    /// <para>该内核可在本机运行时为 <see langword="true"/>。</para></returns>
    private static bool IsKernelUsable(SimdKernel kernel) => kernel switch
    {
        SimdKernel.Software => true,
        SimdKernel.PortableVectors => Vector.IsHardwareAccelerated,
        SimdKernel.Avx2 => Avx2.IsSupported,
        SimdKernel.Vector128 => Vector128.IsHardwareAccelerated,
        SimdKernel.Vector256 => Vector256.IsHardwareAccelerated,
        SimdKernel.Vector512 => Vector512.IsHardwareAccelerated
            && (Avx512F.IsSupported || Avx512BW.IsSupported || Avx10v1.V512.IsSupported
                || Avx10v2.V512.IsSupported),
        SimdKernel.Sve => ArmSve.IsSupported && Vector.IsHardwareAccelerated,
        SimdKernel.LoongArchVector => SelectedKernel == SimdKernel.LoongArchVector,
        SimdKernel.RiscVVector => SelectedKernel == SimdKernel.RiscVVector,
        _ => false,
    };

    /// <summary>
    /// XORs <paramref name="source"/> into <paramref name="destination"/> in place using the widest available kernel.
    /// <para>使用最宽的可用内核把 <paramref name="source"/> 就地异或进 <paramref name="destination"/>。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in; must have the same length as <paramref name="destination"/>.
    /// <para>参与异或的字节；长度必须与 <paramref name="destination"/> 相同。</para></param>
    /// <exception cref="ArgumentException">The two spans have different lengths.<para>两个区间长度不同。</para></exception>
    public static void XorInPlace(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length)
        {
            throw new ArgumentException("The source and destination must have equal lengths.", nameof(source));
        }

        XorKernel(destination, source, CurrentKernel());
    }

    /// <summary>
    /// Copies equal-length, non-overlapping byte spans through the widest available SIMD kernel.
    /// <para>使用最宽的可用 SIMD 内核复制等长且不重叠的字节区间。</para>
    /// </summary>
    /// <param name="destination">Destination span. <para>目标区间。</para></param>
    /// <param name="source">Non-overlapping source span. <para>不与目标重叠的源区间。</para></param>
    /// <exception cref="ArgumentException">The spans have different lengths. <para>两个区间长度不同。</para></exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CopyNonOverlapping(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length)
        {
            throw new ArgumentException("The source and destination must have equal lengths.", nameof(source));
        }

        if (destination.IsEmpty || (RuntimeInformation.ProcessArchitecture is not (Architecture.Arm64 or Architecture.LoongArch64)))
        {
            source.CopyTo(destination);
            return;
        }

        CopyNonOverlappingTarget(destination, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyNonOverlappingTarget(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.LoongArch64
            && NativeVectorKernels.TryActivateLoongArchCopy())
        {
            NativeVectorKernels.CopyLoongArch(destination, source);
            return;
        }

        switch (CurrentKernel())
        {
            case SimdKernel.Vector128:
                CopyVector128(destination, source);
                break;
            case SimdKernel.PortableVectors:
            case SimdKernel.Sve:
                CopyPortableVectors(destination, source);
                break;
            default:
                CopySoftware(destination, source);
                break;
        }
    }

    /// <summary>
    /// XORs a single repeated byte into <paramref name="destination"/> in place using the widest available kernel.
    /// <para>使用最宽的可用内核把一个重复字节就地异或进 <paramref name="destination"/>。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    public static void XorConstantInPlace(Span<byte> destination, byte value)
        => XorConstantKernel(destination, value, CurrentKernel());

    /// <summary>
    /// Adds every byte modulo 2^32 using the widest available kernel.
    /// <para>使用最宽的可用内核按模 2^32 累加每个字节。</para>
    /// </summary>
    /// <param name="data">Bytes to sum; an empty span returns <c>0</c>.<para>待累加的字节；空区间返回 <c>0</c>。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    public static uint SumBytes(ReadOnlySpan<byte> data)
        => SumBytesKernel(data, CurrentKernel());

    /// <summary>
    /// XOR-folds every native 16-bit word of <paramref name="words"/> into one accumulator using the widest available
    /// kernel.
    /// <para>使用最宽的可用内核把 <paramref name="words"/> 中的每个本机 16 位字异或折叠成一个累加值。</para>
    /// </summary>
    /// <remarks>
    /// The fold is endianness-neutral over native words: callers that need little-endian words must first cast the
    /// bytes on a little-endian processor.
    /// <para>折叠对本机字而言与字节序无关：需要小端字的调用方必须先在小端处理器上完成字节重解释。</para>
    /// </remarks>
    /// <param name="words">Native 16-bit words to fold; an empty span returns <c>0</c>.
    /// <para>待折叠的本机 16 位字；空区间返回 <c>0</c>。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    public static ushort XorFoldWords(ReadOnlySpan<ushort> words)
        => XorFoldWordsKernel(words, CurrentKernel());

    /// <summary>
    /// Gets whether the emitted LoongArch or RISC-V kernels are the active dispatch target for the byte-block
    /// primitives, so an algorithm with its own emitted kernel can skip building fallback tables first.
    /// <para>获取字节块原语当前是否分派到发射的 LoongArch 或 RISC-V 内核，使拥有自有发射内核的算法可以先跳过回退表构造。</para>
    /// </summary>
    public static bool NativeBlockDispatchActive
        => DispatchingKernel is SimdKernel.LoongArchVector or SimdKernel.RiscVVector;

    /// <summary>
    /// Adds <paramref name="source"/> into <paramref name="destination"/> byte by byte modulo 256, using the emitted
    /// LoongArch or RISC-V kernels when they are active and cross-platform vectors otherwise.
    /// <para>以模 256 逐字节把 <paramref name="source"/> 加进 <paramref name="destination"/>；发射内核生效时使用它，
    /// 否则使用跨平台向量。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to add; must have the same length as <paramref name="destination"/>.
    /// <para>参与相加的字节；长度必须与 <paramref name="destination"/> 相同。</para></param>
    /// <exception cref="ArgumentException">The two spans have different lengths.<para>两个区间长度不同。</para></exception>
    public static void AddInPlace(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length)
        {
            throw new ArgumentException("The source and destination must have equal lengths.", nameof(source));
        }

        if (!TryByteCombineNative(destination, source, subtract: false))
        {
            ByteCombinePortable(destination, source, subtract: false);
        }
    }

    /// <summary>
    /// Subtracts <paramref name="source"/> from <paramref name="destination"/> byte by byte modulo 256, using the
    /// emitted LoongArch or RISC-V kernels when they are active and cross-platform vectors otherwise.
    /// <para>以模 256 逐字节从 <paramref name="destination"/> 减去 <paramref name="source"/>；发射内核生效时使用它，
    /// 否则使用跨平台向量。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to subtract; must have the same length as <paramref name="destination"/>.
    /// <para>参与相减的字节；长度必须与 <paramref name="destination"/> 相同。</para></param>
    /// <exception cref="ArgumentException">The two spans have different lengths.<para>两个区间长度不同。</para></exception>
    public static void SubtractInPlace(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length)
        {
            throw new ArgumentException("The source and destination must have equal lengths.", nameof(source));
        }

        if (!TryByteCombineNative(destination, source, subtract: true))
        {
            ByteCombinePortable(destination, source, subtract: true);
        }
    }

    /// <summary>
    /// Sums 32-bit words modulo 2^32 through the emitted RISC-V kernel when it is active, otherwise through
    /// cross-platform vectors, and reports whether the emitted kernel handled the whole span.
    /// <para>发射的 RISC-V 内核生效时按模 2^32 累加 32 位字，否则用跨平台向量；并报告发射内核是否处理了整段。</para>
    /// </summary>
    /// <param name="words">Words to sum; an empty span yields <c>0</c>.<para>待累加的 32 位字；空区间返回
    /// <c>0</c>。</para></param>
    /// <param name="sum">Receives the sum modulo 2^32.<para>接收按模 2^32 的和。</para></param>
    /// <returns><see langword="true"/> when the emitted kernel consumed every word.
    /// <para>发射内核消费了全部字时为 <see langword="true"/>。</para></returns>
    internal static unsafe bool TrySumWords32(ReadOnlySpan<uint> words, out uint sum)
    {
        sum = 0;
        if (words.IsEmpty)
        {
            return false;
        }

        if (DispatchingKernel == SimdKernel.LoongArchVector && NativeVectorKernels.LoongArchExtraReady)
        {
            var chunk = NativeVectorKernels.LoongArchWide ? 8 : 4;
            fixed (uint* pointer = words)
            {
                if (((nuint)pointer & (nuint)(sizeof(uint) - 1)) != 0)
                {
                    return false;
                }

                var main = words.Length - (words.Length % chunk);
                var total = main == 0
                    ? 0u
                    : NativeVectorKernels.LoongArchWide
                        ? NativeVectorKernels.LoongArchSumWords32Wide(pointer, (nuint)main)
                        : NativeVectorKernels.LoongArchSumWords32Narrow(pointer, (nuint)main);
                for (var index = main; index < words.Length; index++)
                {
                    total += words[index];
                }

                sum = total;
                return true;
            }
        }

        if (DispatchingKernel != SimdKernel.RiscVVector || !NativeVectorKernels.RiscVReady)
        {
            return false;
        }

        fixed (uint* pointer = words)
        {
            if (((nuint)pointer & (nuint)(sizeof(uint) - 1)) != 0)
            {
                return false;
            }

            sum = NativeVectorKernels.RiscVSumWords32(pointer, (nuint)words.Length);
            return true;
        }
    }

    /// <summary>
    /// Advances a packed Adler-32 pair over a whole number of 32-byte blocks through the emitted kernel, and reports
    /// whether the emitted kernel handled the span.
    /// <para>经发射内核对整数个 32 字节块推进 Adler-32 的打包累加对，并报告发射内核是否处理了该区间。</para>
    /// </summary>
    /// <param name="data">Bytes to fold; its length must be a multiple of 32.<para>待折叠的字节；长度必须是 32 的倍数。</para></param>
    /// <param name="a">Low accumulator, updated in place.<para>低半部累加值，就地更新。</para></param>
    /// <param name="b">High accumulator, updated in place.<para>高半部累加值，就地更新。</para></param>
    /// <returns><see langword="true"/> when the emitted kernel consumed the span.
    /// <para>发射内核消费了该区间时为 <see langword="true"/>。</para></returns>
    internal static unsafe bool TryAdler32Blocks(ReadOnlySpan<byte> data, ref uint a, ref uint b)
    {
        if (data.IsEmpty)
        {
            return true;
        }

        if ((data.Length & 31) != 0)
        {
            return false;
        }

        if (DispatchingKernel == SimdKernel.LoongArchVector && NativeVectorKernels.LoongArchExtraReady)
        {
            var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
            fixed (byte* pointer = data)
            {
                if (((nuint)pointer & (nuint)(width - 1)) != 0)
                {
                    return false;
                }

                Span<byte> weights = stackalloc byte[96];
                fixed (byte* weightBase = weights)
                {
                    var align = (int)(((nuint)0 - (nuint)weightBase) & (nuint)(width - 1));
                    var weightPointer = weightBase + align;
                    for (var index = 0; index < 32; index++)
                    {
                        weightPointer[index] = (byte)(32 - index);
                    }

                    uint* adlerOutput = stackalloc uint[2];
                    adlerOutput[0] = a;
                    adlerOutput[1] = b;
                    if (NativeVectorKernels.LoongArchWide)
                    {
                        NativeVectorKernels.LoongArchAdler32Wide(pointer, (nuint)data.Length, a, b, weightPointer, adlerOutput);
                    }
                    else
                    {
                        NativeVectorKernels.LoongArchAdler32Narrow(pointer, (nuint)data.Length, a, b, weightPointer, adlerOutput);
                    }

                    a = adlerOutput[0];
                    b = adlerOutput[1];
                }
            }

            return true;
        }

        if (DispatchingKernel != SimdKernel.RiscVVector || !NativeVectorKernels.RiscVReady)
        {
            return false;
        }

        uint* output = stackalloc uint[2];
        output[0] = a;
        output[1] = b;
        fixed (byte* pointer = data)
        {
            NativeVectorKernels.RiscVAdler32(pointer, (nuint)data.Length, a, b, output);
        }

        a = output[0];
        b = output[1];
        return true;
    }

    /// <summary>
    /// XORs <paramref name="source"/> scaled by a GF(2^8) coefficient into <paramref name="destination"/> through the
    /// emitted RISC-V kernel, using the caller-supplied 16-entry nibble tables, and reports whether it ran.
    /// <para>经发射的 RISC-V 内核，用调用方提供的 16 项半字节表把按 GF(2^8) 系数缩放后的 <paramref name="source"/>
    /// 异或进 <paramref name="destination"/>，并报告是否执行。</para>
    /// </summary>
    /// <param name="destination">Row the scaled source is XORed into.<para>被异或的目标行。</para></param>
    /// <param name="source">Row of field elements to scale; same length as <paramref name="destination"/>.
    /// <para>要缩放的域元素行；长度与 <paramref name="destination"/> 相同。</para></param>
    /// <param name="lowTable">Sixteen products of the coefficient with the low nibble.<para>系数与低半字节的十六个积。</para></param>
    /// <param name="highTable">Sixteen products of the coefficient with the high nibble.<para>系数与高半字节的十六个积。</para></param>
    /// <returns><see langword="true"/> when the emitted kernel consumed the span.
    /// <para>发射内核消费了该区间时为 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentException">The spans differ in length or a table is not sixteen bytes.
    /// <para>区间长度不同，或某张表不是十六字节。</para></exception>
    public static unsafe bool TryXorMultiplyConstant(
        Span<byte> destination,
        ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> lowTable,
        ReadOnlySpan<byte> highTable)
    {
        if (destination.Length != source.Length)
        {
            throw new ArgumentException("The source and destination must have equal lengths.", nameof(source));
        }

        if (lowTable.Length != 16 || highTable.Length != 16)
        {
            throw new ArgumentException("Both nibble tables must contain sixteen bytes.", nameof(lowTable));
        }

        if (source.IsEmpty)
        {
            return true;
        }

        if (DispatchingKernel == SimdKernel.LoongArchVector && NativeVectorKernels.LoongArchExtraReady)
        {
            var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
            if ((source.Length & (width - 1)) != 0)
            {
                return false;
            }

            fixed (byte* destinationPointer = destination)
            fixed (byte* sourcePointer = source)
            {
                if ((((nuint)destinationPointer | (nuint)sourcePointer) & (nuint)(width - 1)) != 0)
                {
                    return false;
                }

                Span<byte> tables = stackalloc byte[96];
                fixed (byte* tableBase = tables)
                {
                    var align = (int)(((nuint)0 - (nuint)tableBase) & (nuint)(width - 1));
                    var lowPointer = tableBase + align;
                    var highPointer = lowPointer + 32;
                    for (var index = 0; index < 16; index++)
                    {
                        lowPointer[index] = lowTable[index];
                        lowPointer[index + 16] = lowTable[index];
                        highPointer[index] = highTable[index];
                        highPointer[index + 16] = highTable[index];
                    }

                    if (NativeVectorKernels.LoongArchWide)
                    {
                        NativeVectorKernels.LoongArchGfMulXorWide(destinationPointer, sourcePointer, lowPointer, highPointer, (nuint)source.Length);
                    }
                    else
                    {
                        NativeVectorKernels.LoongArchGfMulXorNarrow(destinationPointer, sourcePointer, lowPointer, highPointer, (nuint)source.Length);
                    }
                }
            }

            return true;
        }

        if (DispatchingKernel != SimdKernel.RiscVVector || !NativeVectorKernels.RiscVReady)
        {
            return false;
        }

        fixed (byte* destinationPointer = destination)
        fixed (byte* sourcePointer = source)
        fixed (byte* lowPointer = lowTable)
        fixed (byte* highPointer = highTable)
        {
            NativeVectorKernels.RiscVGfMulXor(
                destinationPointer, sourcePointer, lowPointer, highPointer, (nuint)source.Length);
        }

        return true;
    }

    private static unsafe bool TryByteCombineNative(Span<byte> destination, ReadOnlySpan<byte> source, bool subtract)
    {
        if (destination.IsEmpty)
        {
            return true;
        }

        if (DispatchingKernel == SimdKernel.LoongArchVector && NativeVectorKernels.LoongArchExtraReady)
        {
            var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
            fixed (byte* destinationPointer = destination)
            fixed (byte* sourcePointer = source)
            {
                if ((((nuint)destinationPointer ^ (nuint)sourcePointer) & (nuint)(width - 1)) != 0)
                {
                    return false;
                }

                var head = (int)(((nuint)0 - (nuint)destinationPointer) & (nuint)(width - 1));
                if (head > destination.Length)
                {
                    return false;
                }

                for (var index = 0; index < head; index++)
                {
                    destination[index] = subtract
                        ? (byte)(destination[index] - source[index])
                        : (byte)(destination[index] + source[index]);
                }

                var middle = (destination.Length - head) & ~(width - 1);
                if (middle != 0)
                {
                    if (NativeVectorKernels.LoongArchWide)
                    {
                        if (subtract)
                        {
                            NativeVectorKernels.LoongArchSubBytesWide(destinationPointer + head, sourcePointer + head, (nuint)middle);
                        }
                        else
                        {
                            NativeVectorKernels.LoongArchAddBytesWide(destinationPointer + head, sourcePointer + head, (nuint)middle);
                        }
                    }
                    else
                    {
                        if (subtract)
                        {
                            NativeVectorKernels.LoongArchSubBytesNarrow(destinationPointer + head, sourcePointer + head, (nuint)middle);
                        }
                        else
                        {
                            NativeVectorKernels.LoongArchAddBytesNarrow(destinationPointer + head, sourcePointer + head, (nuint)middle);
                        }
                    }
                }

                for (var index = head + middle; index < destination.Length; index++)
                {
                    destination[index] = subtract
                        ? (byte)(destination[index] - source[index])
                        : (byte)(destination[index] + source[index]);
                }
            }

            return true;
        }

        if (DispatchingKernel != SimdKernel.RiscVVector || !NativeVectorKernels.RiscVReady)
        {
            return false;
        }

        fixed (byte* destinationPointer = destination)
        fixed (byte* sourcePointer = source)
        {
            if (subtract)
            {
                NativeVectorKernels.RiscVSubBytes(destinationPointer, sourcePointer, (nuint)destination.Length);
            }
            else
            {
                NativeVectorKernels.RiscVAddBytes(destinationPointer, sourcePointer, (nuint)destination.Length);
            }
        }

        return true;
    }

    private static void ByteCombinePortable(Span<byte> destination, ReadOnlySpan<byte> source, bool subtract)
    {
        var offset = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var width = Vector<byte>.Count;
            for (; offset + width <= destination.Length; offset += width)
            {
                var left = new Vector<byte>(destination.Slice(offset, width));
                var right = new Vector<byte>(source.Slice(offset, width));
                var result = subtract ? Vector.Subtract(left, right) : Vector.Add(left, right);
                result.CopyTo(destination.Slice(offset, width));
            }
        }

        for (; offset < destination.Length; offset++)
        {
            destination[offset] = subtract
                ? (byte)(destination[offset] - source[offset])
                : (byte)(destination[offset] + source[offset]);
        }
    }

    /// <summary>
    /// XORs two equal-length spans through one specific kernel, falling back to the scalar loop when that kernel is
    /// unavailable on the running processor.
    /// <para>用指定内核异或两个等长区间；该内核在本机不可用时回退到标量循环。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in; must have the same length as <paramref name="destination"/>.
    /// <para>参与异或的字节；长度必须与 <paramref name="destination"/> 相同。</para></param>
    /// <param name="kernel">Kernel to exercise.<para>要执行的内核。</para></param>
    internal static void XorKernel(Span<byte> destination, ReadOnlySpan<byte> source, SimdKernel kernel)
    {
        switch (kernel)
        {
            case SimdKernel.Avx2:
                XorAvx2(destination, source);
                break;
            case SimdKernel.Sve:
                XorSve(destination, source);
                break;
            case SimdKernel.LoongArchVector:
                XorLoongArchVector(destination, source);
                break;
            case SimdKernel.RiscVVector:
                XorRiscVVector(destination, source);
                break;
            case SimdKernel.Vector512:
                XorVector512(destination, source);
                break;
            case SimdKernel.Vector256:
                XorVector256(destination, source);
                break;
            case SimdKernel.Vector128:
                XorVector128(destination, source);
                break;
            case SimdKernel.PortableVectors:
                XorPortableVectors(destination, source);
                break;
            default:
                XorSoftware(destination, source);
                break;
        }
    }

    /// <summary>
    /// XORs a repeated byte through one specific kernel, falling back to the scalar loop when that kernel is
    /// unavailable on the running processor.
    /// <para>用指定内核异或重复字节；该内核在本机不可用时回退到标量循环。</para>
    /// </summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    /// <param name="kernel">Kernel to exercise.<para>要执行的内核。</para></param>
    internal static void XorConstantKernel(Span<byte> destination, byte value, SimdKernel kernel)
    {
        switch (kernel)
        {
            case SimdKernel.Avx2:
                XorConstantAvx2(destination, value);
                break;
            case SimdKernel.Sve:
                XorConstantSve(destination, value);
                break;
            case SimdKernel.LoongArchVector:
                XorConstantLoongArchVector(destination, value);
                break;
            case SimdKernel.RiscVVector:
                XorConstantRiscVVector(destination, value);
                break;
            case SimdKernel.Vector512:
                XorConstantVector512(destination, value);
                break;
            case SimdKernel.Vector256:
                XorConstantVector256(destination, value);
                break;
            case SimdKernel.Vector128:
                XorConstantVector128(destination, value);
                break;
            case SimdKernel.PortableVectors:
                XorConstantPortableVectors(destination, value);
                break;
            default:
                XorConstantSoftware(destination, value);
                break;
        }
    }

    /// <summary>
    /// Sums bytes through one specific kernel, falling back to the scalar loop when that kernel is unavailable.
    /// <para>用指定内核累加字节；该内核不可用时回退到标量循环。</para>
    /// </summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <param name="kernel">Kernel to exercise.<para>要执行的内核。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    internal static uint SumBytesKernel(ReadOnlySpan<byte> data, SimdKernel kernel) => kernel switch
    {
        SimdKernel.Avx2 => SumBytesAvx2(data),
        SimdKernel.Vector512 => SumBytesVector512(data),
        SimdKernel.Vector256 => SumBytesVector256(data),
        SimdKernel.Vector128 => SumBytesVector128(data),
        SimdKernel.LoongArchVector => SumBytesLoongArchVector(data),
        SimdKernel.RiscVVector => SumBytesRiscVVector(data),
        SimdKernel.Sve or SimdKernel.PortableVectors => SumBytesPortableVectors(data),
        _ => SumBytesSoftware(data),
    };

    /// <summary>
    /// XOR-folds native 16-bit words through one specific kernel, falling back to the scalar loop when that kernel
    /// is unavailable on the running processor.
    /// <para>用指定内核异或折叠本机 16 位字；该内核不可用时回退到标量循环。</para>
    /// </summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <param name="kernel">Kernel to exercise.<para>要执行的内核。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    internal static ushort XorFoldWordsKernel(ReadOnlySpan<ushort> words, SimdKernel kernel) => kernel switch
    {
        SimdKernel.Avx2 => XorFoldWordsAvx2(words),
        SimdKernel.Vector512 => XorFoldWordsVector512(words),
        SimdKernel.Vector256 => XorFoldWordsVector256(words),
        SimdKernel.Vector128 => XorFoldWordsVector128(words),
        SimdKernel.LoongArchVector => XorFoldWordsLoongArchVector(words),
        SimdKernel.RiscVVector => XorFoldWordsRiscVVector(words),
        SimdKernel.Sve or SimdKernel.PortableVectors => XorFoldWordsPortableVectors(words),
        _ => XorFoldWordsSoftware(words),
    };

    /// <summary>Returns the scalar loop when either fallback switch is set; otherwise the selected kernel.
    /// <para>任一回退开关打开时返回标量循环，否则返回所选内核。</para></summary>
    /// <returns>The kernel used by the public entry points.<para>公共入口使用的内核。</para></returns>
    /// <summary>
    /// Reports whether the process-wide instruction-set ceiling permits an algorithm-level kernel of the given family.
    /// Algorithm-specific SIMD paths (Adler32, CRC, AVB FEC, NV12) keep their own dispatch but must honour this ceiling
    /// so the settings page reflects their real behaviour.
    /// <para>报告进程级指令族上限是否允许给定族的算法级内核。Adler32、CRC、AVB FEC 与 NV12 保留各自分派，
    /// 但必须遵守该上限，使设置页与实际行为一致。</para>
    /// </summary>
    /// <param name="family">The family required by the candidate kernel. <para>候选内核要求的指令族。</para></param>
    /// <returns><see langword="true"/> when the kernel may run. <para>内核可以运行时为 <see langword="true"/>。</para></returns>
    public static bool IsFamilyAllowed(SimdIsa family)
    {
        if (ForceSoftwareFallback || ProcessSoftwareFallback)
        {
            return false;
        }

        var ceiling = s_processIsaCeiling;
        if (ceiling == SimdIsa.None)
        {
            return true;
        }

        var familyIndex = -1;
        var ceilingIndex = -1;
        for (var index = 0; index < DispatchOrder.Count; index++)
        {
            if (DispatchOrder[index] == family)
            {
                familyIndex = index;
            }

            if (DispatchOrder[index] == ceiling)
            {
                ceilingIndex = index;
            }
        }

        return familyIndex >= 0 && ceilingIndex >= 0 && familyIndex >= ceilingIndex;
    }

    private static SimdKernel CurrentKernel() => DispatchingKernel;

    /// <summary>Selects the widest kernel the processor and runtime can execute. On LoongArch64 and RiscV64 the JIT
    /// has no vector backend, so the runtime-emitted native kernels are probed first and the cross-platform chain below
    /// stays on the scalar loop there.
    /// <para>选择处理器与运行时能执行的最宽内核。LoongArch64 与 RiscV64 上 JIT 没有向量后端，因此先探测运行时
    /// 发射的原生内核，下方的跨平台链条在这些平台上保持在标量循环。</para></summary>
    /// <returns>The selected kernel.<para>选定的内核。</para></returns>
    private static SimdKernel SelectKernel()
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.LoongArch64 && NativeVectorKernels.TryActivateLoongArch())
        {
            return SimdKernel.LoongArchVector;
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.RiscV64 && NativeVectorKernels.TryActivateRiscV())
        {
            return SimdKernel.RiscVVector;
        }

        if (ArmSve.IsSupported && Vector.IsHardwareAccelerated)
        {
            return SimdKernel.Sve;
        }

        if (Vector512.IsHardwareAccelerated
            && (Avx512F.IsSupported || Avx512BW.IsSupported || Avx10v1.V512.IsSupported || Avx10v2.V512.IsSupported))
        {
            return SimdKernel.Vector512;
        }

        if (Avx2.IsSupported)
        {
            return SimdKernel.Avx2;
        }

        if (Vector256.IsHardwareAccelerated)
        {
            return SimdKernel.Vector256;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            return SimdKernel.Vector128;
        }

        return Vector.IsHardwareAccelerated ? SimdKernel.PortableVectors : SimdKernel.Software;
    }

    /// <summary>XORs byte by byte; the software fallback used by every kernel for its trailing remainder.
    /// <para>逐字节异或；所有内核的尾部余数与软件回退都走这里。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorSoftware(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] ^= source[index];
        }
    }

    private static void CopySoftware(Span<byte> destination, ReadOnlySpan<byte> source)
        => source.CopyTo(destination);

    private static void CopyVector128(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            CopySoftware(destination, source);
            return;
        }

        var width = Vector128<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            Vector128.Create(source.Slice(offset, width)).CopyTo(destination.Slice(offset, width));
        }

        CopySoftware(destination[offset..], source[offset..]);
    }

    private static void CopyPortableVectors(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector.IsHardwareAccelerated)
        {
            CopySoftware(destination, source);
            return;
        }

        var width = Vector<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            new Vector<byte>(source.Slice(offset, width)).CopyTo(destination.Slice(offset, width));
        }

        CopySoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs one repeated byte into every position with a platform-independent loop.
    /// <para>用平台无关循环把重复字节异或到每个位置。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantSoftware(Span<byte> destination, byte value)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] ^= value;
        }
    }

    /// <summary>Adds every byte with a platform-independent loop, wrapping modulo 2^32.
    /// <para>用平台无关循环按模 2^32 累加每个字节。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesSoftware(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        foreach (var value in data)
        {
            sum += value;
        }

        return sum;
    }

    /// <summary>XORs whole 512-bit blocks, then the scalar tail.
    /// <para>先异或完整的 512 位块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorVector512(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector512.IsHardwareAccelerated)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector512<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var left = Vector512.Create(destination.Slice(offset, width));
            var right = Vector512.Create(source.Slice(offset, width));
            (left ^ right).CopyTo(destination.Slice(offset, width));
        }

        XorSoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs whole 256-bit blocks, then the scalar tail.
    /// <para>先异或完整的 256 位块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorVector256(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var left = Vector256.Create(destination.Slice(offset, width));
            var right = Vector256.Create(source.Slice(offset, width));
            (left ^ right).CopyTo(destination.Slice(offset, width));
        }

        XorSoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs whole 128-bit blocks, then the scalar tail.
    /// <para>先异或完整的 128 位块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorVector128(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector128<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var left = Vector128.Create(destination.Slice(offset, width));
            var right = Vector128.Create(source.Slice(offset, width));
            (left ^ right).CopyTo(destination.Slice(offset, width));
        }

        XorSoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs whole runtime-sized blocks, which the JIT lowers to the best available register width.
    /// <para>按运行时决定的块宽异或，由 JIT 降级到最宽的可用寄存器。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorPortableVectors(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Vector.IsHardwareAccelerated)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var left = new Vector<byte>(destination.Slice(offset, width));
            var right = new Vector<byte>(source.Slice(offset, width));
            Vector.Xor(left, right).CopyTo(destination.Slice(offset, width));
        }

        XorSoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs scalable SVE vectors whose width is determined by the processor at run time.
    /// <para>按处理器运行时决定的宽度异或可伸缩 SVE 向量。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorSve(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!ArmSve.IsSupported || !Vector.IsHardwareAccelerated)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector<byte>.Count;
        ref var target = ref MemoryMarshal.GetReference(destination);
        ref readonly var input = ref MemoryMarshal.GetReference(source);
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var left = Vector.LoadUnsafe(in target, (nuint)offset);
            var right = Vector.LoadUnsafe(in input, (nuint)offset);
            Vector.StoreUnsafe(ArmSve.Xor(left, right), ref target, (nuint)offset);
        }

        XorSoftware(destination[offset..], source[offset..]);
    }

    /// <summary>XORs a repeated 512-bit constant into whole blocks, then the scalar tail.
    /// <para>先把重复的 512 位常量异或进完整块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantVector512(Span<byte> destination, byte value)
    {
        if (!Vector512.IsHardwareAccelerated)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = Vector512.Create(value);
        var width = Vector512<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Vector512.Create(destination.Slice(offset, width));
            (block ^ constant).CopyTo(destination.Slice(offset, width));
        }

        XorConstantSoftware(destination[offset..], value);
    }

    /// <summary>XORs a repeated 256-bit constant into whole blocks, then the scalar tail.
    /// <para>先把重复的 256 位常量异或进完整块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantVector256(Span<byte> destination, byte value)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = Vector256.Create(value);
        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Vector256.Create(destination.Slice(offset, width));
            (block ^ constant).CopyTo(destination.Slice(offset, width));
        }

        XorConstantSoftware(destination[offset..], value);
    }

    /// <summary>XORs a repeated 128-bit constant into whole blocks, then the scalar tail.
    /// <para>先把重复的 128 位常量异或进完整块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantVector128(Span<byte> destination, byte value)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = Vector128.Create(value);
        var width = Vector128<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Vector128.Create(destination.Slice(offset, width));
            (block ^ constant).CopyTo(destination.Slice(offset, width));
        }

        XorConstantSoftware(destination[offset..], value);
    }

    /// <summary>XORs a repeated runtime-sized constant into whole blocks, then the scalar tail.
    /// <para>先把重复的运行时宽度常量异或进完整块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantPortableVectors(Span<byte> destination, byte value)
    {
        if (!Vector.IsHardwareAccelerated)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = new Vector<byte>(value);
        var width = Vector<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = new Vector<byte>(destination.Slice(offset, width));
            Vector.Xor(block, constant).CopyTo(destination.Slice(offset, width));
        }

        XorConstantSoftware(destination[offset..], value);
    }

    /// <summary>XORs a repeated scalable SVE constant into whole vectors, then the scalar tail.
    /// <para>先把重复的可伸缩 SVE 常量异或进完整向量，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantSve(Span<byte> destination, byte value)
    {
        if (!ArmSve.IsSupported || !Vector.IsHardwareAccelerated)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = new Vector<byte>(value);
        var width = Vector<byte>.Count;
        ref var target = ref MemoryMarshal.GetReference(destination);
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Vector.LoadUnsafe(in target, (nuint)offset);
            Vector.StoreUnsafe(ArmSve.Xor(block, constant), ref target, (nuint)offset);
        }

        XorConstantSoftware(destination[offset..], value);
    }

    /// <summary>XORs the whole-buffer middle through the emitted LoongArch kernels; the scalar loop peels the head
    /// until both pointers share the natural alignment of the active width and drains every trailing byte.
    /// <para>用发射的 LoongArch 内核处理整段中段；标量循环剥离头部直到两个指针都达到激活宽度的自然对齐，
    /// 并排干全部尾部字节。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    /// <remarks>
    /// The LoongArch vector loads need naturally aligned addresses, so when the two buffers cannot be brought to
    /// that alignment by one common head the whole call stays on the scalar loop.
    /// <para>LoongArch 向量访存需要自然对齐的地址，因此当两个缓冲区无法经同一段头部对齐时，整次调用都走标量循环。</para>
    /// </remarks>
    private static unsafe void XorLoongArchVector(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!NativeVectorKernels.LoongArchReady)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
        fixed (byte* destinationPointer = destination)
        fixed (byte* sourcePointer = source)
        {
            if ((((nuint)destinationPointer ^ (nuint)sourcePointer) & (nuint)(width - 1)) != 0)
            {
                XorSoftware(destination, source);
                return;
            }

            var head = (int)(((nuint)0 - (nuint)destinationPointer) & (nuint)(width - 1));
            if (head > destination.Length)
            {
                XorSoftware(destination, source);
                return;
            }

            XorSoftware(destination[..head], source[..head]);
            var middle = (destination.Length - head) & ~(width - 1);
            if (middle != 0)
            {
                if (NativeVectorKernels.LoongArchWide)
                {
                    NativeVectorKernels.LoongArchXor256(destinationPointer + head, sourcePointer + head, (nuint)middle);
                }
                else
                {
                    NativeVectorKernels.LoongArchXor128(destinationPointer + head, sourcePointer + head, (nuint)middle);
                }
            }

            XorSoftware(destination[(head + middle)..], source[(head + middle)..]);
        }
    }

    /// <summary>XORs the whole buffer through the emitted RISC-V kernels; byte elements never need alignment, so no
    /// head peeling is required and the length-agnostic loop drains the tail itself.
    /// <para>用发射的 RISC-V 内核处理整段缓冲；字节元素无需对齐，因此不需要剥离头部，长度无关循环自行处理尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static unsafe void XorRiscVVector(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!NativeVectorKernels.RiscVReady)
        {
            XorSoftware(destination, source);
            return;
        }

        fixed (byte* destinationPointer = destination)
        fixed (byte* sourcePointer = source)
        {
            NativeVectorKernels.RiscVXor(destinationPointer, sourcePointer, (nuint)destination.Length);
        }
    }

    /// <summary>XORs a repeated byte through the emitted LoongArch kernels with the same head and tail handling as
    /// <see cref="XorLoongArchVector"/>.
    /// <para>经发射的 LoongArch 内核异或重复字节，头尾处理与 <see cref="XorLoongArchVector"/> 相同。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static unsafe void XorConstantLoongArchVector(Span<byte> destination, byte value)
    {
        if (!NativeVectorKernels.LoongArchReady)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
        fixed (byte* destinationPointer = destination)
        {
            var head = (int)(((nuint)0 - (nuint)destinationPointer) & (nuint)(width - 1));
            if (head > destination.Length)
            {
                XorConstantSoftware(destination, value);
                return;
            }

            XorConstantSoftware(destination[..head], value);
            var middle = (destination.Length - head) & ~(width - 1);
            if (middle != 0)
            {
                if (NativeVectorKernels.LoongArchWide)
                {
                    NativeVectorKernels.LoongArchXorConstant256(destinationPointer + head, value, (nuint)middle);
                }
                else
                {
                    NativeVectorKernels.LoongArchXorConstant128(destinationPointer + head, value, (nuint)middle);
                }
            }

            XorConstantSoftware(destination[(head + middle)..], value);
        }
    }

    /// <summary>XORs a repeated byte through the emitted RISC-V kernels over the whole buffer.
    /// <para>经发射的 RISC-V 内核对整段缓冲异或重复字节。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static unsafe void XorConstantRiscVVector(Span<byte> destination, byte value)
    {
        if (!NativeVectorKernels.RiscVReady)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        fixed (byte* destinationPointer = destination)
        {
            NativeVectorKernels.RiscVXorConstant(destinationPointer, value, (nuint)destination.Length);
        }
    }

    /// <summary>Sums bytes through the emitted LoongArch kernels over the aligned middle, adding the scalar head and
    /// tail sums modulo 2^32.
    /// <para>用发射的 LoongArch 内核对对齐中段累加字节，头尾标量和按模 2^32 相加。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static unsafe uint SumBytesLoongArchVector(ReadOnlySpan<byte> data)
    {
        if (!NativeVectorKernels.LoongArchReady || data.Length == 0)
        {
            return SumBytesSoftware(data);
        }

        var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
        fixed (byte* dataPointer = data)
        {
            var head = (int)(((nuint)0 - (nuint)dataPointer) & (nuint)(width - 1));
            if (head > data.Length)
            {
                return SumBytesSoftware(data);
            }

            var headSum = SumBytesSoftware(data[..head]);
            var middle = (data.Length - head) & ~(width - 1);
            var middleSum = middle == 0
                ? 0u
                : NativeVectorKernels.LoongArchWide
                    ? NativeVectorKernels.LoongArchSum256(dataPointer + head, (nuint)middle)
                    : NativeVectorKernels.LoongArchSum128(dataPointer + head, (nuint)middle);
            return unchecked(headSum + middleSum + SumBytesSoftware(data[(head + middle)..]));
        }
    }

    /// <summary>Sums bytes through the emitted RISC-V kernels over the whole buffer.
    /// <para>用发射的 RISC-V 内核对整段缓冲累加字节。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static unsafe uint SumBytesRiscVVector(ReadOnlySpan<byte> data)
    {
        if (!NativeVectorKernels.RiscVReady || data.Length == 0)
        {
            return SumBytesSoftware(data);
        }

        fixed (byte* dataPointer = data)
        {
            return NativeVectorKernels.RiscVSum(dataPointer, (nuint)data.Length);
        }
    }

    /// <summary>XOR-folds native 16-bit words through the emitted LoongArch kernels over the aligned middle, with
    /// the scalar loop covering an unaligned start and the trailing words.
    /// <para>用发射的 LoongArch 内核折叠对齐中段的本机 16 位字，未对齐起始与尾部字交给标量循环。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static unsafe ushort XorFoldWordsLoongArchVector(ReadOnlySpan<ushort> words)
    {
        if (!NativeVectorKernels.LoongArchReady || words.Length == 0)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = NativeVectorKernels.LoongArchWide ? 32 : 16;
        fixed (ushort* wordPointer = words)
        {
            if (((nuint)wordPointer & 1) != 0)
            {
                return XorFoldWordsSoftware(words);
            }

            var headBytes = (int)(((nuint)0 - (nuint)wordPointer) & (nuint)(width - 1));
            var totalBytes = words.Length * 2;
            if (headBytes > totalBytes)
            {
                return XorFoldWordsSoftware(words);
            }

            var headWords = headBytes / 2;
            var headFold = XorFoldWordsSoftware(words[..headWords]);
            var middleBytes = (totalBytes - headBytes) & ~(width - 1);
            var middleFold = middleBytes == 0
                ? (ushort)0
                : NativeVectorKernels.LoongArchWide
                    ? NativeVectorKernels.LoongArchXorFold256(wordPointer + headWords, (nuint)(middleBytes / 2))
                    : NativeVectorKernels.LoongArchXorFold128(wordPointer + headWords, (nuint)(middleBytes / 2));
            return (ushort)(headFold ^ middleFold ^ XorFoldWordsSoftware(words[(headWords + (middleBytes / 2))..]));
        }
    }

    /// <summary>XOR-folds native 16-bit words through the emitted RISC-V kernels over the whole span; a span that
    /// starts on an odd byte address stays on the scalar loop because 16-bit elements need two-byte alignment.
    /// <para>用发射的 RISC-V 内核折叠整段本机 16 位字；起始字节地址为奇数的区间保持标量循环，
    /// 因为 16 位元素需要两字节对齐。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static unsafe ushort XorFoldWordsRiscVVector(ReadOnlySpan<ushort> words)
    {
        if (!NativeVectorKernels.RiscVReady || words.Length == 0)
        {
            return XorFoldWordsSoftware(words);
        }

        fixed (ushort* wordPointer = words)
        {
            if (((nuint)wordPointer & 1) != 0)
            {
                return XorFoldWordsSoftware(words);
            }

            return NativeVectorKernels.RiscVXorFold(wordPointer, (nuint)words.Length);
        }
    }

    /// <summary>Sums bytes widened into 32-bit lanes of a 512-bit register.
    /// <para>把字节扩宽到 512 位寄存器的 32 位通道后累加。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesVector512(ReadOnlySpan<byte> data)
    {
        if (!Vector512.IsHardwareAccelerated)
        {
            return SumBytesSoftware(data);
        }

        var accumulator = Vector512<uint>.Zero;
        var width = Vector512<byte>.Count;
        var offset = 0;
        for (; offset + width <= data.Length; offset += width)
        {
            var bytes = Vector512.Create(data.Slice(offset, width));
            (var lower, var upper) = Vector512.Widen(bytes);
            (var first, var second) = Vector512.Widen(lower);
            (var third, var fourth) = Vector512.Widen(upper);
            accumulator += first + second + third + fourth;
        }

        return ReduceVector512(accumulator, data[offset..]);
    }

    /// <summary>Sums bytes widened into 32-bit lanes of a 256-bit register.
    /// <para>把字节扩宽到 256 位寄存器的 32 位通道后累加。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesVector256(ReadOnlySpan<byte> data)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            return SumBytesSoftware(data);
        }

        var accumulator = Vector256<uint>.Zero;
        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= data.Length; offset += width)
        {
            var bytes = Vector256.Create(data.Slice(offset, width));
            (var lower, var upper) = Vector256.Widen(bytes);
            (var first, var second) = Vector256.Widen(lower);
            (var third, var fourth) = Vector256.Widen(upper);
            accumulator += first + second + third + fourth;
        }

        return ReduceVector256(accumulator, data[offset..]);
    }

    /// <summary>Sums bytes widened into 32-bit lanes of a 128-bit register.
    /// <para>把字节扩宽到 128 位寄存器的 32 位通道后累加。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesVector128(ReadOnlySpan<byte> data)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            return SumBytesSoftware(data);
        }

        var accumulator = Vector128<uint>.Zero;
        var width = Vector128<byte>.Count;
        var offset = 0;
        for (; offset + width <= data.Length; offset += width)
        {
            var bytes = Vector128.Create(data.Slice(offset, width));
            (var lower, var upper) = Vector128.Widen(bytes);
            (var first, var second) = Vector128.Widen(lower);
            (var third, var fourth) = Vector128.Widen(upper);
            accumulator += first + second + third + fourth;
        }

        return ReduceVector128(accumulator, data[offset..]);
    }

    /// <summary>Sums bytes widened into 32-bit lanes whose width the runtime chooses, including SVE hosts.
    /// <para>按运行时决定的通道宽度把字节扩宽到 32 位通道后累加，SVE 主机也走此路径。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesPortableVectors(ReadOnlySpan<byte> data)
    {
        if (!Vector.IsHardwareAccelerated)
        {
            return SumBytesSoftware(data);
        }

        var accumulator = Vector<uint>.Zero;
        var width = Vector<byte>.Count;
        var offset = 0;
        for (; offset + width <= data.Length; offset += width)
        {
            var bytes = new Vector<byte>(data.Slice(offset, width));
            Vector.Widen(bytes, out Vector<ushort> lower, out Vector<ushort> upper);
            Vector.Widen(lower, out Vector<uint> first, out Vector<uint> second);
            Vector.Widen(upper, out Vector<uint> third, out Vector<uint> fourth);
            accumulator += first + second + third + fourth;
        }

        uint sum = 0;
        for (var lane = 0; lane < Vector<uint>.Count; lane++)
        {
            sum += accumulator[lane];
        }

        return sum + SumBytesSoftware(data[offset..]);
    }

    /// <summary>XOR-folds words with a platform-independent loop, the software fallback used by every kernel for its remainder.
    /// <para>用平台无关循环折叠字；所有内核的尾部余数与软件回退都走这里。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsSoftware(ReadOnlySpan<ushort> words)
    {
        ushort checksum = 0;
        foreach (var word in words)
        {
            checksum ^= word;
        }

        return checksum;
    }

    /// <summary>XOR-folds whole 512-bit word blocks, then the scalar tail.
    /// <para>先折叠完整的 512 位字块，再以标量收尾。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsVector512(ReadOnlySpan<ushort> words)
    {
        if (!Vector512.IsHardwareAccelerated)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = Vector512<ushort>.Count;
        var accumulator = Vector512<ushort>.Zero;
        var index = 0;
        for (; index + width <= words.Length; index += width)
        {
            accumulator ^= Vector512.Create(words.Slice(index, width));
        }

        return (ushort)(ReduceWords512(accumulator) ^ XorFoldWordsSoftware(words[index..]));
    }

    /// <summary>XOR-folds whole 256-bit word blocks, then the scalar tail.
    /// <para>先折叠完整的 256 位字块，再以标量收尾。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsVector256(ReadOnlySpan<ushort> words)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = Vector256<ushort>.Count;
        var accumulator = Vector256<ushort>.Zero;
        var index = 0;
        for (; index + width <= words.Length; index += width)
        {
            accumulator ^= Vector256.Create(words.Slice(index, width));
        }

        return (ushort)(ReduceWords256(accumulator) ^ XorFoldWordsSoftware(words[index..]));
    }

    /// <summary>XOR-folds whole 128-bit word blocks, then the scalar tail.
    /// <para>先折叠完整的 128 位字块，再以标量收尾。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsVector128(ReadOnlySpan<ushort> words)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = Vector128<ushort>.Count;
        var accumulator = Vector128<ushort>.Zero;
        var index = 0;
        for (; index + width <= words.Length; index += width)
        {
            accumulator ^= Vector128.Create(words.Slice(index, width));
        }

        return (ushort)(ReduceWords128(accumulator) ^ XorFoldWordsSoftware(words[index..]));
    }

    /// <summary>XOR-folds runtime-sized word blocks, which the JIT lowers to the widest available register width.
    /// <para>按运行时决定的块宽折叠字，由 JIT 降级到最宽的可用寄存器。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsPortableVectors(ReadOnlySpan<ushort> words)
    {
        if (!Vector.IsHardwareAccelerated)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = Vector<ushort>.Count;
        var accumulator = Vector<ushort>.Zero;
        var index = 0;
        for (; index + width <= words.Length; index += width)
        {
            accumulator ^= new Vector<ushort>(words.Slice(index, width));
        }

        ushort folded = 0;
        for (var lane = 0; lane < width; lane++)
        {
            folded ^= accumulator[lane];
        }

        return (ushort)(folded ^ XorFoldWordsSoftware(words[index..]));
    }

    /// <summary>Horizontally XORs the 512-bit lanes. <para>横向异或 512 位通道。</para></summary>
    /// <param name="accumulator">Lane accumulators.<para>通道累加值。</para></param>
    /// <returns>The folded 16-bit result.<para>折叠后的 16 位结果。</para></returns>
    private static ushort ReduceWords512(Vector512<ushort> accumulator)
    {
        ushort folded = 0;
        for (var lane = 0; lane < Vector512<ushort>.Count; lane++)
        {
            folded ^= accumulator.GetElement(lane);
        }

        return folded;
    }

    /// <summary>Horizontally XORs the 256-bit lanes. <para>横向异或 256 位通道。</para></summary>
    /// <param name="accumulator">Lane accumulators.<para>通道累加值。</para></param>
    /// <returns>The folded 16-bit result.<para>折叠后的 16 位结果。</para></returns>
    private static ushort ReduceWords256(Vector256<ushort> accumulator)
    {
        ushort folded = 0;
        for (var lane = 0; lane < Vector256<ushort>.Count; lane++)
        {
            folded ^= accumulator.GetElement(lane);
        }

        return folded;
    }

    /// <summary>Horizontally XORs the 128-bit lanes. <para>横向异或 128 位通道。</para></summary>
    /// <param name="accumulator">Lane accumulators.<para>通道累加值。</para></param>
    /// <returns>The folded 16-bit result.<para>折叠后的 16 位结果。</para></returns>
    private static ushort ReduceWords128(Vector128<ushort> accumulator)
    {
        ushort folded = 0;
        for (var lane = 0; lane < Vector128<ushort>.Count; lane++)
        {
            folded ^= accumulator.GetElement(lane);
        }

        return folded;
    }

    /// <summary>Horizontally adds the 512-bit lanes and the scalar tail.
    /// <para>横向累加 512 位通道与标量尾部。</para></summary>
    /// <param name="accumulator">Widened lane sums.<para>扩宽后的通道和。</para></param>
    /// <param name="tail">Bytes left after the vector loop.<para>向量循环后剩余的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint ReduceVector512(Vector512<uint> accumulator, ReadOnlySpan<byte> tail)
    {
        uint sum = 0;
        for (var lane = 0; lane < Vector512<uint>.Count; lane++)
        {
            sum += accumulator.GetElement(lane);
        }

        return sum + SumBytesSoftware(tail);
    }

    /// <summary>Horizontally adds the 256-bit lanes and the scalar tail.
    /// <para>横向累加 256 位通道与标量尾部。</para></summary>
    /// <param name="accumulator">Widened lane sums.<para>扩宽后的通道和。</para></param>
    /// <param name="tail">Bytes left after the vector loop.<para>向量循环后剩余的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint ReduceVector256(Vector256<uint> accumulator, ReadOnlySpan<byte> tail)
    {
        uint sum = 0;
        for (var lane = 0; lane < Vector256<uint>.Count; lane++)
        {
            sum += accumulator.GetElement(lane);
        }

        return sum + SumBytesSoftware(tail);
    }

    /// <summary>Horizontally adds the 128-bit lanes and the scalar tail.
    /// <para>横向累加 128 位通道与标量尾部。</para></summary>
    /// <param name="accumulator">Widened lane sums.<para>扩宽后的通道和。</para></param>
    /// <param name="tail">Bytes left after the vector loop.<para>向量循环后剩余的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint ReduceVector128(Vector128<uint> accumulator, ReadOnlySpan<byte> tail)
    {
        uint sum = 0;
        for (var lane = 0; lane < Vector128<uint>.Count; lane++)
        {
            sum += accumulator.GetElement(lane);
        }

        return sum + SumBytesSoftware(tail);
    }







    /// <summary>XORs whole 256-bit blocks through AVX2 intrinsics, then the scalar tail.
    /// <para>用 AVX2 intrinsic 异或完整的 256 位块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="source">Bytes to XOR in.<para>参与异或的字节。</para></param>
    private static void XorAvx2(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!Avx2.IsSupported)
        {
            XorSoftware(destination, source);
            return;
        }

        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Avx2.Xor(
                Vector256.Create(destination.Slice(offset, width)),
                Vector256.Create(source.Slice(offset, width)));
            block.CopyTo(destination.Slice(offset, width));
        }

        XorSoftware(destination[offset..], source[offset..]);
    }







    /// <summary>XORs a repeated 256-bit AVX2 constant into whole blocks, then the scalar tail.
    /// <para>把重复的 256 位 AVX2 常量异或进完整块，再处理标量尾部。</para></summary>
    /// <param name="destination">Buffer to update in place.<para>就地更新的缓冲区。</para></param>
    /// <param name="value">Byte XORed into every position.<para>异或到每个位置的字节。</para></param>
    private static void XorConstantAvx2(Span<byte> destination, byte value)
    {
        if (!Avx2.IsSupported)
        {
            XorConstantSoftware(destination, value);
            return;
        }

        var constant = Vector256.Create(value);
        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= destination.Length; offset += width)
        {
            var block = Avx2.Xor(Vector256.Create(destination.Slice(offset, width)), constant);
            block.CopyTo(destination.Slice(offset, width));
        }

        XorConstantSoftware(destination[offset..], value);
    }







    /// <summary>Sums bytes widened into 32-bit lanes with the AVX2 <c>vpmovzxbd</c> instruction.
    /// <para>用 AVX2 的 <c>vpmovzxbd</c> 指令把字节扩宽到 32 位通道后累加。</para></summary>
    /// <param name="data">Bytes to sum.<para>待累加的字节。</para></param>
    /// <returns>The sum modulo 2^32.<para>按模 2^32 得到的和。</para></returns>
    private static uint SumBytesAvx2(ReadOnlySpan<byte> data)
    {
        if (!Avx2.IsSupported)
        {
            return SumBytesSoftware(data);
        }

        var accumulator = Vector256<uint>.Zero;
        var width = Vector256<byte>.Count;
        var offset = 0;
        for (; offset + width <= data.Length; offset += width)
        {
            var lower = Vector128.Create(data.Slice(offset, 16));
            var upper = Vector128.Create(data.Slice(offset + 16, 16));
            var first = Avx2.ConvertToVector256Int32(lower).AsUInt32();
            var second = Avx2.ConvertToVector256Int32(Sse2.ShiftRightLogical128BitLane(lower, 8)).AsUInt32();
            var third = Avx2.ConvertToVector256Int32(upper).AsUInt32();
            var fourth = Avx2.ConvertToVector256Int32(Sse2.ShiftRightLogical128BitLane(upper, 8)).AsUInt32();
            accumulator = Avx2.Add(accumulator,
                Avx2.Add(Avx2.Add(first, second), Avx2.Add(third, fourth)));
        }

        return ReduceVector256(accumulator, data[offset..]);
    }







    /// <summary>XOR-folds whole 256-bit word blocks through AVX2 intrinsics, then the scalar tail.
    /// <para>用 AVX2 intrinsic 折叠完整 256 位字块，再以标量收尾。</para></summary>
    /// <param name="words">Native 16-bit words to fold.<para>待折叠的本机 16 位字。</para></param>
    /// <returns>The XOR reduction of all words.<para>全部字的异或归约值。</para></returns>
    private static ushort XorFoldWordsAvx2(ReadOnlySpan<ushort> words)
    {
        if (!Avx2.IsSupported)
        {
            return XorFoldWordsSoftware(words);
        }

        var width = Vector256<ushort>.Count;
        var accumulator = Vector256<ushort>.Zero;
        var index = 0;
        for (; index + width <= words.Length; index += width)
        {
            accumulator = Avx2.Xor(accumulator, Vector256.Create(words.Slice(index, width)));
        }

        return (ushort)(ReduceWords256(accumulator) ^ XorFoldWordsSoftware(words[index..]));
    }
}
#pragma warning restore SYSLIB5003