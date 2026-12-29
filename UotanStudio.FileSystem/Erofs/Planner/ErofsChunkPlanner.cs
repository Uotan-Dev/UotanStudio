using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.Hash.Digests;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsChunkPlanOptions
{
    internal int ChunkBits { get; init; }

    internal bool ForceChunkIndexes { get; init; }

    internal bool Dedupe { get; init; } = true;

    internal IReadOnlyList<uint> BlobDeviceIds { get; init; } = [];

    internal bool HasExtraDevices { get; init; }
}

internal readonly struct ErofsBlobChunk
{
    /// <summary>Creates one index entry. <para>创建一条索引项。</para></summary>
    /// <param name="deviceId">Device the chunk lives on; zero is the primary image. <para>chunk 所在设备；零为主镜像。</para></param>
    /// <param name="blockAddress">First block of the chunk inside that device, or the null address for a hole.
    /// <para>该设备内 chunk 的首块；空洞为空地址。</para></param>
    /// <param name="chunkSize">Real byte length of the chunk, without the block padding that follows it.
    /// <para>chunk 的真实字节长度，不含其后的块填充。</para></param>
    /// <param name="sourceOffset">Offset of the chunk in its source, or <c>-1</c> when unknown.
    /// <para>chunk 在其源中的偏移；未知时为 <c>-1</c>。</para></param>
    internal ErofsBlobChunk(uint deviceId, ulong blockAddress, ulong chunkSize, long sourceOffset)
    {
        DeviceId = deviceId;
        BlockAddress = blockAddress;
        ChunkSize = chunkSize;
        SourceOffset = sourceOffset;
    }

    internal uint DeviceId { get; }

    internal ulong BlockAddress { get; }

    internal ulong ChunkSize { get; }

    internal long SourceOffset { get; }

    internal bool IsHole => BlockAddress == ErofsLayoutConstants.NullAddress;

    internal static ErofsBlobChunk Hole { get; } =
        new(0, ErofsLayoutConstants.NullAddress, 0, -1);
}

internal interface IErofsChunkPlanner
{
    /// <summary>Plans one regular file as chunk-based: it stages the file's
    /// chunks in the blob, records the index entries and stores the layout, the extent size and the chunk format word.
    /// <para>把一个常规文件规划为 chunk-based：把文件的 chunk 暂存进 blob、
    /// 记录索引表项，并写入布局、extent 尺寸与 chunk 格式字。</para></summary>
    /// <param name="context">Planning state the block geometry comes from. <para>块几何所来自的规划状态。</para></param>
    /// <param name="inode">Regular file node receiving the chunk layout. <para>接收 chunk 布局的常规文件节点。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    int WriteChunkedFile(ErofsPlanContext context, ErofsInode inode);

    /// <summary>Widens the chunk format word to 48-bit addresses when an entry needs them
    ///. <para>索引项需要时把 chunk 格式字拓宽到 48 位地址
    ///。</para></summary>
    /// <param name="inode">Chunk-based node about to be serialized. <para>即将序列化的 chunk-based 节点。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    int FixupChunkFormat(ErofsInode inode);

    /// <summary>Serializes the chunk index table, filling exactly
    /// <see cref="ErofsInode.ExtentISize"/> bytes. <para>序列化 chunk 索引表，
    /// 恰好填充 <see cref="ErofsInode.ExtentISize"/> 字节。</para></summary>
    /// <param name="inode">Chunk-based node whose table is written. <para>待写出索引表的 chunk-based 节点。</para></param>
    /// <param name="table">Destination buffer of <see cref="ErofsInode.ExtentISize"/> bytes.
    /// <para><see cref="ErofsInode.ExtentISize"/> 字节的目标缓冲。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    int WriteChunkIndexTable(ErofsInode inode, Span<byte> table);
}

internal sealed class ErofsChunkPlanner : IErofsChunkPlanner, IDisposable
{
    private const int SeekDataWhence = 3;

    private const int NoSuchDeviceOrAddress = 6;

    private const int DigestSize = 32;

