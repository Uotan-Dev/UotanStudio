using System.Buffers.Binary;
using UotanStudio.Compress.Processor.Lzms;
using UotanStudio.Hash.Digests;
using UotanStudio.WindowsImage.Compression;

namespace UotanStudio.WindowsImage.Wim;

internal sealed class WimCompressedResourceStream : Stream
{
    internal const int MinimumChunkSize = 4;
    internal const int MaximumChunkSize = ushort.MaxValue;
    internal const int MaximumChunkCount = 1 << 20;
    internal const long MaximumTotalOutputBytes = 1L << 30;

    private const uint CodecMask = 0x07;
    private const uint XpressFlag = 0x20000;
    private const uint LzxFlag = 0x40000;
    private const uint LzmsFlag = 0x80000;
    private const uint CodecFlagMask = XpressFlag | LzxFlag | LzmsFlag;
    private const uint DefaultWimVersion = 0x10D00;
    private const uint SolidWimVersion = 0xE00;

    private readonly Stream _source;
    private readonly long _resourceOffset;
    private readonly long _storedSize;
    private readonly int _chunkSize;
    private readonly int _totalChunks;
    private readonly long[] _chunkOffsets;
    private readonly WindowsImageCodec _codec;
    private readonly byte[] _expectedHash;
    private readonly CancellationToken _cancellationToken;
    private readonly DigestAccumulator _hasher;
    private readonly byte[] _compressed;
    private readonly byte[] _decoded;
    private readonly long _expectedUncompressedSize;
    private int _chunkIndex;
    private int _decodedLength;
    private int _decodedPosition;
    private long _totalOutput;
    private bool _atEnd;
    private bool _hashVerified;
    private bool _disposed;

