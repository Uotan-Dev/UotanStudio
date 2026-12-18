namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal static class F2fsMaintenanceReports
{
    internal static F2fsCheckpointInfo BuildCheckpointInfo(F2fsMaintenanceVolume volume)
    {
        var cp = volume.Checkpoint
            ?? throw new InvalidOperationException("The F2FS checkpoint was not loaded.");
        return new F2fsCheckpointInfo
        {
            CheckpointVersion = cp.CheckpointVer,
            Flags = cp.CkptFlags,
            FlagNames = F2fsMaintenanceConstants.CheckpointFlagNames(cp.CkptFlags),
            ActivePack = (volume.SelectedPack?.Index ?? 0) + 1,
            UserBlockCount = cp.UserBlockCount,
            ValidBlockCount = cp.ValidBlockCount,
            ValidNodeCount = cp.ValidNodeCount,
            ValidInodeCount = cp.ValidInodeCount,
            ReservedSegmentCount = cp.RsvdSegmentCount,
            OverprovisionSegmentCount = cp.OverprovSegmentCount,
            FreeSegmentCount = cp.FreeSegmentCount,
            NextFreeNid = cp.NextFreeNid,
            ElapsedTime = cp.ElapsedTime,
            PackTotalBlockCount = cp.CpPackTotalBlockCount,
            PackStartSummary = cp.CpPackStartSum,
            ChecksumOffset = cp.ChecksumOffset,
            SitVersionBitmapBytes = cp.SitVerBitmapBytesize,
            NatVersionBitmapBytes = cp.NatVerBitmapBytesize,
            NatJournalEntries = volume.NatJournalCount,
            SitJournalEntries = volume.SitJournalCount,
            CurrentDataSegments = [cp.CurDataSegno[0], cp.CurDataSegno[1], cp.CurDataSegno[2]],
            CurrentNodeSegments = [cp.CurNodeSegno[0], cp.CurNodeSegno[1], cp.CurNodeSegno[2]],
            CurrentDataBlockOffsets = [cp.CurDataBlkoff[0], cp.CurDataBlkoff[1], cp.CurDataBlkoff[2]],
            CurrentNodeBlockOffsets = [cp.CurNodeBlkoff[0], cp.CurNodeBlkoff[1], cp.CurNodeBlkoff[2]],
        };
    }
}