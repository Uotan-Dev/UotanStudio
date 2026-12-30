using System.Runtime.InteropServices;

namespace UotanStudio.Hash.Simd;

internal static unsafe partial class ExecutableCodePage
{
    private const int ProtectionReadWrite = 0x3;
    private const int ProtectionReadExecute = 0x5;
    private const int MapShared = 0x1;
    private const int RiscVFlushIcacheSyscallNumber = 259;
    private const uint MfdCloseOnExec = 0x1;
    private static readonly IntPtr MapFailed = new(-1);
    [ThreadStatic]
    private static string? s_lastFailure;

    [LibraryImport("libc", SetLastError = true)]
    private static partial IntPtr mmap(IntPtr address, nuint length, int protection, int flags, int fileDescriptor, long offset);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int munmap(IntPtr address, nuint length);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int memfd_create(string name, uint flags);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int ftruncate(int fileDescriptor, long length);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int close(int fileDescriptor);

    [LibraryImport("libc", SetLastError = true)]
    private static partial long syscall(long number, long argument1, long argument2, long argument3);

    /// <summary>
    /// Reads back the executable alias and compares it with the written machine code; a mismatch means the
    /// processor cannot observe the stores from the executable mapping and the page must not be executed.
    /// <para>从可执行别名读回并与已写入机器码比对；不一致意味着处理器无法从可执行映射观察到这些写入，
    /// 该页绝不能被执行。</para>
    /// </summary>
    /// <param name="machineCode">Machine code that was written. <para>已写入的机器码。</para></param>
    /// <param name="executable">Executable alias to verify. <para>待校验的可执行别名。</para></param>
    /// <returns><see langword="true"/> when the executable bytes match. <para>可执行字节一致时为
    /// <see langword="true"/>。</para></returns>
    private static unsafe bool Matches(ReadOnlySpan<byte> machineCode, byte* executable)
    {
        fixed (byte* source = machineCode)
        {
            for (var index = 0; index < machineCode.Length; index++)
            {
                if (source[index] != executable[index])
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal static string? LastFailure => s_lastFailure;

    /// <summary>
    /// Copies <paramref name="machineCode"/> into a fresh executable page and returns its address.
    /// <para>把 <paramref name="machineCode"/> 复制进新的可执行页并返回其地址。</para>
    /// </summary>
    /// <param name="machineCode">Position-independent machine code to publish.
    /// <para>待发布的与位置无关的机器码。</para></param>
    /// <param name="executable">Receives the executable address when the method returns <see langword="true"/>.
    /// <para>方法返回 <see langword="true"/> 时接收可执行地址。</para></param>
    /// <returns><see langword="true"/> when the page was published and is ready to execute.
    /// <para>页已发布并可以执行时为 <see langword="true"/>。</para></returns>
    internal static bool TryAllocate(ReadOnlySpan<byte> machineCode, out IntPtr executable)
    {
        executable = IntPtr.Zero;
        s_lastFailure = null;
        if (machineCode.IsEmpty || !OperatingSystem.IsLinux())
        {
            s_lastFailure = "unsupported-platform";
            return false;
        }

        try
        {
            var fileDescriptor = memfd_create("uotan-simd", MfdCloseOnExec);
            if (fileDescriptor < 0)
            {
                s_lastFailure = "memfd-create-errno-" + Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                var length = (nuint)(((nuint)machineCode.Length + 0xFFF) & ~(nuint)0xFFF);
                if (ftruncate(fileDescriptor, (long)length) != 0)
                {
                    s_lastFailure = "ftruncate-errno-" + Marshal.GetLastWin32Error();
                    return false;
                }

                var writable = mmap(IntPtr.Zero, length, ProtectionReadWrite, MapShared, fileDescriptor, 0);
                if (writable == MapFailed)
                {
                    s_lastFailure = "mmap-rw-errno-" + Marshal.GetLastWin32Error();
                    return false;
                }

                fixed (byte* source = machineCode)
                {
                    Buffer.MemoryCopy(source, (void*)writable, machineCode.Length, machineCode.Length);
                }

                var executableMapping = mmap(IntPtr.Zero, length, ProtectionReadExecute, MapShared, fileDescriptor, 0);
                munmap(writable, length);
                if (executableMapping == MapFailed)
                {
                    s_lastFailure = "mmap-rx-errno-" + Marshal.GetLastWin32Error();
                    return false;
                }

                if (RuntimeInformation.ProcessArchitecture == Architecture.RiscV64)
                {
                    var start = executableMapping.ToInt64();
                    if (syscall(RiscVFlushIcacheSyscallNumber, start, start + machineCode.Length, 0) != 0)
                    {
                        s_lastFailure = "icache-flush-errno-" + Marshal.GetLastWin32Error();
                        munmap(executableMapping, length);
                        return false;
                    }
                }

                if (!Matches(machineCode, (byte*)executableMapping))
                {
                    s_lastFailure = "icache-stale";
                    munmap(executableMapping, length);
                    return false;
                }

                executable = executableMapping;
                return true;
            }
            finally
            {
                _ = close(fileDescriptor);
            }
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
}