    private readonly ErofsPlanContext _context;
    private readonly ErofsChunkPlanOptions _options;
    private readonly Dictionary<(BlobDigest Digest, uint DeviceId), ErofsBlobChunk> _deviceChunks = new();
    private readonly Dictionary<ErofsInode, List<ErofsBlobChunk>> _indexes =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<BlobStream> _blobs;
    private readonly byte[] _zeros;
    private ulong _remappedBase;
    private ulong _savedByDeduplication;
    private int _nextBlobIndex;
    private uint _currentDeviceId;

    private ErofsChunkPlanner(ErofsPlanContext context, ErofsChunkPlanOptions options, List<BlobStream> blobs)
    {
        _context = context;
        _options = options;
        _blobs = blobs;
        _zeros = new byte[context.BlockSize];
    }

    /// <summary>Opens the blob stream and seeds the zero chunk.
    /// <para>打开 blob 流并植入零 chunk。</para></summary>
    /// <param name="context">Planning state of this image. <para>本镜像的规划状态。</para></param>
    /// <param name="options">Chunk switches of this build. <para>本次构建的 chunk 开关。</para></param>
    /// <param name="blobDevicePaths">Paths of the blob device files aligned with <see cref="ErofsChunkPlanOptions.BlobDeviceIds"/>,
    /// or <see langword="null"/> when chunk data stays on the primary image and is staged in a temporary file.
    /// <para>与 <see cref="ErofsChunkPlanOptions.BlobDeviceIds"/> 对齐的 blob 设备文件路径；chunk 数据留在主镜像上并暂存于
    /// 临时文件时为 <see langword="null"/>。</para></param>
    /// <param name="status">Receives <see cref="ErofsPlannerStatus.Success"/> or the negative status of a stream that
    /// could not be opened. <para>接收 <see cref="ErofsPlannerStatus.Success"/> 或流无法打开时的负状态。</para></param>
    /// <returns>The planner, or <see langword="null"/> when the blob stream cannot be opened.
    /// <para>规划器；blob 流无法打开时为 <see langword="null"/>。</para></returns>
    internal static ErofsChunkPlanner? Create(ErofsPlanContext context, ErofsChunkPlanOptions options,
        IReadOnlyList<string>? blobDevicePaths, out int status)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var blobs = new List<BlobStream>();
        try
        {
            if (options.HasExtraDevices)
            {
                if (options.BlobDeviceIds.Count == 0 || blobDevicePaths is null
                    || blobDevicePaths.Count != options.BlobDeviceIds.Count)
                {
                    status = ErofsPlannerStatus.InvalidArgument;
                    return null;
                }

                for (var index = 0; index < options.BlobDeviceIds.Count; index++)
                {
                    var path = blobDevicePaths[index];
                    if (string.IsNullOrEmpty(path))
                    {
                        status = ErofsPlannerStatus.InvalidArgument;
                        return null;
                    }

                    blobs.Add(new BlobStream(options.BlobDeviceIds[index],
                        new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                            1 << 16, FileOptions.SequentialScan), temporary: false, path));
                }
            }
            else
            {
                var path = Path.Combine(PathRoots.TempRoot, $"uotan-erofs-blob-{Guid.NewGuid():N}.tmp");
                blobs.Add(new BlobStream(0,
                    new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
                        FileOptions.DeleteOnClose | FileOptions.SequentialScan), temporary: true, path));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException)
        {
            foreach (var blobStream in blobs)
            {
                blobStream.Dispose();
            }

            status = ErofsPlannerStatus.InputOutput;
            return null;
        }

        var planner = new ErofsChunkPlanner(context, options, blobs);
        status = planner.InsertZeroChunk();
        if (ErofsPlannerStatus.Failed(status))
        {
            planner.Dispose();
            return null;
        }

        return planner;
    }

    internal ulong SavedByDeduplication => _savedByDeduplication;

    /// <inheritdoc/>
    public int WriteChunkedFile(ErofsPlanContext context, ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (!inode.IsRegularFile || inode.Size == 0)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var blockBits = context.BlockBits;
        var chunkBits = _options.ChunkBits;
        _currentDeviceId = _options.HasExtraDevices
            ? _options.BlobDeviceIds[_nextBlobIndex++ % _options.BlobDeviceIds.Count]
            : 0u;
        var size = (long)inode.Size;
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(inode.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        using (handle)
        {
            if (!ErofsSourceHoleProbe.TryFindData(handle, 0, out _))
            {
                chunkBits = Ilog2(inode.Size - 1) + 1;
                if (chunkBits < blockBits)
                {
                    chunkBits = blockBits;
                }
            }

            if (chunkBits - blockBits > ErofsInode.ChunkFormatBlkBitsMask)
            {
                chunkBits = ErofsInode.ChunkFormatBlkBitsMask + blockBits;
            }

            var chunkSize = 1L << chunkBits;
            var count = (inode.Size + (ulong)chunkSize - 1) / (ulong)chunkSize;
            var format = (ushort)(_options.ForceChunkIndexes ? ErofsInode.ChunkFormatIndexes : 0);
            if (_options.HasExtraDevices)
            {
                format |= ErofsInode.ChunkFormatIndexes;
            }

            var unit = (format & ErofsInode.ChunkFormatIndexes) != 0
                ? ErofsInode.ChunkIndexEntrySize
                : ErofsInode.BlockMapEntrySize;
            var extentSize = count * (ulong)unit;
            if (extentSize > int.MaxValue || chunkSize > int.MaxValue)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            inode.ExtentISize = (int)extentSize;
            var entries = NewEntries(count);
            var chunkData = new byte[(int)chunkSize];
            ErofsBlobChunk? lastChunk = null;
            var minextblks = context.BlockRoundUp(inode.Size);
            long intervalStart = 0;
            long position = 0;
            long length = 0;
            var status = ErofsPlannerStatus.Success;
            while (position < size)
            {
                long offset;
                if (!ErofsSourceHoleProbe.TryFindData(handle, position, out var dataOffset))
                {
                    offset = ((position >> chunkBits) + 1) << chunkBits;
                }
                else
                {
                    offset = dataOffset;
                    if (offset != (offset & ~(chunkSize - 1)))
                    {
                        offset &= ~(chunkSize - 1);
                    }
                }

                if (offset > position)
                {
                    if (!CanMerge(lastChunk, HoleChunk(_currentDeviceId)))
                    {
                        UpdateMinextblks(context, intervalStart, position, ref minextblks);
                        intervalStart = position;
                    }

                    do
                    {
                        entries.Add(HoleChunk(_currentDeviceId));
                        position += chunkSize;
                    }
                    while (position < offset);

                    lastChunk = HoleChunk(_currentDeviceId);
                    length = 0;
                    continue;
                }

                length = Math.Min(size - position, chunkSize);
                status = ErofsSourceHoleProbe.ReadExactly(handle, chunkData.AsSpan(0, (int)length), position);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }

                if (GetChunk(chunkData.AsSpan(0, (int)length)) is not { } chunk)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                if (!CanMerge(lastChunk, chunk))
                {
                    UpdateMinextblks(context, intervalStart, position, ref minextblks);
                    intervalStart = position;
                }

                entries.Add(chunk);
                lastChunk = chunk;
                position += length;
            }

            UpdateMinextblks(context, intervalStart, position, ref minextblks);
            _indexes[inode] = entries;
            inode.DeviceId = _currentDeviceId;
            var chunkState = inode.Idata is ErofsChunkIdata existingState ? existingState : new ErofsChunkIdata();
            chunkState.ChunkFormat = format;
            chunkState.DeviceId = _currentDeviceId;
            inode.Idata = chunkState;
            inode.DataLayout = ErofsDataLayout.ChunkBased;
            return MergeChunks(context, inode, chunkBits, Ilog2(minextblks) + blockBits);
        }
    }

    /// <inheritdoc/>
    public int FixupChunkFormat(ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(inode);
        if (inode.Idata is not ErofsChunkIdata chunkState)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var entries = EntriesOf(inode, out var status);
        if (entries is null)
        {
            return status;
        }

        var unit = (chunkState.ChunkFormat & ErofsInode.ChunkFormatIndexes) != 0
            ? ErofsInode.ChunkIndexEntrySize
            : ErofsInode.BlockMapEntrySize;
        var count = inode.ExtentISize / unit;
        if (count > entries.Count)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var needs48Bit = (chunkState.ChunkFormat & ErofsInode.ChunkFormat48Bit) != 0;
        for (var index = 0; index < count; index++)
        {
            var chunk = entries[index];
            if (chunk.IsHole)
            {
                continue;
            }

            if (chunk.DeviceId != 0)
            {
                if (chunk.BlockAddress > uint.MaxValue)
                {
                    needs48Bit = true;
                    break;
                }
            }
            else if (_remappedBase + chunk.BlockAddress > uint.MaxValue)
            {
                needs48Bit = true;
                break;
            }
        }

        if (needs48Bit)
        {
            chunkState.ChunkFormat |= ErofsInode.ChunkFormat48Bit;
        }

        var starts = new ulong[count];
        var mask = (chunkState.ChunkFormat & ErofsInode.ChunkFormat48Bit) != 0
            ? (1UL << 48) - 1
            : uint.MaxValue;
        for (var index = 0; index < starts.Length; index++)
        {
            var chunk = entries[index];
            if (chunk.IsHole)
            {
                starts[index] = ErofsLayoutConstants.NullAddress;
                continue;
            }

            var startBlock = chunk.DeviceId != 0 ? chunk.BlockAddress : _remappedBase + chunk.BlockAddress;
            starts[index] = startBlock & mask;
        }

        chunkState.ChunkIndex = starts;
        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int WriteChunkIndexTable(ErofsInode inode, Span<byte> table)
    {
        ArgumentNullException.ThrowIfNull(inode);
        if (inode.Idata is not ErofsChunkIdata chunkState)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (table.Length < inode.ExtentISize)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var entries = EntriesOf(inode, out var status);
        if (entries is null)
        {
            return status;
        }

        var wide = (chunkState.ChunkFormat & ErofsInode.ChunkFormatIndexes) != 0;
        var unit = wide ? ErofsInode.ChunkIndexEntrySize : ErofsInode.BlockMapEntrySize;
        var mask = (chunkState.ChunkFormat & ErofsInode.ChunkFormat48Bit) != 0
            ? (1UL << 48) - 1
            : uint.MaxValue;
        var count = inode.ExtentISize / unit;
        if (count > entries.Count)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        for (var index = 0; index < count; index++)
        {
            var chunk = entries[index];
            ulong startBlock;
            if (chunk.IsHole)
            {
                startBlock = ErofsLayoutConstants.NullAddress;
            }
            else if (chunk.DeviceId != 0)
            {
                startBlock = chunk.BlockAddress;
            }
            else
            {
                startBlock = _remappedBase + chunk.BlockAddress;
            }

            startBlock &= mask;
            if (wide)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(table[(index * unit)..],
                    (ushort)(startBlock >> 32));
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(table[((index * unit) + 2)..],
                    (ushort)chunk.DeviceId);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(table[((index * unit) + 4)..],
                    (uint)startBlock);
            }
            else
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(table[(index * unit)..],
                    (uint)startBlock);
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Finishes the staged blobs: appends the primary-image blob and publishes the base every primary chunk
    /// address is rebased through, or reports the final block count of each declared blob device.
    /// <para>完成暂存的 blob：把主镜像 blob 追加进镜像并发布每个主镜像 chunk 地址重定基所用的基准，或报告每个已声明
    /// blob 设备的最终块数。</para></summary>
    /// <param name="context">Planning state owning the manager and the image sink.
    /// <para>持有管理器与镜像出口的规划状态。</para></param>
    /// <param name="blobDevices">Receives the block count of every blob device, empty when the chunks were staged into
    /// the primary image instead. <para>接收每个 blob 设备的块数；chunk 改暂存进主镜像时为空。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    internal int DumpBlobs(ErofsPlanContext context, out IReadOnlyList<(uint DeviceId, ulong Blocks)> blobDevices)
    {
        ArgumentNullException.ThrowIfNull(context);
        var devices = new List<(uint DeviceId, ulong Blocks)>();
        blobDevices = devices;

        if (_options.HasExtraDevices)
        {
            foreach (var blobStream in _blobs)
            {
                devices.Add((blobStream.DeviceId, context.BlockNumber((ulong)blobStream.Stream.Length)));
            }

            return ErofsPlannerStatus.Success;
        }

        var blob = _blobs[0].Stream;
        var dataBlobSize = (ulong)blob.Length;

        var manager = context.Manager
            ?? throw new InvalidOperationException("The blob data needs a buffer manager before it is dumped.");
        var head = manager.Allocate(ErofsBufferType.Data, dataBlobSize, 0, out var status);
        if (head is null)
        {
            return status;
        }

        manager.MapBlock(head.Block);
        var position = manager.Tell(head, false);
        if (position == ErofsLayoutConstants.NullAddress)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        _remappedBase = context.BlockNumber(position);
        if (context.Device is IErofsPlannerByteSink sink)
        {
            var copied = 0UL;
            var buffer = new byte[1 << 20];
            blob.Position = 0;
            while (copied < dataBlobSize)
            {
                var wanted = (int)Math.Min((ulong)buffer.Length, dataBlobSize - copied);
                var read = blob.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                status = sink.Write(position + copied, buffer.AsSpan(0, read));
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }

                copied += (ulong)read;
            }
        }

        manager.Drop(head, false);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Plans an inode whose bytes are all zero as holes. It is reached when an importer asks for zero fill; the
    /// host-directory importer never does, because a zero chunk is recognised by its digest instead.
    /// <para>把全部字节为零的 inode 规划为空洞。导入器请求零填充时会走到这里；宿主目录导入器绝不会，
    /// 因为那里的零 chunk 改为按摘要识别。</para></summary>
    /// <param name="context">Planning state the block geometry comes from. <para>块几何所来自的规划状态。</para></param>
    /// <param name="inode">Inode whose payload is entirely zero. <para>负载全部为零的 inode。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    internal int WriteZeroInode(ErofsPlanContext context, ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (inode.Size == 0)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var blockBits = context.BlockBits;
        var chunkBits = Ilog2(inode.Size - 1) + 1;
        if (chunkBits < blockBits)
        {
            chunkBits = blockBits;
        }

        if (chunkBits - blockBits > ErofsInode.ChunkFormatBlkBitsMask)
        {
            chunkBits = ErofsInode.ChunkFormatBlkBitsMask + blockBits;
        }

        var chunkSize = 1L << chunkBits;
        var count = (inode.Size + (ulong)chunkSize - 1) / (ulong)chunkSize;
        var chunkState = inode.Idata is ErofsChunkIdata existingState ? existingState : new ErofsChunkIdata();
        chunkState.ChunkFormat |= (ushort)(chunkBits - blockBits);
        inode.Idata = chunkState;
        var extentSize = count * ErofsInode.BlockMapEntrySize;
        if (extentSize > int.MaxValue)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        inode.ExtentISize = (int)extentSize;
        var entries = NewEntries(count);
        for (ulong position = 0; position < inode.Size; position += (ulong)chunkSize)
        {
            entries.Add(ErofsBlobChunk.Hole);
        }

        _indexes[inode] = entries;
        inode.DataLayout = ErofsDataLayout.ChunkBased;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Releases every blob stream and removes each temporary staging file.
    /// <para>释放所有 blob 流并删除每个临时暂存文件。</para></summary>
    public void Dispose()
    {
        foreach (var blobStream in _blobs)
        {
            blobStream.Dispose();
        }
    }

    /// <summary>Registers the all-zero digest as the hole chunk.
    /// <para>把全零摘要登记为空洞 chunk。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.OutOfMemory"/> when the
    /// zero buffer cannot be allocated. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；零缓冲无法分配时为
    /// <see cref="ErofsPlannerStatus.OutOfMemory"/>。</para></returns>
    private int InsertZeroChunk()
    {
        var chunkSize = 1 << _options.ChunkBits;
        try
        {
            var zeros = new byte[chunkSize];
            Span<byte> digest = stackalloc byte[DigestSize];
            _ = Sha256.ComputeHash(zeros, digest);
            _deviceChunks[(new BlobDigest(digest), 0)] = new ErofsBlobChunk(0, ErofsLayoutConstants.NullAddress,
                (ulong)chunkSize, -1);
        }
        catch (OutOfMemoryException)
        {
            return ErofsPlannerStatus.OutOfMemory;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Returns the chunk that holds one block's bytes, appending it to the blob when it is new
    ///. <para>返回持有某个块字节的 chunk，新 chunk 会被追加到 blob
    ///。</para></summary>
    /// <param name="data">Bytes of the chunk, of its real length rather than the padded chunk size.
    /// <para>chunk 的字节，长度为其真实长度而不是填充后的 chunk 大小。</para></param>
    /// <returns>The chunk entry, or <see langword="null"/> when the blob write fails.
    /// <para>chunk 表项；blob 写入失败时为 <see langword="null"/>。</para></returns>
    private ErofsBlobChunk? GetChunk(ReadOnlySpan<byte> data)
    {
        Span<byte> digest = stackalloc byte[DigestSize];
        _ = Sha256.ComputeHash(data, digest);
        var key = new BlobDigest(digest);
        if (_options.Dedupe && _deviceChunks.TryGetValue((key, _currentDeviceId), out var duplicated))
        {
            _savedByDeduplication += (ulong)data.Length;
            return duplicated.IsHole ? HoleChunk(_currentDeviceId) : duplicated;
        }

        var blockBits = _context.BlockBits;
        var blockSize = _context.BlockSize;
        var target = BlobOf(_currentDeviceId);
        var blobPosition = target.Stream.Position;
        if ((blobPosition & (blockSize - 1)) != 0)
        {
            return null;
        }

        var deviceId = _options.HasExtraDevices ? _currentDeviceId : 0;
        var chunk = new ErofsBlobChunk(deviceId, (ulong)(blobPosition >> blockBits), (ulong)data.Length, blobPosition);
        try
        {
            target.Stream.Write(data);
            var padding = (int)((ulong)data.Length & (ulong)(blockSize - 1));
            if (padding != 0)
            {
                target.Stream.Write(_zeros, 0, blockSize - padding);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return null;
        }

        _deviceChunks[(key, deviceId)] = chunk;
        return chunk;
    }

    private static ErofsBlobChunk HoleChunk(uint deviceId)
        => deviceId == 0 ? ErofsBlobChunk.Hole : new(deviceId, ErofsLayoutConstants.NullAddress, 0, -1);

    private BlobStream BlobOf(uint deviceId)
    {
        foreach (var blobStream in _blobs)
        {
            if (blobStream.DeviceId == deviceId)
            {
                return blobStream;
            }
        }

        throw new InvalidOperationException($"The chunk planner has no blob stream for device {deviceId}.");
    }

    private sealed class BlobStream : IDisposable
    {
        private readonly bool _temporary;
        private readonly string _path;

        internal BlobStream(uint deviceId, FileStream stream, bool temporary, string path)
        {
            DeviceId = deviceId;
            Stream = stream;
            _temporary = temporary;
            _path = path;
        }

        internal uint DeviceId { get; }

        internal FileStream Stream { get; }

        public void Dispose()
        {
            Stream.Dispose();
            if (!_temporary)
            {
                return;
            }

            try
            {
                File.Delete(_path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Merges runs of descents into larger chunks: the granularity is raised
    /// to the power of two shared by every data run, so a file whose runs are all multiples of a larger size carries
    /// fewer index entries. <para>把相邻的同类段并成更大的 chunk：粒度提升到每个数据段
    /// 共有的二次幂，使所有数据段都为更大尺寸整数倍的文件只携带更少的索引表项。</para></summary>
    /// <param name="context">Planning state the block geometry comes from. <para>块几何所来自的规划状态。</para></param>
    /// <param name="inode">Chunk-based node whose table shrinks. <para>索引表被缩小的 chunk-based 节点。</para></param>
    /// <param name="chunkBits">Chunk size the file was planned with. <para>规划该文件所用的 chunk 大小。</para></param>
    /// <param name="newChunkBits">Chunk size the runs allow. <para>各数据段允许的 chunk 大小。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.InvalidArgument"/> when the
    /// node carries no chunk index. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；节点没有 chunk 索引时为
    /// <see cref="ErofsPlannerStatus.InvalidArgument"/>。</para></returns>
    private int MergeChunks(ErofsPlanContext context, ErofsInode inode, int chunkBits, int newChunkBits)
    {
        var blockBits = context.BlockBits;
        if (newChunkBits - blockBits > ErofsInode.ChunkFormatBlkBitsMask)
        {
            newChunkBits = ErofsInode.ChunkFormatBlkBitsMask + blockBits;
        }

        var entries = EntriesOf(inode, out var status);
        if (entries is null || inode.Idata is not ErofsChunkIdata chunkState)
        {
            return entries is null ? status : ErofsPlannerStatus.InvalidArgument;
        }

        if (chunkBits < newChunkBits)
        {
            var unit = (chunkState.ChunkFormat & ErofsInode.ChunkFormatIndexes) != 0
                ? ErofsInode.ChunkIndexEntrySize
                : ErofsInode.BlockMapEntrySize;
            var countValue = (inode.Size + (1UL << newChunkBits) - 1) >> newChunkBits;
            if (countValue > int.MaxValue)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            var count = (int)countValue;
            var stride = 1 << (newChunkBits - chunkBits);
            var merged = new List<ErofsBlobChunk>(count);
            for (var destination = 0; destination < count; destination++)
            {
                merged.Add(entries[destination * stride]);
            }

            if ((ulong)(count * unit) >= (ulong)inode.ExtentISize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            _indexes[inode] = merged;
            inode.ExtentISize = count * unit;
            chunkBits = newChunkBits;
        }

        chunkState.ChunkFormat = (ushort)((chunkBits - blockBits)
            | (chunkState.ChunkFormat & ~ErofsInode.ChunkFormatBlkBitsMask));
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Decides whether a chunk continues the extent the previous one started
    ///. <para>判断某个 chunk 是否延续前一个 chunk 已开始的段
    ///。</para></summary>
    /// <param name="last">Previous chunk of the same file, or <see langword="null"/> for the first one.
    /// <para>同一文件的前一个 chunk；第一个为 <see langword="null"/>。</para></param>
    /// <param name="chunk">Chunk being considered. <para>正在考虑的 chunk。</para></param>
    /// <returns><see langword="true"/> when both occupy one contiguous run.
    /// <para>两者占据同一段连续空间时为 <see langword="true"/>。</para></returns>
    private bool CanMerge(ErofsBlobChunk? last, ErofsBlobChunk chunk)
    {
        if (last is not { } previous)
        {
            return true;
        }

        if (previous.IsHole && chunk.IsHole)
        {
            return true;
        }

        if (previous.DeviceId != chunk.DeviceId)
        {
            return false;
        }

        return (_context.Position(previous.BlockAddress) + previous.ChunkSize)
            == _context.Position(chunk.BlockAddress);
    }

    /// <summary>Folds one data run into the smallest power-of-two block count the merge may use
    ///. <para>把一个数据段折算进归并可用作粒度的最小二次幂块数
    ///。</para></summary>
    /// <param name="context">Planning state the block geometry comes from. <para>块几何所来自的规划状态。</para></param>
    /// <param name="start">Byte offset where the run starts. <para>该段起始字节偏移。</para></param>
    /// <param name="end">Byte offset where the run ends. <para>该段结束字节偏移。</para></param>
    /// <param name="minextblks">Running minimum, updated in place. <para>运行中的最小值，就地更新。</para></param>
    private static void UpdateMinextblks(ErofsPlanContext context, long start, long end, ref ulong minextblks)
    {
        var blocks = (ulong)(end - start) >> context.BlockBits;
        var low = blocks & (0UL - blocks);
        if (low != 0 && low < minextblks)
        {
            minextblks = low;
        }
    }

    /// <summary>Creates the index entry list for a chunk count. <para>为 chunk 数量创建索引表项列表。</para></summary>
    /// <param name="count">Number of chunks the file may occupy. <para>该文件可能占用的 chunk 数量。</para></param>
    /// <returns>An empty list sized for the count. <para>按该数量预分配的空列表。</para></returns>
    private static List<ErofsBlobChunk> NewEntries(ulong count)
        => new(count > int.MaxValue ? 0 : (int)count);

    /// <summary>Returns the recorded index entries of a chunk-based node.
    /// <para>返回 chunk-based 节点已记录的索引表项。</para></summary>
    /// <param name="inode">Chunk-based node. <para>chunk-based 节点。</para></param>
    /// <param name="status">Receives the negative status when the node has no entries.
    /// <para>节点没有表项时接收负状态。</para></param>
    /// <returns>The entries, or <see langword="null"/> when this planner never planned the node.
    /// <para>表项；本规划器从未规划该节点时为 <see langword="null"/>。</para></returns>
    private List<ErofsBlobChunk>? EntriesOf(ErofsInode inode, out int status)
    {
        if (_indexes.TryGetValue(inode, out var entries))
        {
            status = ErofsPlannerStatus.Success;
            return entries;
        }

        status = ErofsPlannerStatus.InvalidArgument;
        return null;
    }

    /// <summary>Returns the base-2 logarithm of an unsigned value, with the <c>ilog2(0) == 0</c> convention.
    /// <para>返回无符号值的以 2 为底对数，沿用 <c>ilog2(0) == 0</c> 的约定。</para></summary>
    /// <param name="value">Value to take the logarithm of. <para>待取对数的值。</para></param>
    /// <returns>The index of the highest set bit, or zero for zero.
    /// <para>最高置位的下标；为零时返回零。</para></returns>
    private static int Ilog2(ulong value) => value == 0 ? 0 : BitOperations.Log2(value);

    private readonly struct BlobDigest : IEquatable<BlobDigest>
    {
        private readonly ulong _first;
        private readonly ulong _second;
        private readonly ulong _third;
        private readonly ulong _fourth;

        /// <summary>Reads a 32-byte digest. <para>读取 32 字节摘要。</para></summary>
        /// <param name="digest">Digest bytes, at least 32 of them. <para>摘要字节，至少 32 字节。</para></param>
        internal BlobDigest(ReadOnlySpan<byte> digest)
        {
            _first = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(digest);
            _second = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(digest[8..]);
            _third = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(digest[16..]);
            _fourth = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(digest[24..]);
        }

        /// <inheritdoc/>
        public bool Equals(BlobDigest other)
            => _first == other._first && _second == other._second && _third == other._third
                && _fourth == other._fourth;

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is BlobDigest other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(_first, _second, _third, _fourth);
    }
}

internal static partial class ErofsSourceHoleProbe
{
    private const int SeekDataWhence = 3;

    private const int NoSuchDeviceOrAddress = 6;

    /// <summary>Asks where the next data byte starts.
    /// <para>询问下一个数据字节的起点。</para></summary>
    /// <param name="handle">Open source file. <para>已打开的源文件。</para></param>
    /// <param name="offset">Absolute file offset to search from. <para>开始搜索的绝对文件偏移。</para></param>
    /// <param name="dataOffset">Receives the next data byte, or <paramref name="offset"/> when the host cannot report
    /// holes. <para>接收下一个数据字节；宿主无法报告空洞时为 <paramref name="offset"/>。</para></param>
    /// <returns><see langword="false"/> when the file holds no data at or after the offset.
    /// <para>文件在该偏移及其后没有数据时为 <see langword="false"/>。</para></returns>
    internal static bool TryFindData(SafeFileHandle handle, long offset, out long dataOffset)
    {
        dataOffset = offset;
        if (!OperatingSystem.IsLinux())
        {
            return true;
        }

        long result;
        try
        {
            result = LSeek64((int)handle.DangerousGetHandle(), offset, SeekDataWhence);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }

        if (result >= 0)
        {
            dataOffset = result;
            return true;
        }

        return Marshal.GetLastPInvokeError() != NoSuchDeviceOrAddress;
    }

    /// <summary>Reads an exact range at an absolute offset without touching the descriptor position.
    /// <para>在绝对偏移处精确读取一段，且不改动描述符位置。</para></summary>
    /// <param name="handle">Open source file. <para>已打开的源文件。</para></param>
    /// <param name="destination">Buffer receiving the bytes. <para>接收字节的缓冲。</para></param>
    /// <param name="offset">Absolute file offset to read from. <para>读取的绝对文件偏移。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.InputOutput"/> on a short
    /// read or a failing descriptor. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；短读或描述符失败时为
    /// <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    internal static int ReadExactly(SafeFileHandle handle, Span<byte> destination, long offset)
    {
        var read = 0;
        try
        {
            while (read < destination.Length)
            {
                var count = RandomAccess.Read(handle, destination[read..], offset + read);
                if (count <= 0)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                read += count;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ObjectDisposedException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        return ErofsPlannerStatus.Success;
    }

    [LibraryImport("libc", EntryPoint = "lseek64", SetLastError = true)]
    private static partial long LSeek64(int fd, long offset, int whence);
}