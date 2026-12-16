using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using static System.Runtime.CompilerServices.Unsafe;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Shared constants and multi-line memory helpers on managed references (wild copies, match length count).
/// The implementation presumes a little-endian, 64-bit target (as x64 / arm64).
/// </summary>
/// <remarks>
/// Positions are <c>ref byte</c> instead of <c>byte*</c> : buffers don't need to be pinned.
/// Single-line reads, writes, pointer differences and comparisons are written directly with <see cref="Unsafe"/> :
/// ReadUnaligned / WriteUnaligned, ByteOffset, IsAddressLessThan / IsAddressGreaterThan ; overlapping copies use
/// Span.CopyTo. Unlike a pointer, a managed reference must stay within its buffer (it is reported to the GC) :
/// the code never forms references outside of the buffers, and compares remaining lengths (ByteOffset).
/// </remarks>
internal static class Mem
{
    public const int MINMATCH = 4;
    public const int WILDCOPYLENGTH = 8;
    public const int LASTLITERALS = 5;
    public const int MFLIMIT = 12;
    public const int MATCH_SAFEGUARD_DISTANCE = (2 * WILDCOPYLENGTH) - MINMATCH;
    public const int FASTLOOP_SAFE_DISTANCE = 64;
    public const int LZ4_minLength = MFLIMIT + 1;
    public const int ML_BITS = 4;
    public const uint ML_MASK = (1U << ML_BITS) - 1;
    public const int RUN_BITS = 8 - ML_BITS;
    public const uint RUN_MASK = (1U << RUN_BITS) - 1;
    public const int LZ4_DISTANCE_MAX = 65535;
    public const int KB = 1 << 10;

    /// <summary>LZ4_wildCopy8 : copies [s, s + (e - d)) to d, can overwrite up to 8 bytes beyond e.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WildCopy8(ref byte d, ref byte s, ref byte e)
    {
        do
        {
            WriteUnaligned(ref d, ReadUnaligned<ulong>(ref s));
            d = ref Add(ref d, 8);
            s = ref Add(ref s, 8);
        } while (IsAddressLessThan(ref d, ref e));
    }

    /// <summary>LZ4_wildCopy32 : two 16-bytes copies per round, compatible with offsets >= 16.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WildCopy32(ref byte d, ref byte s, ref byte e)
    {
        do
        {
            Vector128.LoadUnsafe(ref s).StoreUnsafe(ref d);
            Vector128.LoadUnsafe(ref Add(ref s, 16)).StoreUnsafe(ref Add(ref d, 16));
            d = ref Add(ref d, 32);
            s = ref Add(ref s, 32);
        } while (IsAddressLessThan(ref d, ref e));
    }

    /// <summary>LZ4_wildCopy64 : can overwrite up to 64 bytes beyond e ; offset must be >= 64.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WildCopy64(ref byte d, ref byte s, ref byte e)
    {
        do
        {
            Vector256<byte> a = Vector256.LoadUnsafe(ref s);
            Vector256<byte> b = Vector256.LoadUnsafe(ref s, 32);
            a.StoreUnsafe(ref d);
            b.StoreUnsafe(ref d, 32);
            d = ref Add(ref d, 64);
            s = ref Add(ref s, 64);
        } while (IsAddressLessThan(ref d, ref e));
    }

    /// <summary>LZ4_wildCopy16 : for non-overlapping buffers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WildCopy16(ref byte d, ref byte s, ref byte e)
    {
        do
        {
            Vector128.LoadUnsafe(ref s).StoreUnsafe(ref d);
            d = ref Add(ref d, 16);
            s = ref Add(ref s, 16);
        } while (IsAddressLessThan(ref d, ref e));
    }

    /// <summary>
    /// LZ4_count() : length of the common prefix of pIn and pMatch, stopping at pInLimit.
    /// Uses <see cref="MemoryExtensions.CommonPrefixLength{T}(ReadOnlySpan{T}, ReadOnlySpan{T})"/> (vectorized).
    /// pMatch precedes pIn in the same buffer (the regions may overlap : they are only read),
    /// so reading as many bytes from pMatch as from pIn stays within the buffer.
    /// Most candidates differ within their first 8 bytes : like LZ4_count(), a first 8-bytes comparison is done inline,
    /// CommonPrefixLength() (whose call overhead would dominate on short matches) only measures longer matches.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Count(ref byte pIn, ref byte pMatch, ref byte pInLimit)
    {
        nint length = ByteOffset(ref pIn, ref pInLimit);
        if (length >= 8)
        {
            ulong diff = ReadUnaligned<ulong>(ref pMatch) ^ ReadUnaligned<ulong>(ref pIn);
            if (diff != 0)
            {
                return (uint)BitOperations.TrailingZeroCount(diff) >> 3;
            }

            return 8 + (uint)MemoryMarshal.CreateReadOnlySpan(ref Add(ref pIn, 8), (int)length - 8)
                .CommonPrefixLength(MemoryMarshal.CreateReadOnlySpan(ref Add(ref pMatch, 8), (int)length - 8));
        }
        if (length <= 0)
        {
            return 0;
        }

        return (uint)MemoryMarshal.CreateReadOnlySpan(ref pIn, (int)length)
            .CommonPrefixLength(MemoryMarshal.CreateReadOnlySpan(ref pMatch, (int)length));
    }
}