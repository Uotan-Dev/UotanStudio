namespace UotanStudio.FileSystem.Erofs.Planner;

internal static class ErofsLayoutConstants
{
    internal const int MaxBlockSize = 4096;

    internal const int MinBlockBits = 9;

    internal const int MaxBlockBits = 12;

    internal const int SuperOffset = 1024;

    internal const int SlotBits = 5;

    internal const int SlotSize = 1 << SlotBits;

    internal const int NidMetaboxBit = 63;

    internal const ulong NidMask = (1UL << NidMetaboxBit) - 1;

    internal const ulong NullAddress = ulong.MaxValue;

    internal const ulong UnallocatedNid = ulong.MaxValue;

    internal const int CompactInodeSize = 32;

    internal const int XattrEntrySize = 4;

    internal const int DeviceSlotSize = 128;

    internal const ulong MaxCompactRootNid = 0xffff;
}