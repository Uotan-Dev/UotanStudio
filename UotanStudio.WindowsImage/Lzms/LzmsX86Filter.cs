// Ported from napbat/lzms 0.1.0 commit 639d6d7f8ac57cb4d6e6100f73e39f1a8a5ba95f.
// Licensed under MIT OR Apache-2.0; see the accompanying license files.
// This C# port adds UotanStudio bounds and API integration.
namespace UotanStudio.WindowsImage.Lzms;

internal static class LzmsX86Filter
{
    internal const int TargetCount = 1 << 16;
    private const int TailBytes = 16;

    internal static void Undo(Span<byte> data, Span<uint> lastUse)
    {
        if (lastUse.Length < TargetCount) { throw new ArgumentException("The x86 filter table is too small.", nameof(lastUse)); }
        if (data.Length <= TailBytes + 1) { return; }
        var end = data.Length - TailBytes;
        lastUse[..TargetCount].Fill(0xFFFF_0000);
        uint lastX86 = unchecked(0u - 1024u);
        var i = 1;
        while (i < end)
        {
            var (prefix, window) = (data[i], data[i + 1], data[i + 2]) switch
            {
                (0x48, 0x8B, 0x05 or 0x0D) or (0xF0, 0x83, 0x05) => (3, 1024),
                (0x48 or 0x4C, 0x8D, var modrm) when (modrm & 7) == 5 => (3, 1024),
                (0xE8, _, _) => (1, 512),
                (0xFF, 0x15, _) => (2, 1024),
                (0xE9, _, _) => (-1, 0),
                _ => (0, 0),
            };
            if (prefix < 0) { i += 5; continue; }
            if (prefix == 0) { i++; continue; }

            var position = checked((uint)i);
            var field = i + prefix;
            if (unchecked(position - lastX86) < (uint)window)
            {
                var value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(field, 4));
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(field, 4), unchecked(value - position));
            }
            var targetLow = unchecked((ushort)(
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(field, 2))
                + (ushort)position));
            var next = checked((uint)(i + prefix + 3));
            ref var slot = ref lastUse[targetLow];
            if (unchecked(next - slot) < 1u << 16) { lastX86 = next; }
            slot = next;
            i = checked((int)next + 1);
        }
    }
}
