using System.Buffers.Binary;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Firmware.Formats.Sparse.IO;

namespace UotanStudio.Comm.Protocols.Fastboot;

public sealed partial class FastbootSession
{
    /// <summary>Erases and flashes caller-supplied empty filesystems on userdata and available cache and metadata partitions. All images are checked before the first erase; a later device failure cannot roll back earlier writes.
    /// <para>擦除 userdata 及存在的 cache 和 metadata 分区并刷入调用方提供的空文件系统。首次擦除前检查全部镜像，设备后续失败无法回滚先前写入。</para></summary>
    /// <param name="imagePathProvider">Receives the partition name, filesystem type (ext4 or f2fs) and capacity in bytes. The trusted caller must supply a valid empty filesystem (raw or Android sparse) and keep it stable. Preflight checks the signature, geometry and single-download limit, not filesystem integrity or emptiness. No generator or erase-only fallback is used.
    /// <para>接收分区名、文件系统类型（ext4 或 f2fs）及字节容量。受信调用方须提供合法且稳定的空文件系统镜像（原始或 Android sparse）。预检核对签名、几何及单次下载上限，不验证文件系统完整性或是否为空。不调用生成器或回退为仅擦除。</para></param>
    /// <param name="cancellationToken">Cancels preparation or transfer. <para>取消准备或传输。</para></param>
    /// <exception cref="FastbootException">A required query, preflight, erase, download or flash failed. <para>必需的查询、预检、擦除、下载或刷写失败。</para></exception>
    /// <exception cref="InvalidDataException">An image path is empty or the image is incompatible with its target. <para>镜像路径为空或镜像与目标不兼容。</para></exception>
    /// <exception cref="NotSupportedException">A target filesystem is not supported. <para>不支持目标文件系统。</para></exception>
    public void WipeAndFormatUserData(Func<string, string, long, string> imagePathProvider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imagePathProvider);
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        InvalidateVariableCache();
        var targets = GetWipeTargets(cancellationToken);
        var checks = new FlashPartitionOptions { VerifyCapacity = false };
        List<(string Partition, FileStream Image)> prepared = [];
        try
        {
            foreach (var (partition, type) in targets)
            {
                if (type is not ("ext4" or "f2fs"))
                {
                    throw new NotSupportedException($"Cannot format {partition} as {type}.");
                }

                var reply = ExecuteCommand(FastbootConstants.CommandGetVar + FastbootConstants.VarPartitionSizePrefix + partition, cancellationToken);
                reply.ThrowIfFailed();
                if (!TryParseDeviceSize(reply.Info, out var capacity) || capacity == 0)
                {
                    throw new FastbootException(FastbootResponseState.Fail, $"Invalid partition size for {partition}.");
                }

                var path = imagePathProvider(partition, type, capacity);
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new InvalidDataException($"No format image for {partition}.");
                }

                var image = File.OpenRead(path);
                prepared.Add((partition, image));
                FlashPartitionPreflight.Validate(this, partition, image.Length, checks, cancellationToken);
                if (_maxDownloadSize is null)
                {
                    throw new FastbootException(FastbootResponseState.Fail, "Cannot confirm max-download-size before erase.");
                }

                ValidateFormatImage(image, type, capacity, cancellationToken);
                image.Position = 0;
            }

            foreach (var (partition, image) in prepared)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ExecuteCommand(FastbootConstants.CommandErase + partition, cancellationToken).ThrowIfFailed();
                FlashPartition(partition, image, image.Length, cancellationToken: cancellationToken, resolveSlot: false,
                    options: FlashPartitionOptions.PreparedSparseChunks).ThrowIfFailed();
            }
        }
        finally
        {
            foreach (var (_, image) in prepared)
            {
                image.Dispose();
            }
        }
    }

    private static void ValidateFormatImage(Stream image, string type, long capacity, CancellationToken cancellationToken)
    {
        if (image.Length < 4 || capacity < 2048)
        {
            throw new InvalidDataException("Format image or partition too small.");
        }

        Span<byte> magic = stackalloc byte[4];
        image.ReadExactly(magic);
        image.Position = 0;
        using Stream logical = BinaryPrimitives.ReadUInt32LittleEndian(magic) == SparseFormat.SparseHeaderMagic
            ? new SparseReadStream(SparseReader.FromStream(image, true, false, 1_048_576, cancellationToken, capacity), requireExactRawData: true)
            : new BoundedReadStream(image, image.Length, leaveOpen: true);
        if (logical.Length != capacity)
        {
            throw new InvalidDataException($"Format image expands to {logical.Length} bytes; expected {capacity}.");
        }

        Span<byte> superblock = stackalloc byte[1024];
        logical.Position = 1024;
        logical.ReadExactly(superblock);
        if (type == "ext4")
        {
            var shift = BinaryPrimitives.ReadUInt32LittleEndian(superblock[24..]);
            var blocks = BinaryPrimitives.ReadUInt32LittleEndian(superblock[4..])
                | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(superblock[336..]) << 32);
            if (BinaryPrimitives.ReadUInt16LittleEndian(superblock[56..]) == 0xEF53 && shift <= 6 &&
                blocks == (ulong)capacity >> (10 + (int)shift) && capacity % (1024L << (int)shift) == 0)
            {
                return;
            }
        }
        else if (BinaryPrimitives.ReadUInt32LittleEndian(superblock) == 0xF2F52010 &&
                 BinaryPrimitives.ReadUInt32LittleEndian(superblock[16..]) == 12 &&
                 BinaryPrimitives.ReadUInt64LittleEndian(superblock[36..]) == (ulong)capacity / 4096 && capacity % 4096 == 0)
        {
            return;
        }

        throw new InvalidDataException($"Expected a {type} filesystem matching the partition capacity.");
    }
}