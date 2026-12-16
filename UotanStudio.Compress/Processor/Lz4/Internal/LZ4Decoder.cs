using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using static System.Runtime.CompilerServices.Unsafe;
using static UotanStudio.Compress.Processor.Lz4.Internal.Mem;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Safe LZ4 block decoder for a full block with no dictionary and complete input, using the fast decode loop on
/// x64/arm64. Never reads beyond src + srcSize, nor writes beyond dst + dstCapacity, whatever the input.
/// Return values: decoded size, or -1 (malformed input), -2 (output buffer too small), -3 (offset outside of the decoded data).
/// </summary>
/// <remarks>
/// Managed references must stay within their buffer, so the decoder compares lengths (iRem = iend - ip, oRem = oend - op)
/// instead of pointers that may be far out of the buffers with malformed input (op + length, op - offset) or before them
/// with small buffers (iend - 16, oend - 32). A match reference is only formed once its offset is known to be valid.
/// </remarks>
internal static class LZ4Decoder
{
    private const nint RvlError = -1;

    private static ReadOnlySpan<byte> Inc32Table => [0, 1, 2, 1, 0, 4, 4, 4];
    private static ReadOnlySpan<sbyte> Dec64Table => [0, 0, 0, -1, -4, 1, 2, 3];

    /// <summary>
    /// read_variable_length() : reads at most <paramref name="available"/> bytes (iLimit - ip, may be negative).
    /// Advances ip. Returns the length, or RvlError.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint ReadVariableLength(ref byte ip, nint available, out nint consumed)
    {
        nint length = 0;
        consumed = 0;
        if (available <= 0)
        {
            return RvlError;
        }

        nint s = Add(ref ip, consumed++);
        length += s;
        if (s != 255)
        {
            return length;
        }

        do
        {
            if (consumed >= available)
            {
                return RvlError;
            }

            s = Add(ref ip, consumed++);
            length += s;
        } while (s == 255);
        return length;   // <= 255 * available : can't overflow on 64-bit targets
    }

    /// <summary>LZ4_memcpy_using_offset_base() : can overwrite up to 12 bytes beyond dstEnd.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MemcpyUsingOffsetBase(ref byte dstPtr, ref byte srcPtr, ref byte dstEnd, nint offset)
    {
        if (offset < 8)
        {
            WriteUnaligned<uint>(ref dstPtr, 0);
            dstPtr = srcPtr;
            Add(ref dstPtr, 1) = Add(ref srcPtr, 1);
            Add(ref dstPtr, 2) = Add(ref srcPtr, 2);
            Add(ref dstPtr, 3) = Add(ref srcPtr, 3);
            srcPtr = ref Add(ref srcPtr, Inc32Table[(int)offset]);
            WriteUnaligned<uint>(ref Add(ref dstPtr, 4), ReadUnaligned<uint>(ref srcPtr));
            srcPtr = ref Subtract(ref srcPtr, Dec64Table[(int)offset]);
        }
        else
        {
            WriteUnaligned(ref dstPtr, ReadUnaligned<ulong>(ref srcPtr));
            srcPtr = ref Add(ref srcPtr, 8);
        }
        dstPtr = ref Add(ref dstPtr, 8);

        // srcPtr is now at least 8 bytes behind dstPtr
        WriteUnaligned(ref dstPtr, ReadUnaligned<ulong>(ref srcPtr));
        if (ByteOffset(ref dstPtr, ref dstEnd) > 8)
        {
            WildCopy8(ref Add(ref dstPtr, 8), ref Add(ref srcPtr, 8), ref dstEnd);
        }
    }

    /// <summary>LZ4_memcpy_using_offset() : presumes dstEnd >= dstPtr + MINMATCH, and 12 writable bytes beyond dstEnd.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MemcpyUsingOffset(ref byte dstPtr, ref byte srcPtr, ref byte dstEnd, nint offset)
    {
        ulong v;
        switch (offset)
        {
            case 1:
                v = 0x0101010101010101UL * srcPtr;
                break;
            case 2:
                v = 0x0001000100010001UL * ReadUnaligned<ushort>(ref srcPtr);
                break;
            case 4:
                v = 0x0000000100000001UL * ReadUnaligned<uint>(ref srcPtr);
                break;
            default:
                MemcpyUsingOffsetBase(ref dstPtr, ref srcPtr, ref dstEnd, offset);
                return;
        }

        WriteUnaligned<ulong>(ref dstPtr, v);
        dstPtr = ref Add(ref dstPtr, 8);
        while (IsAddressLessThan(ref dstPtr, ref dstEnd))
        {
            WriteUnaligned<ulong>(ref dstPtr, v);
            dstPtr = ref Add(ref dstPtr, 8);
        }
    }

