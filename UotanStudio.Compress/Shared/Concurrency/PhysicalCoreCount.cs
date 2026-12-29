using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace UotanStudio.Compress.Shared.Concurrency;

internal static partial class PhysicalCoreCount
{
    private const int MaximumCount = 64;

    private static readonly int Detected = Detect();

    internal static int Value => Detected;

    private static int Detect()
    {
        try
        {
            var count = OperatingSystem.IsWindows()
                ? CountWindowsCores()
                : OperatingSystem.IsLinux()
                    ? CountLinuxCores()
                    : OperatingSystem.IsMacOS()
                        ? CountMacOsCores()
                        : 0;
            return Math.Clamp(count > 0 ? count : Environment.ProcessorCount, 1, MaximumCount);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            return Math.Clamp(Environment.ProcessorCount, 1, MaximumCount);
        }
    }

    private static unsafe int CountWindowsCores()
    {
        const int RelationProcessorCore = 0;
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, nint.Zero, ref length);
        if (length == 0)
        {
            return 0;
        }

        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, (nint)pointer, ref length))
            {
                return 0;
            }
        }

        var count = 0;
        var offset = 0;
        while (length - offset >= 8)
        {
            var relationship = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset));
            var recordLength = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset + 4));
            if (recordLength < 8 || recordLength > length - offset)
            {
                return 0;
            }

            if (relationship == RelationProcessorCore)
            {
                count++;
            }

            offset += recordLength;
        }

        return offset == length ? count : 0;
    }

    private static int CountLinuxCores()
    {
        const string CpuInfoPath = "/proc/cpuinfo";
        if (!File.Exists(CpuInfoPath))
        {
            return 0;
        }

        var cores = new HashSet<string>(StringComparer.Ordinal);
        string? packageId = null;
        string? coreId = null;
        foreach (var line in File.ReadLines(CpuInfoPath))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (packageId is not null && coreId is not null)
                {
                    cores.Add($"{packageId}:{coreId}");
                }

                packageId = null;
                coreId = null;
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key.Equals("physical id", StringComparison.Ordinal))
            {
                packageId = value;
            }
            else if (key.Equals("core id", StringComparison.Ordinal))
            {
                coreId = value;
            }
        }

        if (packageId is not null && coreId is not null)
        {
            cores.Add($"{packageId}:{coreId}");
        }

        return cores.Count;
    }

    private static int CountMacOsCores()
    {
        nuint length = sizeof(int);
        return SysctlByName("hw.physicalcpu", out var cores, ref length, nint.Zero, 0) == 0 && length == sizeof(int)
            ? cores
            : 0;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(int relationship, nint buffer, ref uint returnedLength);

    [LibraryImport("libc", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SysctlByName(string name, out int value, ref nuint length, nint newValue, nuint newValueLength);
}