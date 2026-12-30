using System.Runtime.InteropServices;
using System.Text;

namespace UotanStudio.Hash.Simd;

internal static partial class NativeCpuFeatures
{
    private const ulong AuxiliaryHardwareCapabilities = 16;
    private const ulong LoongArchLsxBit = 1UL << 4;
    private const ulong LoongArchLasxBit = 1UL << 5;
    private const ulong RiscVVectorBit = 1UL << ('V' - 'A');
    private const ulong RiscVCompressedBit = 1UL << ('C' - 'A');

    [LibraryImport("libc", SetLastError = false)]
    private static partial ulong getauxval(ulong type);

    /// <summary>
    /// Reports whether the LoongArch64 host advertises LSX and LASX.
    /// <para>报告 LoongArch64 主机是否宣告了 LSX 与 LASX。</para>
    /// </summary>
    /// <param name="lsx">Receives whether LSX is advertised.<para>接收 LSX 是否宣告。</para></param>
    /// <param name="lasx">Receives whether LASX is advertised.<para>接收 LASX 是否宣告。</para></param>
    /// <returns><see langword="true"/> when the flags could be read on a LoongArch64 processor.
    /// <para>在 LoongArch64 处理器上成功读取标志时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetLoongArchFeatures(out bool lsx, out bool lasx)
    {
        lsx = false;
        lasx = false;
        if (RuntimeInformation.ProcessArchitecture != Architecture.LoongArch64)
        {
            return false;
        }

        if (TryReadHardwareCapabilities(out var capabilities))
        {
            lsx = (capabilities & LoongArchLsxBit) != 0;
            lasx = (capabilities & LoongArchLasxBit) != 0;
            return true;
        }

        return TryReadLoongArchCpuInfo(out lsx, out lasx);
    }

    /// <summary>
    /// Reports whether the RiscV64 host advertises the vector extension.
    /// <para>报告 RiscV64 主机是否宣告了向量扩展。</para>
    /// </summary>
    /// <param name="vector">Receives whether the <c>V</c> extension is advertised.
    /// <para>接收 <c>V</c> 扩展是否宣告。</para></param>
    /// <returns><see langword="true"/> when the flags could be read on a RiscV64 processor.
    /// <para>在 RiscV64 处理器上成功读取标志时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetRiscVVectorFlag(out bool vector)
    {
        vector = false;
        if (RuntimeInformation.ProcessArchitecture != Architecture.RiscV64)
        {
            return false;
        }

        if (TryReadHardwareCapabilities(out var capabilities))
        {
            vector = (capabilities & RiscVVectorBit) != 0;
            return true;
        }

        return TryReadRiscVCpuInfo(out vector);
    }

    /// <summary>
    /// Reports whether the RiscV64 host advertises compressed instructions through <c>C</c> or <c>Zca</c>.
    /// <para>报告 RiscV64 主机是否经 <c>C</c> 或 <c>Zca</c> 宣告了压缩指令支持。</para>
    /// </summary>
    /// <param name="compressed">Receives whether compressed instructions are advertised.
    /// <para>接收压缩指令是否宣告。</para></param>
    /// <returns><see langword="true"/> when the flags could be read on a RiscV64 processor.
    /// <para>在 RiscV64 处理器上成功读取标志时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetRiscVCompressedSupport(out bool compressed)
    {
        compressed = false;
        if (RuntimeInformation.ProcessArchitecture != Architecture.RiscV64)
        {
            return false;
        }

        if (TryReadHardwareCapabilities(out var capabilities))
        {
            compressed = (capabilities & RiscVCompressedBit) != 0;
            return true;
        }

        if (!TryReadRiscVIssa(out var isa))
        {
            return false;
        }

        var baseLetters = RiscVBaseLetters(isa);
        compressed = HasIsaToken(isa, "zca") || baseLetters.IndexOf('c') >= 0 || baseLetters.IndexOf('C') >= 0;
        return true;
    }