    /// <summary>
    /// LZ4_copyMatchExact() : writes nothing beyond op+length. Invalid offset 0 clears the segment.
    /// Returns the number of bytes written (== length).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyMatchExact(ref byte op, ref byte match, nint length)
    {
        if (AreSame(ref match, ref op))
        {
            InitBlockUnaligned(ref op, 0, (uint)length);
            return;
        }
        nint distance = ByteOffset(ref match, ref op);
        while (length > distance)
        {
            nint available = ByteOffset(ref match, ref op);
            CopyBlockUnaligned(ref op, ref match, (uint)available);
            op = ref Add(ref op, available);
            length -= available;
            if (available >= 2048)
            {
                match = ref Add(ref match, available);
            }

            distance = ByteOffset(ref match, ref op);
        }
        CopyBlockUnaligned(ref op, ref match, (uint)length);
    }

    /// <summary>LZ4_decompress_safe() : src may be a null reference (returns -1).</summary>
    public static int DecompressSafe(ref byte src, ref byte dst, int srcSize, int outputSize) =>
        DecompressSafe(ref src, ref dst, srcSize, outputSize, 0);

    /// <summary>
    /// LZ4_decompress_safe_usingDict() with the dictionary right before dst (prefix mode, as linked blocks of a frame) :
    /// matches can reference the <paramref name="prefixSize"/> bytes preceding dst, which must be within the same buffer.
    /// Equivalent of LZ4_decompress_safe_withSmallPrefix() (prefixSize &lt; 64 KB - 1, lowPrefix = dst - prefixSize),
    /// and of LZ4_decompress_safe_withPrefix64k() (larger prefixes : offsets &lt;= 65535 can't reach beyond lowPrefix).
    /// </summary>
    public static int DecompressSafe(ref byte src, ref byte dst, int srcSize, int outputSize, int prefixSize) =>
        Decompress<NoExtDict>(ref src, ref dst, srcSize, outputSize, prefixSize, ref NullRef<byte>(), 0);

    /// <summary>
    /// LZ4_decompress_safe_usingDict() : with <paramref name="dictionary"/> as history of the block, wherever it is.
    /// The dictionary right before dst is the prefix mode ; elsewhere, the external dictionary mode
    /// (LZ4_decompress_safe_forceExtDict()).
    /// </summary>
    public static int DecompressSafeUsingDict(ref byte src, ref byte dst, int srcSize, int outputSize, ReadOnlySpan<byte> dictionary)
    {
        if (dictionary.IsEmpty)
        {
            return DecompressSafe(ref src, ref dst, srcSize, outputSize, 0);
        }

        ref byte dictStart = ref MemoryMarshal.GetReference(dictionary);
        if (AreSame(ref Add(ref dictStart, dictionary.Length), ref dst))
        {
            return DecompressSafe(ref src, ref dst, srcSize, outputSize, dictionary.Length);
        }

        return Decompress<ExtDict>(ref src, ref dst, srcSize, outputSize, 0, ref dictStart, dictionary.Length);
    }

    /// <summary>
    /// A block of a frame : <paramref name="prefixSize"/> bytes of history before dst (previous linked blocks), and before
    /// them, the frame's dictionary <paramref name="dictionary"/> (external), reachable while the prefix is under 64 KB.
    /// </summary>
    public static int DecompressSafe(ref byte src, ref byte dst, int srcSize, int outputSize, int prefixSize, ReadOnlySpan<byte> dictionary)
    {
        if (dictionary.IsEmpty || (prefixSize >= LZ4_DISTANCE_MAX))
        {
            return DecompressSafe(ref src, ref dst, srcSize, outputSize, prefixSize);
        }

        return Decompress<ExtDict>(ref src, ref dst, srcSize, outputSize, prefixSize, ref MemoryMarshal.GetReference(dictionary), dictionary.Length);
    }

