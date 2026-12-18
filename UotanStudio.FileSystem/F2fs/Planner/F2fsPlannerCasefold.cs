using System.Text;
using UotanStudio.Hash.F2fsDentryHash;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Computes casefolded directory entry hashes: names are normalized to Unicode 12.1 NFD with default-ignorable code
/// points removed and full casefolding applied, then hashed with the F2FS name hash; invalid UTF-8 falls back to the
/// raw name hash.
/// <para>计算大小写折叠目录项哈希：名称先规范化到 Unicode 12.1 NFD、去除默认可忽略码点并应用完整大小写折叠，
/// 再用 F2FS 名称哈希计算；非法 UTF-8 回退到原始名称哈希。</para>
/// </summary>
internal static class F2fsCasefold
{
    private const int Stop = 0;

    private const int MinCcc = 0;

    private const int MaxCcc = 254;

    private const int Decompose = 255;

    private const int LookupFail = -2;

    private const int LookupHangul = -1;

    private const int MaximumNormalizedBytes = 4096;

    private const uint VersionAge = 0x0C0100u;

    private static readonly byte[] Data = Convert.FromBase64String(F2fsPlannerCasefoldData.DataBase64);

    private static readonly uint[] AgeTable =
    [
        0, 0x10100, 0x20000, 0x20100, 0x30000, 0x30100, 0x30200,
        0x40000, 0x40100, 0x50000, 0x50100, 0x50200, 0x60000,
        0x60100, 0x60200, 0x60300, 0x70000, 0x80000, 0x90000,
        0xa0000, 0xb0000, 0xc0000, 0xc0100,
    ];

    /// <summary>
    /// Computes the directory entry hash for a casefolded directory, falling back to the raw name hash when the name
    /// cannot be normalized.
    /// <para>计算大小写折叠目录的目录项哈希；名称无法规范化时回退到原始名称哈希。</para>
    /// </summary>
    /// <param name="name">Entry name. <para>条目名称。</para></param>
    /// <returns>The 32-bit dentry hash. <para>32 位目录项哈希。</para></returns>
    internal static uint ComputeHash(string name)
        => TryNormalize(name, out var normalized)
            ? F2fsDentryHash.Compute(normalized)
            : F2fsDentryHash.Compute(name);

    /// <summary>
    /// Normalizes a name with Unicode 12.1 NFD, default-ignorable removal and full casefolding.
    /// <para>用 Unicode 12.1 NFD、默认可忽略码点去除与完整大小写折叠规范化名称。</para>
    /// </summary>
    /// <param name="name">Entry name. <para>条目名称。</para></param>
    /// <param name="normalized">Normalized name text when the method returns <see langword="true"/>; empty otherwise.
    /// <para>方法返回 <see langword="true"/> 时为规范化后的名称文本；否则为空字符串。</para></param>
    /// <returns><see langword="true"/> when the input is valid UTF-8 within the output bound.
    /// <para>输入为合法 UTF-8 且未超出输出上限时为 <see langword="true"/>。</para></returns>
    internal static bool TryNormalize(string name, out string normalized)
    {
        normalized = string.Empty;
        var input = Encoding.UTF8.GetBytes(name);
        var output = new byte[MaximumNormalizedBytes];
        var cursor = new Cursor
        {
            Source = input,
            Index = 0,
            Length = input.Length,
            Hangul = new byte[12],
        };
        if (input.Length > 0 && (input[0] & 0xC0) == 0x80)
        {
            return false;
        }

        var written = 0;
        while (true)
        {
            var value = NextByte(ref cursor);
            if (value == 0)
            {
                break;
            }

            if (value < 0 || written >= output.Length)
            {
                return false;
            }

            output[written++] = (byte)value;
        }

        normalized = Encoding.UTF8.GetString(output, 0, written);
        return true;
    }

    private struct Cursor
    {
        public byte[] Source;

        public int Index;

        public int Length;

        public int Ccc;

        public int Nccc;

        public byte[]? ReturnSource;

        public int ReturnIndex;

        public byte[]? ScanSource;

        public int ScanIndex;

        public byte[]? ReturnScanSource;

        public int ReturnScanIndex;

        public int ScanLength;

        public byte[] Hangul;
    }

