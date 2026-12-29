using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsInodeRecordState
{
    internal ErofsBufferHead? Head { get; set; }

    internal ErofsBufferHead? InlineHead { get; set; }

    internal ErofsBufferHead? DataHead { get; set; }

    internal int InodeIsize { get; set; } = ErofsLayoutConstants.CompactInodeSize;

    internal int XattrIsize { get; set; }

    internal int ExtentIsize { get; set; }

    internal int InlineSize { get; set; }

    internal bool InMetabox { get; set; }

    internal bool LazyTailBlock { get; set; }

    internal bool IsDirectory { get; set; }

    internal bool IsCompressed { get; set; }

    internal bool NoDataInline { get; set; }

    internal ErofsDataLayout Layout { get; set; } = ErofsDataLayout.Flat;

    internal ulong Nid { get; set; } = ErofsLayoutConstants.UnallocatedNid;

    internal ulong InodeNumber { get; set; }

    internal ulong Blocks { get; set; }

    internal object? Owner { get; set; }
}