    // compile-time directive : the external dictionary mode (dict == usingExtDict), specialized by the JIT
    private interface IDictMode
    {
    }

    private struct NoExtDict : IDictMode
    {
    }

    private struct ExtDict : IDictMode
    {
    }

    /// <summary>
    /// LZ4_copyExtDictMatch() : copies a match starting <paramref name="inDict"/> bytes before the block start
    /// (within the external dictionary, ending at <paramref name="dictEnd"/>), possibly stretching into the block.
    /// </summary>
    private static void CopyExtDictMatch(ref byte op, nint length, nint inDict, ref byte lowPrefix, ref byte dictEnd)
    {
        if (length <= inDict)
        {
            // match fits entirely within external dictionary : just copy (memmove : the dictionary may be anywhere)
            MemoryMarshal.CreateReadOnlySpan(ref Subtract(ref dictEnd, inDict), (int)length).CopyTo(MemoryMarshal.CreateSpan(ref op, (int)length));
            return;
        }

        // match stretches into both external dictionary and current block
        MemoryMarshal.CreateReadOnlySpan(ref Subtract(ref dictEnd, inDict), (int)inDict).CopyTo(MemoryMarshal.CreateSpan(ref op, (int)inDict));
        CopyMatchExact(ref Add(ref op, inDict), ref lowPrefix, length - inDict);
    }