    /// <summary>
    /// Reports whether the RiscV64 host advertises the <c>Zbc</c> (carry-less multiply) and <c>Zbb</c> (basic bit
    /// manipulation, including <c>rev8</c>) extensions. Both are multi-letter extensions and therefore absent from
    /// <c>AT_HWCAP</c>; the method parses the <c>isa</c> line of <c>/proc/cpuinfo</c>.
    /// <para>报告 RiscV64 主机是否宣告了 <c>Zbc</c>（进位乘法）与 <c>Zbb</c>（基础位操作，含 <c>rev8</c>）扩展。
    /// 两者都是多字母扩展，不在 <c>AT_HWCAP</c> 中；本方法解析 <c>/proc/cpuinfo</c> 的 <c>isa</c> 行。</para>
    /// </summary>
    /// <param name="zbc">Receives whether Zbc is advertised.<para>接收 Zbc 是否宣告。</para></param>
    /// <param name="zbb">Receives whether Zbb is advertised.<para>接收 Zbb 是否宣告。</para></param>
    /// <returns><see langword="true"/> when the ISA string could be read on a RiscV64 processor.
    /// <para>在 RiscV64 处理器上成功读取 ISA 字符串时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetRiscVZbcSupport(out bool zbc, out bool zbb)
    {
        zbc = false;
        zbb = false;
        if (RuntimeInformation.ProcessArchitecture != Architecture.RiscV64 || !TryReadRiscVIssa(out var isa))
        {
            return false;
        }

        zbc = HasIsaToken(isa, "zbc");
        zbb = HasIsaToken(isa, "zbb");

        return true;
    }

    private static bool TryReadHardwareCapabilities(out ulong capabilities)
    {
        capabilities = 0;
        try
        {
            capabilities = getauxval(AuxiliaryHardwareCapabilities);
            return capabilities != 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool TryReadLoongArchCpuInfo(out bool lsx, out bool lasx)
    {
        lsx = false;
        lasx = false;
        var cpuInfo = ReadCpuInfo();
        if (cpuInfo is null)
        {
            return false;
        }

        foreach (var line in cpuInfo.Split('\n'))
        {
            if (!line.StartsWith("Features", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var token in line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Equals("lsx", StringComparison.Ordinal))
                {
                    lsx = true;
                }
                else if (token.Equals("lasx", StringComparison.Ordinal))
                {
                    lasx = true;
                }
            }

            return lsx || lasx;
        }

        return false;
    }

    private static bool TryReadRiscVCpuInfo(out bool vector)
    {
        vector = false;
        if (!TryReadRiscVIssa(out var isa))
        {
            return false;
        }

        var baseLetters = RiscVBaseLetters(isa);
        vector = baseLetters.IndexOf('v') >= 0 || baseLetters.IndexOf('V') >= 0;
        return true;
    }

    private static ReadOnlySpan<char> RiscVBaseLetters(string isa)
    {
        var underscore = isa.IndexOf('_');
        var end = underscore < 0 ? isa.Length : underscore;
        return end > 4 ? isa.AsSpan(4, end - 4) : ReadOnlySpan<char>.Empty;
    }

    private static bool HasIsaToken(string isa, string token)
    {
        foreach (var candidate in isa.Split('_'))
        {
            var length = 0;
            while (length < candidate.Length && char.IsAsciiLetter(candidate[length]))
            {
                length++;
            }

            if (length == token.Length && candidate.AsSpan(0, length).Equals(token.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryReadRiscVIssa(out string isa)
    {
        isa = string.Empty;
        var cpuInfo = ReadCpuInfo();
        if (cpuInfo is null)
        {
            return false;
        }

        foreach (var line in cpuInfo.Split('\n'))
        {
            var separator = line.IndexOf(':');
            if (separator < 0 || !line.AsSpan(0, separator).Trim().Equals("isa".AsSpan(), StringComparison.Ordinal))
            {
                continue;
            }

            isa = line[(separator + 1)..].Trim();
            return true;
        }

        return false;
    }

    private static string? ReadCpuInfo()
    {
        try
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/proc/cpuinfo"))
            {
                return null;
            }

            return File.ReadAllText("/proc/cpuinfo", Encoding.UTF8);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}