    internal WimCompressedResourceStream(
        Stream source,
        WimResourceInfo resource,
        WimHeaderInfo header,
        CancellationToken cancellationToken,
        bool isEsd,
        long? expectedUncompressedSize = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(header);
        if (!resource.IsCompressed) { throw new ArgumentException("The resource is not marked compressed.", nameof(resource)); }
        if (resource.Hash.Length != Sha1.HashSizeInBytes) { throw new InvalidDataException("The WIM resource hash must contain 20 bytes."); }
        if (resource.Offset < 0 || resource.StoredSize < 0 || resource.Size < 0 || resource.Offset > source.Length || resource.StoredSize > source.Length - resource.Offset)
        {
            throw new InvalidDataException("The compressed WIM resource is outside the input bounds.");
        }
        if (header.CompressionSize < MinimumChunkSize || header.CompressionSize > MaximumChunkSize || (header.CompressionSize % 4) != 0)
        {
            throw new InvalidDataException("The WIM chunk size is outside the supported 4-byte chunk offset table range.");
        }
        if (header.Version is not (DefaultWimVersion or SolidWimVersion))
        {
            throw new NotSupportedException("This WIM version is not supported by the compressed resource reader.");
        }
        var highFlags = header.Flags & CodecFlagMask;
        _codec = highFlags switch
        {
            XpressFlag => WindowsImageCodec.XpressHuffman,
            LzxFlag => WindowsImageCodec.Lzx,
            LzmsFlag => WindowsImageCodec.Lzms,
            _ => (header.Flags & CodecMask) switch
            {
                1 => WindowsImageCodec.Xpress,
                2 => WindowsImageCodec.XpressHuffman,
                3 => WindowsImageCodec.Lzx,
                4 => WindowsImageCodec.Lzms,
                0 => throw new InvalidDataException("A compressed WIM resource uses the 'no compression' header flag."),
                _ => throw new NotSupportedException("This WIM compression format is not defined."),
            },
        };
        if (isEsd && _codec == WindowsImageCodec.Lzms)
        {
            throw new NotSupportedException("Non-solid ESD LZMS resources are not supported; use a resource with the solid flag.");
        }
        if (expectedUncompressedSize is < 0 or > MaximumTotalOutputBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedUncompressedSize));
        }
        _source = source;
        _resourceOffset = resource.Offset;
        _storedSize = resource.StoredSize;
        _expectedUncompressedSize = expectedUncompressedSize ?? resource.Size;
        _chunkSize = (int)header.CompressionSize;
        _expectedHash = resource.Hash.ToArray();
        _cancellationToken = cancellationToken;
        _hasher = Sha1.CreateAccumulator();
        _compressed = new byte[_chunkSize];
        _decoded = new byte[_chunkSize];

        var chunkCount = checked((_expectedUncompressedSize + _chunkSize - 1) / _chunkSize);
        if (chunkCount > MaximumChunkCount) { throw new InvalidDataException("The WIM resource has too many compressed chunks."); }
        _totalChunks = (int)chunkCount;
        _chunkOffsets = new long[_totalChunks];
        if (_totalChunks > 1)
        {
            var tableLength = checked(4 * (_totalChunks - 1));
            if (tableLength > _storedSize) { throw new InvalidDataException("The WIM chunk offset table exceeds the stored resource size."); }
            var table = new byte[tableLength];
            ReadFromSource(table, _resourceOffset);
            _chunkOffsets[0] = tableLength;
            for (var i = 1; i < _totalChunks; i++)
            {
                var offset = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((i - 1) * 4));
                if (offset <= _chunkOffsets[i - 1] || offset >= _storedSize)
                {
                    throw new InvalidDataException("The WIM chunk offset table is not strictly increasing within the resource.");
                }
                _chunkOffsets[i] = offset;
            }
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _expectedUncompressedSize;
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(Span<byte> buffer)
    {
        ThrowIfDisposed();
        _cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty) { return 0; }
        var copied = 0;
        while (copied < buffer.Length)
        {
            if (_decodedPosition >= _decodedLength)
            {
                if (_atEnd) { break; }
                DecodeNextChunk();
            }
            var take = Math.Min(buffer.Length - copied, _decodedLength - _decodedPosition);
            _decoded.AsSpan(_decodedPosition, take).CopyTo(buffer[copied..]);
            _hasher.Append(_decoded.AsSpan(_decodedPosition, take));
            _decodedPosition += take;
            _totalOutput += take;
            copied += take;
            _cancellationToken.ThrowIfCancellationRequested();
        }
        if (_atEnd && !_hashVerified)
        {
            if (_totalOutput != _expectedUncompressedSize)
            {
                throw new InvalidDataException("The decompressed WIM resource size does not match its resource table entry.");
            }
            VerifyHash();
        }
        return copied;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _hasher.Dispose();
        }
        base.Dispose(disposing);
    }

    private void DecodeNextChunk()
    {
        if (_chunkIndex >= _totalChunks)
        {
            if (_totalOutput != _expectedUncompressedSize)
            {
                throw new InvalidDataException("The decompressed WIM resource size does not match its resource table entry.");
            }
            _atEnd = true;
            return;
        }
        var start = _chunkOffsets[_chunkIndex];
        var end = _chunkIndex + 1 < _totalChunks ? _chunkOffsets[_chunkIndex + 1] : _storedSize;
        var compressedLength = end - start;
        if (compressedLength <= 0 || compressedLength > _chunkSize)
        {
            throw new InvalidDataException("The WIM chunk compressed length is invalid or exceeds the chunk size.");
        }
        var input = _compressed.AsSpan(0, (int)compressedLength);
        ReadFromSource(input, checked(_resourceOffset + start));
        _chunkIndex++;
        var isLast = _chunkIndex == _totalChunks;
        var expectedLength = GetExpectedChunkLength();
        if (compressedLength == expectedLength)
        {
            input.CopyTo(_decoded.AsSpan(0, expectedLength));
            _decodedLength = expectedLength;
        }
        else
        {
            _decodedLength = DecodeChunk(input, expectedLength);
        }
        if (_totalOutput + _decodedLength > MaximumTotalOutputBytes) { throw new InvalidDataException("The decompressed WIM resource exceeds the configured output limit."); }
        _decodedPosition = 0;
        if (isLast) { _atEnd = true; }
    }

    private int GetExpectedChunkLength()
    {
        var remaining = _expectedUncompressedSize - _totalOutput;
        if (remaining <= 0) { throw new InvalidDataException("The WIM chunk does not match the declared uncompressed resource size."); }
        return (int)Math.Min(remaining, _chunkSize);
    }

    private int DecodeChunk(ReadOnlySpan<byte> input, int expectedLength) => _codec switch
    {
        WindowsImageCodec.Xpress => DecodeXpress(input, expectedLength),
        WindowsImageCodec.XpressHuffman => DecodeXpressHuffman(input, expectedLength),
        WindowsImageCodec.Lzx => DecodeLzx(input, expectedLength),
        WindowsImageCodec.Lzms => DecodeLzms(input, expectedLength),
        _ => throw new NotSupportedException("This WIM compression format is not supported by this reader."),
    };

    private int DecodeXpress(ReadOnlySpan<byte> input, int expectedLength)
    {
        if (!WindowsImageCodecs.TryDecompressXpressBlock(input, _decoded.AsSpan(0, expectedLength), out var written) || written != expectedLength)
        {
            throw new InvalidDataException("The XPRESS WIM chunk is malformed or has an unexpected output size.");
        }
        return written;
    }

    private int DecodeXpressHuffman(ReadOnlySpan<byte> input, int expectedLength)
    {
        if (!WindowsImageCodecs.TryDecompressXpressHuffmanBlock(input, _decoded.AsSpan(0, expectedLength), out var written) || written != expectedLength)
        {
            throw new InvalidDataException("The XPRESS Huffman WIM chunk is malformed or has an unexpected output size.");
        }
        return written;
    }

    private int DecodeLzx(ReadOnlySpan<byte> input, int expectedLength)
    {
        var written = WindowsImageCodecs.DecompressLzxBlock(input, _decoded.AsSpan(0, expectedLength));
        if (written != expectedLength) { throw new InvalidDataException("The LZX WIM chunk is malformed or has an unexpected output size."); }
        return written;
    }

    private int DecodeLzms(ReadOnlySpan<byte> input, int expectedLength)
    {
        new LzmsDecoder().DecompressInto(input, _decoded.AsSpan(0, expectedLength));
        return expectedLength;
    }

    private void ReadFromSource(Span<byte> destination, long offset)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        lock (_source)
        {
            _source.Position = offset;
            _source.ReadExactly(destination);
        }
    }

    private void VerifyHash()
    {
        var actual = _hasher.GetHashAndReset();
        if (!actual.AsSpan().SequenceEqual(_expectedHash))
        {
            throw new InvalidDataException("The SHA-1 hash of the decompressed WIM resource does not match its resource table entry.");
        }
        _hashVerified = true;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}