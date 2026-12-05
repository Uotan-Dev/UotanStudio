// Ported from napbat/lzms 0.1.0 commit 639d6d7f8ac57cb4d6e6100f73e39f1a8a5ba95f.
// Licensed under MIT OR Apache-2.0; see the accompanying license files.
// This C# port adds UotanStudio bounds and API integration.
namespace UotanStudio.WindowsImage.Lzms;

internal readonly record struct LzmsSlotTable(uint[] Bases, byte[] ExtraBits);

internal static class LzmsSlotTables
{
    internal const int OffsetSlotCount = 799;
    internal const int LengthSlotCount = 54;
    internal const int DeltaPowerCount = 8;

    private static readonly (int Count, byte Bits)[] OffsetRuns =
    [
        (8, 0), (9, 2), (7, 3), (10, 4), (15, 5), (15, 6), (20, 7),
        (20, 8), (30, 9), (33, 10), (40, 11), (42, 12), (45, 13),
        (60, 14), (73, 15), (80, 16), (85, 17), (95, 18), (105, 19),
        (6, 20), (1, 30),
    ];

    private static readonly (int Count, byte Bits)[] LengthRuns =
    [
        (26, 0), (4, 1), (6, 2), (4, 3), (5, 4), (2, 5), (1, 6),
        (1, 7), (1, 8), (1, 9), (1, 10), (1, 16), (1, 30),
    ];

    internal static readonly LzmsSlotTable Offsets = Expand(OffsetRuns, OffsetSlotCount);
    internal static readonly LzmsSlotTable Lengths = Expand(LengthRuns, LengthSlotCount);

    internal static int CountOffsetSlots(int size)
    {
        var count = 0;
        foreach (var value in Offsets.Bases)
        {
            if (value >= (uint)size) { break; }
            count++;
        }
        return Math.Max(1, count);
    }

    internal static int FindSlot(LzmsSlotTable table, uint value)
    {
        var index = Array.BinarySearch(table.Bases, value);
        if (index < 0) { index = ~index - 1; }
        return Math.Max(index, 0);
    }

    private static LzmsSlotTable Expand((int Count, byte Bits)[] runs, int count)
    {
        var bases = new uint[count];
        var extra = new byte[count];
        var index = 0;
        uint value = 1;
        foreach (var (runCount, bits) in runs)
        {
            for (var i = 0; i < runCount; i++)
            {
                bases[index] = value;
                extra[index] = bits;
                value = checked(value + (1u << bits));
                index++;
            }
        }
        if (index != count) { throw new InvalidOperationException("The LZMS slot table has an invalid length."); }
        return new LzmsSlotTable(bases, extra);
    }
}