    private static int Decompress<TDict>(ref byte src, ref byte dst, int srcSize, int outputSize, int prefixSize,
        ref byte dictStart, int dictSize)
        where TDict : struct, IDictMode
    {
        bool extDict = typeof(TDict) == typeof(ExtDict);
        if (IsNullRef(ref src) || (outputSize < 0))
        {
            return -1;
        }

        // Special cases
        if (outputSize == 0)
        {
            // Empty output buffer
            if ((srcSize == 1) && (src == 0))
            {
                return 0;   // empty block
            }

            return (srcSize > 1) ? -2 : -1;
        }
        if (srcSize <= 0)
        {
            return -1;
        }

        ref byte ip = ref src;
        ref byte iend = ref Add(ref src, srcSize);

        ref byte op = ref dst;
        ref byte oend = ref Add(ref dst, outputSize);
        ref byte lowPrefix = ref Subtract(ref dst, prefixSize);
        ref byte dictEnd = ref Add(ref dictStart, dictSize);   // extDict only

        ref byte match = ref dst;   // placeholder (a parameter-derived ref : same ref-safe scope)
        nint offset;
        nint ml;
        uint token;
        nint ll;
        nint addl;
        nint consumed;

        if (outputSize < FASTLOOP_SAFE_DISTANCE)
        {
            goto _safe_decode;
        }

        // Ring buffer restarting at its beginning : the oldest referenced history lies in the external dictionary,
        // just ahead of op, which the fast loop's wide copies could overwrite (addresses compared as native does)
        if (extDict && ((nuint)ByteOffset(ref lowPrefix, ref dictEnd) - LZ4_DISTANCE_MAX < FASTLOOP_SAFE_DISTANCE))
        {
            goto _safe_decode;
        }

        // Fast loop : decode sequences as long as output < oend-FASTLOOP_SAFE_DISTANCE,
        // and input is not too close to iend.
        while (true)
        {
            token = ip;
            ip = ref Add(ref ip, 1);
            ll = (nint)(token >> ML_BITS);

            // too close to input end : the safe loop restarts this sequence
            if (ByteOffset(ref ip, ref iend) < 16 + 1)
            {
                ip = ref Subtract(ref ip, 1);
                break;
            }

            // decode literal length
            if (ll == RUN_MASK)
            {
                ref byte tokenPos = ref Subtract(ref ip, 1);
                addl = ReadVariableLength(ref ip, ByteOffset(ref ip, ref iend) - (nint)RUN_MASK, out consumed);
                if (addl == RvlError)
                {
                    goto _output_error;
                }

                ip = ref Add(ref ip, consumed);
                ll += addl;

                // copy literals, unless too close to the end for a wild copy (cpy > oend-64 || ip+ll > iend-64)
                if ((ll > ByteOffset(ref op, ref oend) - 64) || (ll > ByteOffset(ref ip, ref iend) - 64))
                {
                    ip = ref tokenPos;
                    break;
                }
                WildCopy64(ref op, ref ip, ref Add(ref op, ll));
                ip = ref Add(ref ip, ll);
                op = ref Add(ref op, ll);
            }
            else
            {
                Vector128.LoadUnsafe(ref ip).StoreUnsafe(ref op);
                ip = ref Add(ref ip, ll);
                op = ref Add(ref op, ll);
            }

            // get offset
            offset = ReadUnaligned<ushort>(ref ip);
            ip = ref Add(ref ip, 2);

            // get matchlength
            ml = (nint)(token & ML_MASK);

            if (ml == ML_MASK)
            {
                addl = ReadVariableLength(ref ip, ByteOffset(ref ip, ref iend) - (1 + LASTLITERALS), out consumed);
                if (addl == RvlError)
                {
                    goto _output_error;
                }

                ip = ref Add(ref ip, consumed);
                ml += addl;
            }
            ml += MINMATCH;

            // op + ml >= oend - FASTLOOP_SAFE_DISTANCE
            if (ml >= ByteOffset(ref op, ref oend) - FASTLOOP_SAFE_DISTANCE)
            {
                goto _safe_match_copy;
            }

            // match length from token only (<= 18), no overlap, within prefix : copy 18 bytes
            if (((token & ML_MASK) != ML_MASK) && (offset >= 8) && (offset <= ByteOffset(ref lowPrefix, ref op)))
            {
                match = ref Subtract(ref op, offset);
                WriteUnaligned(ref op, ReadUnaligned<ulong>(ref match));
                WriteUnaligned(ref Add(ref op, 8), ReadUnaligned<ulong>(ref Add(ref match, 8)));
                WriteUnaligned<ushort>(ref Add(ref op, 16), ReadUnaligned<ushort>(ref Add(ref match, 16)));
                op = ref Add(ref op, ml);
                continue;
            }

            // checkOffset : match + dictSize < lowPrefix
            nint opPos = ByteOffset(ref lowPrefix, ref op);
            if (offset > opPos)
            {
                if (!extDict || (offset > opPos + dictSize))
                {
                    goto _offset_error;
                }

                // match starting within external dictionary
                nint inDict = offset - opPos;
                if (ml + 16 <= inDict)
                {
                    // match within dictionary, followed by 16 more bytes of dictionary : wild copy
                    WildCopy16(ref op, ref Subtract(ref dictEnd, inDict), ref Add(ref op, ml));
                }
                else
                {
                    CopyExtDictMatch(ref op, ml, inDict, ref lowPrefix, ref dictEnd);
                }

                op = ref Add(ref op, ml);
                continue;
            }

            match = ref Subtract(ref op, offset);

            // copy match within block
            {
                ref byte cpy = ref Add(ref op, ml);
                if (offset < 16)
                {
                    MemcpyUsingOffset(ref op, ref match, ref cpy, offset);
                }
                else if (offset >= 64)
                {
                    WildCopy64(ref op, ref match, ref cpy);
                }
                else
                {
                    WildCopy32(ref op, ref match, ref cpy);
                }
                op = ref cpy;   // wildcopy correction
            }
        }

    _safe_decode:
        // Safe loop : decode remaining sequences, without writing beyond oend nor reading beyond iend.
        token = ip;
        ip = ref Add(ref ip, 1);
        ll = (nint)(token >> ML_BITS);

        // shortcut : ip < shortiend (iend - 16) && op <= shortoend (oend - 32)
        if ((ll != RUN_MASK) && ((ByteOffset(ref ip, ref iend) > 14 + 2) & (ByteOffset(ref op, ref oend) >= 14 + 18)))
        {
            // Copy the literals
            Vector128.LoadUnsafe(ref ip).StoreUnsafe(ref op);
            op = ref Add(ref op, ll);
            ip = ref Add(ref ip, ll);

            offset = ReadUnaligned<ushort>(ref ip);
            ip = ref Add(ref ip, 2);
            ml = (nint)(token & ML_MASK);

            // Do not deal with overlapping matches.
            if ((ml != ML_MASK) && (offset >= 8) && (offset <= ByteOffset(ref lowPrefix, ref op)))
            {
                match = ref Subtract(ref op, offset);
                WriteUnaligned(ref op, ReadUnaligned<ulong>(ref match));
                WriteUnaligned(ref Add(ref op, 8), ReadUnaligned<ulong>(ref Add(ref match, 8)));
                WriteUnaligned<ushort>(ref Add(ref op, 16), ReadUnaligned<ushort>(ref Add(ref match, 16)));
                op = ref Add(ref op, ml + MINMATCH);
                goto _safe_decode;
            }
            // The second stage didn't work out, but the info is ready for the match copy below.
        }
        else
        {
            // decode literal length
            if (ll == RUN_MASK)
            {
                addl = ReadVariableLength(ref ip, ByteOffset(ref ip, ref iend) - (nint)RUN_MASK, out consumed);
                if (addl == RvlError)
                {
                    goto _output_error;
                }

                ip = ref Add(ref ip, consumed);
                ll += addl;
            }

            // copy literals : (cpy > oend-MFLIMIT) || (ip+ll > iend-(2+1+LASTLITERALS))
            nint iRem = ByteOffset(ref ip, ref iend);
            nint oRem = ByteOffset(ref op, ref oend);
            if ((ll > oRem - MFLIMIT) || (ll > iRem - (2 + 1 + LASTLITERALS)))
            {
                // close to input or output end : these must be the last literals of the block
                if ((ll != iRem) || (ll > oRem))
                {
                    if ((ll <= iRem) && (ll > oRem - MFLIMIT))
                    {
                        goto _dst_too_small;   // output full, input left
                    }

                    goto _output_error;
                }
                MemoryMarshal.CreateReadOnlySpan(ref ip, (int)ll).CopyTo(MemoryMarshal.CreateSpan(ref op, (int)ll));   // memmove : supports in-place decompression
                op = ref Add(ref op, ll);
                goto _end;
            }
            WildCopy8(ref op, ref ip, ref Add(ref op, ll));   // can overwrite up to 8 bytes beyond cpy
            ip = ref Add(ref ip, ll);
            op = ref Add(ref op, ll);

            // get offset
            offset = ReadUnaligned<ushort>(ref ip);
            ip = ref Add(ref ip, 2);

            // get matchlength
            ml = (nint)(token & ML_MASK);
        }

        // literals copied, offset decoded, ml == match length token
        if (ml == ML_MASK)
        {
            addl = ReadVariableLength(ref ip, ByteOffset(ref ip, ref iend) - (1 + LASTLITERALS), out consumed);
            if (addl == RvlError)
            {
                goto _output_error;
            }

            ip = ref Add(ref ip, consumed);
            ml += addl;
        }
        ml += MINMATCH;

    _safe_match_copy:
        // literals copied, match fully decoded (ml includes MINMATCH), offset not validated yet
        {
            nint opPos = ByteOffset(ref lowPrefix, ref op);
            if ((offset > opPos) && (!extDict || (offset > opPos + dictSize)))
            {
                goto _offset_error;   // Error : offset outside buffers
            }

            nint oRem = ByteOffset(ref op, ref oend);

            // end of block : the last LASTLITERALS bytes must be literals
            if (ml > oRem - LASTLITERALS)
            {
                goto _dst_too_small;
            }

            // match starting within external dictionary
            if (extDict && (offset > opPos))
            {
                CopyExtDictMatch(ref op, ml, offset - opPos, ref lowPrefix, ref dictEnd);
                op = ref Add(ref op, ml);
                goto _safe_decode;
            }

            match = ref Subtract(ref op, offset);

            // close to block end : no wild copy
            if (ml > oRem - MATCH_SAFEGUARD_DISTANCE)
            {
                CopyMatchExact(ref op, ref match, ml);
                op = ref Add(ref op, ml);
                goto _safe_decode;
            }
        }

        // copy match within block
        {
            ref byte cpy = ref Add(ref op, ml);
            MemcpyUsingOffsetBase(ref op, ref match, ref cpy, offset);
            op = ref cpy;   // wildcopy correction
        }
        goto _safe_decode;

    _end:
        return (int)ByteOffset(ref dst, ref op);

    _output_error:
        return -1;
    _dst_too_small:
        return -2;
    _offset_error:
        return -3;
    }
}