    private static int NextByte(ref Cursor cursor)
    {
        while (true)
        {
            if (cursor.ReturnSource is null && cursor.Length == 0)
            {
                if (cursor.Ccc == Stop)
                {
                    return 0;
                }

                HandleMismatch(ref cursor, Stop);
                continue;
            }

            if (cursor.ReturnSource is not null && cursor.Source[cursor.Index] == 0)
            {
                cursor.Source = cursor.ReturnSource;
                cursor.Index = cursor.ReturnIndex;
                cursor.ReturnSource = null;
                if (cursor.Length == 0)
                {
                    if (cursor.Ccc == Stop)
                    {
                        return 0;
                    }

                    HandleMismatch(ref cursor, Stop);
                    continue;
                }
            }

            var current = cursor.Source[cursor.Index];
            if (cursor.ReturnSource is null && current == 0)
            {
                if (cursor.Ccc == Stop)
                {
                    return 0;
                }

                HandleMismatch(ref cursor, Stop);
                continue;
            }

            int ccc;

            if ((current & 0xC0) == 0x80)
            {
                if (cursor.ReturnSource is null)
                {
                    cursor.Length--;
                }

                cursor.Index++;
                return current;
            }

            var leaf = cursor.ReturnSource is not null
                ? LookupNul(cursor.Source, cursor.Index, cursor.Hangul)
                : LookupN(cursor.Source, cursor.Index, cursor.Length, cursor.Hangul);
            if (leaf == LookupFail)
            {
                return -1;
            }

            ccc = LeafCcc(leaf, cursor.Hangul);
            if (LeafAge(leaf, cursor.Hangul) > VersionAge)
            {
                ccc = Stop;
            }
            else if (ccc == Decompose)
            {
                var characterLength = Utf8Length(cursor.Source, cursor.Index);
                cursor.Length -= characterLength;
                cursor.ReturnSource = cursor.Source;
                cursor.ReturnIndex = cursor.Index + characterLength;
                (cursor.Source, cursor.Index) = LeafString(leaf, cursor.Hangul);
                if (cursor.Source[cursor.Index] == 0)
                {
                    if (cursor.Ccc == Stop)
                    {
                        continue;
                    }

                    HandleMismatch(ref cursor, Stop);
                    continue;
                }

                leaf = LookupNul(cursor.Source, cursor.Index, cursor.Hangul);
                if (leaf == LookupFail)
                {
                    return -1;
                }

                ccc = LeafCcc(leaf, cursor.Hangul);
            }

            if (ccc != Stop && cursor.Ccc < ccc && ccc < cursor.Nccc)
            {
                cursor.Nccc = ccc;
            }

            if (ccc == cursor.Ccc)
            {
                if (cursor.ReturnSource is null)
                {
                    cursor.Length--;
                }

                return cursor.Source[cursor.Index++];
            }

            HandleMismatch(ref cursor, ccc);
        }
    }

    private static void HandleMismatch(ref Cursor cursor, int ccc)
    {
        if (cursor.Nccc == Stop)
        {
            cursor.Ccc = MinCcc - 1;
            cursor.Nccc = ccc;
            cursor.ReturnScanSource = cursor.ReturnSource;
            cursor.ReturnScanIndex = cursor.ReturnIndex;
            cursor.ScanSource = cursor.Source;
            cursor.ScanIndex = cursor.Index;
            cursor.ScanLength = cursor.Length;
            var length = Utf8Length(cursor.Source, cursor.Index);
            if (cursor.ReturnSource is null)
            {
                cursor.Length -= length;
            }

            cursor.Index += length;
        }
        else if (ccc != Stop)
        {
            var length = Utf8Length(cursor.Source, cursor.Index);
            if (cursor.ReturnSource is null)
            {
                cursor.Length -= length;
            }

            cursor.Index += length;
        }
        else if (cursor.Nccc != MaxCcc + 1)
        {
            cursor.Ccc = cursor.Nccc;
            cursor.Nccc = MaxCcc + 1;
            cursor.Source = cursor.ScanSource!;
            cursor.Index = cursor.ScanIndex;
            cursor.ReturnSource = cursor.ReturnScanSource;
            cursor.ReturnIndex = cursor.ReturnScanIndex;
            cursor.Length = cursor.ScanLength;
        }
        else
        {
            cursor.Ccc = Stop;
            cursor.Nccc = Stop;
            cursor.ReturnScanSource = null;
            cursor.ReturnScanIndex = 0;
            cursor.ScanSource = null;
            cursor.ScanIndex = 0;
            cursor.ScanLength = 0;
        }
    }

