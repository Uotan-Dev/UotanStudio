using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Maintenance;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsMaintenanceDumpTests
{
    [Fact]
    public async Task DumpAsync_CompressedImageWithXattrs_ReportsGeometryTreeExtentsAndStatistics()
    {
        using var temp = new TempDirectory();
        var uuidBytes = Enumerable.Range(1, 16).Select(index => (byte)index).ToArray();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options =>
        {
            options.VolumeName = "erofs-dump";
            options.Uuid = uuidBytes;
            options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
            {
                ["a.txt"] = [new ErofsXattrEntry { Name = "user.test", Value = new byte[] { 1, 2 } }],
            };
        });
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var dump = await ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken);

        Assert.True(dump.Issues.Count == 0, string.Join(" | ", dump.Issues.Select(issue => $"{issue.Code}:{issue.Message}")));
        Assert.Equal(4096, dump.Geometry.BlockSize);
        Assert.Equal((ulong)(bytes.Length / 4096), dump.Geometry.BlockCount);
        Assert.Equal("erofs-dump", dump.Geometry.VolumeName);
        Assert.Equal(new Guid(uuidBytes), dump.Geometry.Uuid);
        Assert.NotEmpty(dump.Geometry.FeatureNames);
        Assert.Equal((long)bytes.Length, dump.Geometry.ImageLength);
        Assert.False(dump.Capabilities.SupportsResize);

        var primary = Assert.Single(dump.Devices);
        Assert.True(primary.IsPrimary);
        Assert.Equal(0, primary.DeviceId);
        Assert.Equal(dump.Geometry.BlockCount, primary.BlockCount);
        Assert.Equal((long)bytes.Length, primary.AvailableBytes);

        var root = dump.FindInode(".");
        Assert.NotNull(root);
        Assert.Equal(ErofsEntryKind.Directory, root!.Kind);
        Assert.Equal(dump.Geometry.RootNid, root.Nid);
        Assert.Equal(root.Nid, Assert.Single(dump.Inodes, inode => inode.Path == ".").Nid);
        var a = dump.FindInode("a.txt");
        Assert.NotNull(a);
        Assert.Equal(ErofsEntryKind.RegularFile, a!.Kind);
        Assert.Equal(5UL, a.Size);
        Assert.Equal(a.Nid, dump.FindInode(a.Nid)!.Nid);
        var children = dump.GetChildren(".");
        Assert.Contains(children, child => child.Path == "a.txt");
        Assert.Contains(children, child => child.Path == "dir");
        var directory = dump.GetDirectory("dir");
        Assert.NotNull(directory);
        Assert.Equal(".", directory!.ParentPath);
        Assert.Contains(directory.Entries, entry => entry.Name == "." && entry.IsDotEntry);
        Assert.Contains(directory.Entries, entry => entry.Name == ".." && entry.IsDotDotEntry);
        Assert.Contains(directory.Entries, entry => entry.Path == "dir/b.bin");
        Assert.Equal(ErofsEntryKind.Directory, Assert.Single(dump.Inodes, inode => inode.Path == "dir/sub").Kind);

        var extents = dump.GetExtents("dir/sub/c.txt");
        Assert.NotEmpty(extents);
        Assert.Equal(24000L, extents.Sum(extent => extent.LogicalLength));
        Assert.Contains(extents, extent => extent.Kind == ErofsDumpExtentKind.Compressed && extent.Algorithm == ErofsCompressionAlgorithm.Lz4);
        var c = dump.FindInode("dir/sub/c.txt");
        Assert.NotNull(c);
        Assert.All(extents, extent => Assert.Equal(c!.Nid, extent.Nid));

        var xattrs = dump.GetXattrs("a.txt");
        var xattr = Assert.Single(xattrs);
        Assert.Equal("user.test", xattr.Name);
        Assert.Equal(new byte[] { 1, 2 }, xattr.Value);
        var xattrSet = Assert.Single(dump.Xattrs);
        Assert.Equal("a.txt", xattrSet.Path);
        Assert.Equal(1, xattrSet.InlineCount);
        Assert.Equal(0, xattrSet.SharedCount);

        Assert.Equal(6, dump.Compression.InodeCount);
        Assert.Equal(3, dump.Compression.FileCount);
        Assert.Equal(3, dump.Compression.DirectoryCount);
        Assert.True(dump.Compression.CompressedInodeCount + dump.Compression.CompactIndexInodeCount >= 1);
        Assert.True(dump.Compression.LogicalDataBytes >= 29005);
        Assert.True(dump.Compression.StoredDataBytes > 0);
        Assert.True(dump.Compression.PclusterCount > 0);
        Assert.True(dump.Compression.CompressionRatio > 0);
        Assert.Contains(dump.Compression.Algorithms, algorithm => algorithm.Algorithm == ErofsCompressionAlgorithm.Lz4 && algorithm.PclusterCount > 0);
        Assert.True(dump.BlockUsage.ReferencedDataBlocks > 0);
        Assert.True(dump.BlockUsage.ReferencedDataBytes > 0);
        Assert.Equal(dump.Geometry.BlockCount, dump.BlockUsage.TotalBlocks);
    }

    [Fact]
    public async Task DumpAsync_ChunkedImage_ReportsChunkIndexEntries()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options =>
        {
            options.Compress = false;
            options.ChunkSize = 8192;
        });
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var dump = await ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken);

        var inode = dump.FindInode("dir/sub/c.txt");
        Assert.NotNull(inode);
        Assert.Equal(ErofsDumpDataLayout.ChunkBased, inode!.DataLayout);
        Assert.Equal(3, inode.ChunkCount);
        var chunks = dump.GetChunks("dir/sub/c.txt");
        Assert.Equal(3, chunks.Count);
        Assert.Equal(24000L, chunks.Sum(chunk => chunk.LogicalLength));
        Assert.All(chunks, chunk => Assert.Equal(0, chunk.DeviceId));
        Assert.True(dump.Compression.ChunkCount >= 3);
        Assert.Equal(dump.Chunks.Count, dump.Compression.ChunkCount);
        Assert.Equal(0, dump.Compression.ChunkHoleCount);
    }

    [Fact]
    public async Task DumpAsync_FragmentedImage_ReportsPackedInodeAndFragmentExtents()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options =>
        {
            options.Fragments = true;
            options.AllFilesAsFragments = true;
        });
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var dump = await ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken);

        Assert.NotEqual(0UL, dump.Metadata.PackedNid);
        Assert.NotNull(dump.Metadata.PackedInode);
        Assert.Equal(ErofsEntryKind.RegularFile, dump.Metadata.PackedInode!.Kind);
        var extents = dump.GetExtents("a.txt");
        var extent = Assert.Single(extents);
        Assert.Equal(ErofsDumpExtentKind.Fragment, extent.Kind);
        Assert.Equal(ErofsDumpStorage.PackedInode, extent.Storage);
        Assert.Equal(5L, extent.LogicalLength);
        Assert.True(dump.Compression.FragmentExtentCount >= 3);
        Assert.True(dump.Compression.PclusterCount >= 3);
    }

    [Fact]
    public async Task DumpAsync_MetaboxImage_ReportsContainerAndMetaboxResidentTree()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Metabox = true);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var dump = await ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken);

        Assert.True(dump.Geometry.HasMetabox);
        Assert.NotEqual(0UL, dump.Metadata.MetaboxNid);
        Assert.NotNull(dump.Metadata.MetaboxInode);
        Assert.True(dump.Metadata.MetaboxDataLength > 0);
        var root = dump.FindInode(".");
        Assert.NotNull(root);
        Assert.True(root!.IsMetaboxResident);
        Assert.NotEqual(0UL, root.Nid & (1UL << 63));
        Assert.Contains(dump.GetChildren("."), child => child.Path == "a.txt");
    }

    [Fact]
    public async Task DumpAsync_StreamOverload_LeavesStreamOpenAndReportsTree()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        await using var stream = new MemoryStream(bytes, writable: false);

        var dump = await ErofsImageMaintenance.DumpAsync(stream, null, TestContext.Current.CancellationToken);

        Assert.NotNull(dump.FindInode("a.txt"));
        Assert.True(stream.CanRead);
    }
}