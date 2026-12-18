using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed class ErofsMaintenanceSource : IDisposable
{
    private readonly Stream[] _streams;
    private readonly long[] _bases;
    private readonly long[] _lengths;
    private readonly bool _ownsStreams;
    private bool _disposed;

    private ErofsMaintenanceSource(Stream[] streams, bool ownsStreams)
    {
        _streams = streams;
        _ownsStreams = ownsStreams;
        _bases = new long[streams.Length];
        _lengths = new long[streams.Length];
        for (var i = 0; i < streams.Length; i++)
        {
            var length = streams[i].Length;
            var start = streams[i].Position;
            if (start < 0 || start > length)
            {
                throw new FileSystemCorruptedException("The image stream position must lie within its length.");
            }

            _bases[i] = start;
            _lengths[i] = length - start;
        }
    }

    internal static ErofsMaintenanceSource OpenPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        return new ErofsMaintenanceSource([stream], ownsStreams: true);
    }

    internal static ErofsMaintenanceSource FromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("A readable seekable image stream is required.", nameof(stream));
        }

        return new ErofsMaintenanceSource([stream], ownsStreams: false);
    }

    internal static ErofsMaintenanceSource FromStreams(IReadOnlyList<Stream> streams)
    {
        ArgumentNullException.ThrowIfNull(streams);
        if (streams.Count == 0)
        {
            throw new ArgumentException("At least one device stream is required.", nameof(streams));
        }

        var copy = new Stream[streams.Count];
        for (var i = 0; i < streams.Count; i++)
        {
            var stream = streams[i] ?? throw new ArgumentNullException(nameof(streams), $"Device stream {i} is null.");
            if (!stream.CanRead || !stream.CanSeek)
            {
                throw new ArgumentException($"Device stream {i} must be readable and seekable.", nameof(streams));
            }

            copy[i] = stream;
        }

        return new ErofsMaintenanceSource(copy, ownsStreams: false);
    }

    internal Stream Primary => _streams[0];

    internal long PrimaryLength => _lengths[0];

    internal int StreamCount => _streams.Length;

    internal IReadOnlyList<Stream> Streams => _streams;

    internal long? GetLength(int deviceId)
        => deviceId >= 0 && deviceId < _lengths.Length ? _lengths[deviceId] : null;

    internal long GetBase(int deviceId) => _bases[deviceId];

    internal bool TryRead(int deviceId, long offset, int length, Span<byte> destination, out string? failure)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (deviceId < 0 || deviceId >= _streams.Length)
        {
            failure = $"Device {deviceId} stream is not available.";
            return false;
        }

        if (offset < 0 || length < 0 || offset > _lengths[deviceId] || length > _lengths[deviceId] - offset)
        {
            failure = $"Range [{offset}, +{length}) exceeds device {deviceId} length {_lengths[deviceId]}.";
            return false;
        }

        if (destination.Length < length)
        {
            throw new ArgumentException("Destination buffer is smaller than the requested length.", nameof(destination));
        }

        try
        {
            var stream = _streams[deviceId];
            stream.Seek(_bases[deviceId] + offset, SeekOrigin.Begin);
            var filled = 0;
            while (filled < length)
            {
                var read = stream.Read(destination.Slice(filled, length - filled));
                if (read <= 0)
                {
                    failure = $"Short read at device {deviceId} offset {offset + filled}.";
                    return false;
                }

                filled += read;
            }

            failure = null;
            return true;
        }
        catch (IOException ex)
        {
            failure = ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsStreams)
        {
            foreach (var stream in _streams)
            {
                stream.Dispose();
            }
        }
    }
}

internal readonly record struct ErofsInodeLocation(bool InMetabox, long Offset);

internal sealed class ErofsAnalysisStoppedException : Exception
{
    internal ErofsAnalysisStoppedException()
        : base("EROFS maintenance analysis stopped by a budget.")
    {
    }
}

internal sealed class ErofsIssueSink
{
    private readonly List<ErofsCheckIssue> _issues = [];
    private readonly int _maximum;
    private bool _budgetRecorded;

    internal ErofsIssueSink(int maximum)
    {
        _maximum = maximum;
    }

    internal IReadOnlyList<ErofsCheckIssue> Issues => _issues;

    internal bool Truncated { get; private set; }

