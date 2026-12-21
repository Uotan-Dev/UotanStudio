using System.Buffers.Binary;
using System.IO.Compression;

namespace UotanStudio.Compress.Formats.Zip;

/// <summary>
/// Bounded repair of the end-of-central-directory record before <see cref="ZipArchive"/> reads it.
/// <para>在 <see cref="ZipArchive"/> 读取前对中央目录结束记录做有界修复。</para></summary>
internal static class ZipEndRecordRepair
{
    private const int EndRecordLength = 22;
    private const int SearchWindow = EndRecordLength + ushort.MaxValue;
    private const uint EndRecordSignature = 0x06054b50;
    private const uint CentralDirectorySignature = 0x02014b50;
    private const int MaximumEntries = 1 << 20;
    private const int MaximumDirectoryBytes = 512 << 20;

    /// <summary>
    /// Repairs the end record of an unencrypted ZIP32 archive whose central-directory offset or entry count does not
    /// match the bytes on disk. Signed HarmonyOS and Android containers insert a signing block before the central
    /// directory; some producers leave the end record pointing at the block or carrying a stale entry count, which
    /// makes <see cref="ZipArchive"/> reject the container. The file itself is never modified: a bounded in-memory
    /// copy with a corrected end record is handed to <see cref="ZipArchive"/>, which still owns entry parsing.
    /// <para>当未加密 ZIP32 归档的中央目录偏移或条目数与磁盘字节不一致时修复结束记录。已签名的鸿蒙与 Android 容器会在
    /// 中央目录前插入签名块；部分生产者把结束记录留在块上或写入过期条目数，导致 <see cref="ZipArchive"/> 拒绝容器。
    /// 文件本身不会被修改：带修正结束记录的有界内存副本交给 <see cref="ZipArchive"/>，条目解析仍由它负责。</para></summary>
    /// <param name="stream">Readable, seekable stream positioned at the archive start.
    /// <para>定位在归档起始处、可读且可定位的流。</para></param>
    /// <returns>A seekable stream positioned at the archive start containing either the original bytes or a repaired
    /// copy; the caller owns it and may dispose it in place of the original stream.
    /// <para>定位在归档起始处的可定位流，内容为原始字节或修复后的副本；调用方拥有该流，可代替原始流释放它。</para></returns>
    internal static Stream Prepare(Stream stream)
    {
        var length = stream.Length;
        if (length < EndRecordLength || length > int.MaxValue)
        {
            return stream;
        }

        var record22 = new byte[EndRecordLength];
        stream.Position = length - EndRecordLength;
        stream.ReadExactly(record22);
        if (BinaryPrimitives.ReadUInt32LittleEndian(record22) == EndRecordSignature
            && BinaryPrimitives.ReadUInt16LittleEndian(record22[20..]) == 0)
        {
            var statedEntries = BinaryPrimitives.ReadUInt16LittleEndian(record22[10..]);
            var statedSize = BinaryPrimitives.ReadUInt32LittleEndian(record22[12..]);
            var statedOffset = BinaryPrimitives.ReadUInt32LittleEndian(record22[16..]);
            if (statedEntries > 0 && statedSize >= 46 && statedSize <= MaximumDirectoryBytes
                && (long)statedOffset + statedSize == length - EndRecordLength)
            {
                var quickDirectory = new byte[(int)statedSize];
                stream.Position = statedOffset;
                stream.ReadExactly(quickDirectory);
                if (CountCentralDirectoryEntries(quickDirectory) == statedEntries)
                {
                    stream.Position = 0;
                    return stream;
                }
            }
        }

        var tailLength = (int)Math.Min(length, SearchWindow);
        var tail = new byte[tailLength];
        stream.Position = length - tailLength;
        stream.ReadExactly(tail);
        var end = FindEndRecord(tail);
        if (end < 0)
        {
            return stream;
        }

        var record = tail.AsSpan(end);
        var disk = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        var startDisk = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
        var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        var endOffset = length - tailLength + end;
        if (disk != 0 || startDisk != 0 || entries == 0
            || size < 46 || size > MaximumDirectoryBytes || size > endOffset)
        {
            return stream;
        }

        var actualOffset = endOffset - (long)size;
        if (actualOffset > int.MaxValue)
        {
            return stream;
        }

        var directory = new byte[(int)size];
        stream.Position = actualOffset;
        stream.ReadExactly(directory);
        var actualEntries = CountCentralDirectoryEntries(directory);
        if (actualEntries <= 0 || actualEntries > MaximumEntries || actualEntries > ushort.MaxValue)
        {
            return stream;
        }

        if (offset == actualOffset && entries == actualEntries
            && commentLength == tailLength - end - EndRecordLength)
        {
            return stream;
        }

        var endIndex = checked((int)endOffset);
        Span<byte> entryCount = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(entryCount, (ushort)actualEntries);
        Span<byte> comment = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(comment, (ushort)(tailLength - end - EndRecordLength));
        Span<byte> offsetBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(offsetBytes, (uint)actualOffset);
        return new PatchedReadOnlyStream(stream, length,
        [
            (endIndex + 8, entryCount.ToArray()),
            (endIndex + 10, entryCount.ToArray()),
            (endIndex + 20, comment.ToArray()),
            (endIndex + 16, offsetBytes.ToArray())
        ]);
    }