    private static int Utf8Length(byte[] source, int index)
    {
        var value = source[index];
        return 1 + (value >= 0xC0 ? 1 : 0) + (value >= 0xE0 ? 1 : 0) + (value >= 0xF0 ? 1 : 0);
    }

    private static int LookupNul(byte[] source, int start, byte[] hangul)
    {
        var length = 0;
        while (start + length < source.Length && source[start + length] != 0)
        {
            length++;
        }

        return LookupN(source, start, length, hangul);
    }

    private static int LookupN(byte[] source, int start, int length, byte[] hangul)
    {
        if (length <= 0)
        {
            return LookupFail;
        }

        var trie = F2fsPlannerCasefoldData.VersionDataOffset;
        var position = start;
        var remaining = length;
        var node = 1;
        while (node != 0)
        {
            var nodeByte = Data[trie];
            var offsetLength = (nodeByte & 0x30) >> 4;
            if ((nodeByte & 0x08) != 0)
            {
                if (--remaining == 0)
                {
                    return LookupFail;
                }

                position++;
            }

            if (position < 0 || position >= source.Length || position >= start + length)
            {
                return LookupFail;
            }

            var mask = 1 << (nodeByte & 0x07);
            if ((source[position] & mask) != 0)
            {
                if (offsetLength != 0)
                {
                    node = nodeByte & 0x40;
                    var offset = (int)Data[trie + offsetLength];
                    while (--offsetLength != 0)
                    {
                        offset <<= 8;
                        offset |= Data[trie + offsetLength];
                    }

                    trie += offset;
                }
                else if ((nodeByte & 0x40) != 0)
                {
                    node = nodeByte & 0x80;
                    trie++;
                }
                else
                {
                    return LookupFail;
                }
            }
            else if (offsetLength != 0)
            {
                node = nodeByte & 0x80;
                trie += offsetLength + 1;
            }
            else if ((nodeByte & 0x40) != 0)
            {
                return LookupFail;
            }
            else
            {
                node = nodeByte & 0x80;
                trie++;
            }
        }

        if (LeafCccAt(trie) == Decompose && LeafStringByte(trie, 0) == 0xFF)
        {
            return BuildHangul(source, position - 2, hangul) ? LookupHangul : LookupFail;
        }

        return trie;
    }

    private static bool BuildHangul(byte[] source, int start, byte[] hangul)
    {
        if (start < 0 || start + 3 > source.Length)
        {
            return false;
        }

        var value = (uint)(((source[start] & 0x0F) << 12)
            | ((source[start + 1] & 0x3F) << 6)
            | (source[start + 2] & 0x3F));
        if (value < 0xAC00)
        {
            return false;
        }

        var syllableIndex = value - 0xAC00;
        var leadIndex = syllableIndex / 588;
        var vowelIndex = syllableIndex % 588 / 28;
        var trailingIndex = syllableIndex % 28;
        hangul[0] = 2;
        hangul[1] = Decompose;
        var index = 2;
        index += EncodeThree(hangul, index, leadIndex + 0x1100);
        index += EncodeThree(hangul, index, vowelIndex + 0x1161);
        if (trailingIndex != 0)
        {
            index += EncodeThree(hangul, index, trailingIndex + 0x11A7);
        }

        hangul[index] = 0;
        return true;
    }

    private static int EncodeThree(byte[] destination, int index, uint value)
    {
        destination[index + 2] = (byte)((value & 0x3F) | 0x80);
        value >>= 6;
        destination[index + 1] = (byte)((value & 0x3F) | 0x80);
        value >>= 6;
        destination[index] = (byte)(value | 0xE0);
        return 3;
    }

    private static int LeafGen(int leaf, byte[] hangul)
        => leaf == LookupHangul ? hangul[0] : Data[leaf];

    private static int LeafCcc(int leaf, byte[] hangul)
        => leaf == LookupHangul ? hangul[1] : Data[leaf + 1];

    private static int LeafCccAt(int leaf) => Data[leaf + 1];

    private static int LeafStringByte(int leaf, int offset) => Data[leaf + 2 + offset];

    private static uint LeafAge(int leaf, byte[] hangul)
    {
        var generation = LeafGen(leaf, hangul);
        return generation < AgeTable.Length ? AgeTable[generation] : uint.MaxValue;
    }

    private static (byte[] Source, int Index) LeafString(int leaf, byte[] hangul)
        => leaf == LookupHangul ? (hangul, 2) : (Data, leaf + 2);
}