    internal void Add(ErofsIssueCode code, ErofsCheckSeverity severity, ErofsCheckCategory category, string message,
        string? path = null, ulong? inode = null, long? offset = null, ErofsRepairAction repair = ErofsRepairAction.None)
    {
        if (_issues.Count >= _maximum)
        {
            Truncated = true;
            return;
        }

        if (_issues.Count >= _maximum - 1 && !_budgetRecorded)
        {
            if (code != ErofsIssueCode.BudgetIssues)
            {
                _budgetRecorded = true;
                Truncated = true;
                _issues.Add(new ErofsCheckIssue
                {
                    Code = ErofsIssueCode.BudgetIssues,
                    Severity = ErofsCheckSeverity.Critical,
                    Category = ErofsCheckCategory.Budget,
                    Message = $"The issue budget of {_maximum} findings was exhausted; further findings were not recorded.",
                });
                throw new ErofsAnalysisStoppedException();
            }
        }

        _issues.Add(new ErofsCheckIssue
        {
            Code = code,
            Severity = severity,
            Category = category,
            Message = message,
            Path = path,
            Inode = inode,
            Offset = offset,
            RepairAction = repair,
        });
    }

    internal void Stop(ErofsIssueCode code, ErofsCheckCategory category, string message,
        string? path = null, ulong? inode = null, long? offset = null)
    {
        Truncated = true;
        Add(code, ErofsCheckSeverity.Critical, category, message, path, inode, offset);
        throw new ErofsAnalysisStoppedException();
    }
}

internal readonly record struct ErofsRepairEdit(ErofsRepairAction Action, long Offset, byte[] Value, string? Path, ulong? Inode, string Description);

internal static class ErofsMaintenanceBinary
{
    internal const int CompactInodeSize = 32;
    internal const int ExtendedInodeSize = 64;
    internal const ulong MetaboxNidFlag = 1UL << 63;
    internal const uint SuperblockOffset = 1024;
    internal const uint SuperblockChecksumSeed = 0x5045B54Au;
    internal const int MaxMetadataComponentSize = 512 * 1024 * 1024;
    internal const int FullIndexStartPad = 8;
    internal const int CompactIndexWindowPadding = 64;
    internal const int CompactIndexSlotSize = 4;
    internal const int CompactIndexMaxLclusterBits = 14;
    internal const int BlockMapEntrySize = 4;
    internal const int ChunkIndexEntrySize = 8;
    internal const int CopyBufferSize = 1 << 20;

    internal static long AlignUp(long value, long alignment)
        => checked((value + alignment - 1) / alignment * alignment);

    internal static bool IsKnownFileType(ushort mode)
        => (mode & ErofsInode.ModeTypeMask) is ErofsInode.ModeDirectory or ErofsInode.ModeRegularFile
            or ErofsInode.ModeSymlink or ErofsInode.ModeCharacterDevice or ErofsInode.ModeBlockDevice
            or ErofsInode.ModeFifo or ErofsInode.ModeSocket;

    internal static ErofsEntryKind KindOf(ushort mode)
        => (mode & ErofsInode.ModeTypeMask) switch
        {
            ErofsInode.ModeDirectory => ErofsEntryKind.Directory,
            ErofsInode.ModeRegularFile => ErofsEntryKind.RegularFile,
            ErofsInode.ModeSymlink => ErofsEntryKind.Symlink,
            ErofsInode.ModeCharacterDevice => ErofsEntryKind.CharacterDevice,
            ErofsInode.ModeBlockDevice => ErofsEntryKind.BlockDevice,
            ErofsInode.ModeFifo => ErofsEntryKind.Fifo,
            ErofsInode.ModeSocket => ErofsEntryKind.Socket,
            _ => ErofsEntryKind.Unknown,
        };

    internal static ErofsDumpDataLayout LayoutOf(ErofsDataLayout layout)
        => layout switch
        {
            ErofsDataLayout.Flat => ErofsDumpDataLayout.Flat,
            ErofsDataLayout.Inline => ErofsDumpDataLayout.Inline,
            ErofsDataLayout.Compressed => ErofsDumpDataLayout.Compressed,
            ErofsDataLayout.CompactIndexes => ErofsDumpDataLayout.CompactIndexes,
            ErofsDataLayout.ChunkBased => ErofsDumpDataLayout.ChunkBased,
            _ => ErofsDumpDataLayout.Compressed,
        };

    internal static string TagText(byte[] tag)
    {
        var length = Array.IndexOf(tag, (byte)0);
        if (length < 0)
        {
            length = tag.Length;
        }

        return System.Text.Encoding.UTF8.GetString(tag, 0, length);
    }

    internal static byte[] TrimTag(byte[] tag)
    {
        var length = Array.IndexOf(tag, (byte)0);
        if (length < 0)
        {
            length = tag.Length;
        }

        return tag.AsSpan(0, length).ToArray();
    }
}