    private static int FindEndRecord(byte[] tail)
    {
        for (var trailing = 0; trailing <= ushort.MaxValue; trailing++)
        {
            var index = tail.Length - EndRecordLength - trailing;
            if (index < 0)
            {
                return -1;
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(index)) == EndRecordSignature)
            {
                return index;
            }
        }

        return -1;
    }

    private static int CountCentralDirectoryEntries(byte[] directory)
    {
        var count = 0;
        var cursor = 0;
        while (directory.Length - cursor >= 46)
        {
            if (count >= MaximumEntries)
            {
                return -1;
            }

            var header = directory.AsSpan(cursor);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != CentralDirectorySignature
                || (BinaryPrimitives.ReadUInt16LittleEndian(header[8..]) & 1) != 0
                || BinaryPrimitives.ReadUInt32LittleEndian(header[20..]) == uint.MaxValue
                || BinaryPrimitives.ReadUInt32LittleEndian(header[24..]) == uint.MaxValue)
            {
                return -1;
            }

            var recordLength = 46 + BinaryPrimitives.ReadUInt16LittleEndian(header[28..])
                + BinaryPrimitives.ReadUInt16LittleEndian(header[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            if (recordLength > directory.Length - cursor)
            {
                return -1;
            }

            cursor += recordLength;
            count++;
        }

        return cursor == directory.Length ? count : -1;
    }

    private sealed class PatchedReadOnlyStream(Stream source, long length, (long Offset, byte[] Bytes)[] patches) : Stream
    {
        private readonly Stream _source = source ?? throw new ArgumentNullException(nameof(source));
        private readonly long _length = length >= 0 ? length : throw new ArgumentOutOfRangeException(nameof(length));
        private readonly (long Offset, byte[] Bytes)[] _patches = patches ?? throw new ArgumentNullException(nameof(patches));
        private long _position;
        private bool _disposed;

        public override bool CanRead => !_disposed;
        public override bool CanSeek => !_disposed;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_position >= _length || buffer.IsEmpty)
            {
                return 0;
            }

            var wanted = (int)Math.Min(buffer.Length, _length - _position);
            if (_source.Position != _position)
            {
                _source.Position = _position;
            }

            var read = _source.Read(buffer[..wanted]);
            if (read > 0)
            {
                ApplyPatches(_position, buffer[..read]);
                _position += read;
            }

            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(_position + offset),
                SeekOrigin.End => checked(_length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (target < 0 || target > _length)
            {
                throw new IOException("The requested position is outside the stream.");
            }

            _position = target;
            return target;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _source.Dispose();
            }

            base.Dispose(disposing);
        }

        private void ApplyPatches(long start, Span<byte> destination)
        {
            var end = start + destination.Length;
            foreach (var (offset, bytes) in _patches)
            {
                var overlapStart = Math.Max(start, offset);
                var overlapEnd = Math.Min(end, offset + bytes.Length);
                if (overlapStart >= overlapEnd)
                {
                    continue;
                }

                var sourceIndex = (int)(overlapStart - offset);
                var count = (int)(overlapEnd - overlapStart);
                bytes.AsSpan(sourceIndex, count).CopyTo(destination[(int)(overlapStart - start)..]);
            }
        }
    }
}