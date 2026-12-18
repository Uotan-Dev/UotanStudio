using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadRecoveryTests
{
    [Fact]
    public void Parser_DirtyCheckpointWithoutRecoveryData_ReadsCheckpointState()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "dirty-clean", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, F2fsCheckpoint.FlagUnmount, 0);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
        using var output = new MemoryStream();
        parser.ReadFile("hello.txt", output, TestContext.Current.CancellationToken);
        Assert.Equal("hello f2fs\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Parser_DirtyCheckpointWithFsyncRollForwardNode_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "dirty-fsync", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, F2fsCheckpoint.FlagUnmount, 0);
        var checkpoint = F2fsReadFixture.ActiveCheckpoint(image);
        var next = F2fsReadFixture.WarmNodeNextFreeBlock(image);
        F2fsReadFixture.WriteRollForwardNode(image, next, checkpoint.CheckpointVer, F2fsNodeFooter.FsyncFlag, 0);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_DirtyCheckpointWithRollForwardLoop_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "dirty-loop", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, F2fsCheckpoint.FlagUnmount, 0);
        var checkpoint = F2fsReadFixture.ActiveCheckpoint(image);
        var next = F2fsReadFixture.WarmNodeNextFreeBlock(image);
        F2fsReadFixture.WriteRollForwardNode(image, next, checkpoint.CheckpointVer, 0, next);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_OrphanBlock_CarriesUnreachableInodeWithoutHidingLiveTree()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "orphan-ok", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.InsertOrphanBlock(image, 500);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var entries = parser.ListFiles();
        Assert.Contains(entries, static entry => entry.Path == "hello.txt");
        Assert.DoesNotContain(entries, static entry => entry.Inode == 500);
    }

    [Fact]
    public void Parser_OrphanRootInode_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "orphan-root", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.InsertOrphanBlock(image, F2fsReadFixture.Superblock(image).RootIno);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_OrphanFlagWithoutReservedBlock_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "orphan-missing", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, 0, F2fsCheckpoint.FlagOrphanPresent);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Theory]
    [InlineData(F2fsCheckpoint.FlagError)]
    [InlineData(F2fsCheckpoint.FlagFsckNeeded)]
    public void Parser_CheckpointErrorState_IsRejected(uint flag)
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "checkpoint-error" + flag, F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, 0, flag);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Theory]
    [InlineData(F2fsCheckpoint.FlagDisabled)]
    [InlineData(F2fsCheckpoint.FlagResizeFs)]
    public void Parser_CheckpointRecoveryOnlyState_IsRejected(uint flag)
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "checkpoint-unsupported" + flag, F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchCheckpointFlags(image, 0, flag);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Parser_NewerSecondCheckpointIsSelected_AndRejectsErrorInsteadOfFallingBack(bool newerSecondInvalid)
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "second-checkpoint", F2fsReadFixture.PlainEntries());
        var superblock = F2fsReadFixture.Superblock(image);
        var firstOffset = checked((int)superblock.CpBlkaddr * F2fsReadFixture.BlockSize);
        var secondOffset = checked(firstOffset + superblock.BlocksPerSeg * F2fsReadFixture.BlockSize);
        var first = F2fsCheckpoint.FromBytes(image.AsSpan(firstOffset, F2fsReadFixture.BlockSize));
        if (newerSecondInvalid)
        {
            F2fsReadFixture.Write64(image, secondOffset, first.CheckpointVer + 1);
            F2fsReadFixture.Write32(image, secondOffset + 132, first.CkptFlags | F2fsCheckpoint.FlagError);
            F2fsReadFixture.RefreshCheckpoint(image, secondOffset);
            Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
            return;
        }

        var packBytes = checked((int)(first.CpPackTotalBlockCount * F2fsReadFixture.BlockSize));
        image.AsSpan(firstOffset, packBytes).CopyTo(image.AsSpan(secondOffset, packBytes));
        F2fsReadFixture.Write64(image, secondOffset, first.CheckpointVer + 1);
        F2fsReadFixture.RefreshCheckpoint(image, secondOffset);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
    }

    [Fact]
    public void Parser_NatJournalOverflow_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "nat-journal-overflow", F2fsReadFixture.PlainEntries());
        var checkpointOffset = F2fsReadFixture.CheckpointOffset(image);
        var checkpoint = F2fsReadFixture.ActiveCheckpoint(image);
        var journalOffset = (checkpoint.CkptFlags & F2fsCheckpoint.FlagCompactSum) != 0 ? 0 : 512 * 7;
        var summaryOffset = checkpointOffset + checked((int)checkpoint.CpPackStartSum * F2fsReadFixture.BlockSize);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(summaryOffset + journalOffset), 39);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_DuplicateNatJournalEntry_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "nat-journal-duplicate", F2fsReadFixture.PlainEntries());
        var checkpointOffset = F2fsReadFixture.CheckpointOffset(image);
        var checkpoint = F2fsReadFixture.ActiveCheckpoint(image);
        var superblock = F2fsReadFixture.Superblock(image);
        var journalOffset = (checkpoint.CkptFlags & F2fsCheckpoint.FlagCompactSum) != 0 ? 0 : 512 * 7;
        var summaryOffset = checkpointOffset + checked((int)checkpoint.CpPackStartSum * F2fsReadFixture.BlockSize);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(summaryOffset + journalOffset), 2);
        for (var index = 0; index < 2; index++)
        {
            var entry = summaryOffset + journalOffset + 2 + index * 13;
            F2fsReadFixture.Write32(image, entry, 10);
            F2fsReadFixture.Write32(image, entry + 9, superblock.MainBlkaddr);
        }

        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_NatVersionBitmapSizeMismatch_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "nat-bitmap-size", F2fsReadFixture.PlainEntries());
        var checkpoint = F2fsReadFixture.ActiveCheckpoint(image);
        F2fsReadFixture.PatchCheckpointField(image, 160, checkpoint.NatVerBitmapBytesize + 1);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }
}