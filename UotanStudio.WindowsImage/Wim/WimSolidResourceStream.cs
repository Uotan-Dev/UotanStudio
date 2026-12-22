using System.Buffers.Binary;
using UotanStudio.Compress.Processor.Lzms;
using UotanStudio.Hash.Digests;
using UotanStudio.WindowsImage.Compression;

namespace UotanStudio.WindowsImage.Wim;

internal sealed class WimSolidResourceStream : Stream
{
    internal const long SolidResourceMagic = 0x1_0000_0000L;
    internal const long MaximumUncompressedBytes = 1L << 30;
    internal const int MaximumChunkSize = 1 << 26;
    internal const int MaximumChunkCount = 1 << 20;

    private const int SolidHeaderSize = 16;
    private const uint CompressionValueMask = 0x03FF_FFFF;

    private readonly Stream _source;
    private readonly long _dataStart;
    private readonly long _windowOffset;
    private readonly long _uncompressedSize;
    private readonly int[] _chunkLengths;
    private readonly WindowsImageCodec _codec;
    private readonly LzmsDecoder? _lzmsDecoder;
    private readonly byte[] _compressed;
    private readonly byte[] _decoded;
    private readonly byte[] _expectedHash;
    private readonly CancellationToken _cancellationToken;
    private readonly byte[] _output;
    private int _outputPosition;
    private int _readPosition;
    private int _chunkIndex;
    private long _inputPosition;
    private bool _atEnd;
    private bool _hashVerified;
    private bool _disposed;

    internal WimSolidResourceStream(
        Stream source,
        WimResourceInfo resource,
        long windowOffset,
        long windowLength,
        byte[] expectedHash,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(expectedHash);
        cancellationToken.ThrowIfCancellationRequested();
        if (!resource.IsSolid || resource.Size != SolidResourceMagic)
        {
            throw new ArgumentException("The resource is not a raw solid WIM resource.", nameof(resource));
        }
        if (expectedHash.Length != Sha1.HashSizeInBytes)
        {
            throw new ArgumentException("The WIM solid resource hash must contain 20 bytes.", nameof(expectedHash));
        }
        if (resource.Offset < 0 || resource.StoredSize < SolidHeaderSize || resource.Offset > source.Length || resource.StoredSize > source.Length - resource.Offset)
        {
            throw new InvalidDataException("The solid WIM resource is outside the input bounds.");
        }
        if (windowOffset < 0 || windowLength <= 0 || windowLength > MaximumUncompressedBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(windowLength));
        }
        if (windowOffset > MaximumUncompressedBytes - windowLength)
        {
            throw new InvalidDataException("The solid resource window exceeds the configured output limit.");
        }

        var header = ReadHeader(source, resource, cancellationToken);
        if (windowOffset > header.UncompressedSize || windowLength > header.UncompressedSize - windowOffset)
        {
            throw new InvalidDataException("The solid resource window exceeds the uncompressed resource size.");
        }

        var chunkCount = (header.UncompressedSize + header.ChunkSize - 1) / header.ChunkSize;
        if (chunkCount > MaximumChunkCount)
        {
            throw new InvalidDataException("The solid WIM resource has too many chunks.");
        }
        var tableLength = checked(4 * chunkCount);
        var available = resource.StoredSize - SolidHeaderSize;
        if (tableLength > available)
        {
            throw new InvalidDataException("The WIM solid chunk size table exceeds the stored resource size.");
        }
        var table = new byte[(int)tableLength];
        ReadFromSource(source, resource.Offset + SolidHeaderSize, table, cancellationToken);
        _chunkLengths = new int[(int)chunkCount];
        long totalCompressed = 0;
        for (var i = 0; i < _chunkLengths.Length; i++)
        {
            var chunkOffset = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(i * 4));
            if (chunkOffset == 0 || chunkOffset > (uint)header.ChunkSize)
            {
                throw new InvalidDataException("The WIM solid chunk length is invalid or exceeds the chunk size.");
            }
            var chunkStart = (long)i * header.ChunkSize;
            var expectedLength = (int)Math.Min(header.ChunkSize, header.UncompressedSize - chunkStart);
            if (chunkOffset > (uint)expectedLength)
            {
                throw new InvalidDataException("The WIM solid chunk compressed length exceeds its output length.");
            }
            totalCompressed += chunkOffset;
            if (totalCompressed > available - tableLength)
            {
                throw new InvalidDataException("The WIM solid chunk data exceeds the stored resource size.");
            }
            _chunkLengths[i] = (int)chunkOffset;
        }

        _source = source;
        _dataStart = resource.Offset + SolidHeaderSize + tableLength;
        _windowOffset = windowOffset;
        _uncompressedSize = header.UncompressedSize;
        _codec = header.Codec;
        _lzmsDecoder = header.Codec == WindowsImageCodec.Lzms ? new LzmsDecoder() : null;
        _compressed = new byte[header.ChunkSize];
        _decoded = new byte[header.ChunkSize];
        _expectedHash = expectedHash.ToArray();
        _cancellationToken = cancellationToken;
        _output = new byte[(int)windowLength];
    }

    internal static WimSolidHeader ReadHeader(Stream source, WimResourceInfo resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        if (!resource.IsSolid || resource.Size != SolidResourceMagic)
        {
            throw new ArgumentException("The resource is not a raw solid WIM resource.", nameof(resource));
        }
        if (resource.Offset < 0 || resource.StoredSize < SolidHeaderSize || resource.Offset > source.Length || resource.StoredSize > source.Length - resource.Offset)
        {
            throw new InvalidDataException("The solid WIM resource is outside the input bounds.");
        }
        Span<byte> prefix = stackalloc byte[SolidHeaderSize];
        ReadFromSource(source, resource.Offset, prefix, cancellationToken);
        var uncompressed = BinaryPrimitives.ReadUInt64LittleEndian(prefix);
        if (uncompressed == 0 || uncompressed > (ulong)MaximumUncompressedBytes)
        {
            throw new InvalidDataException("The WIM solid uncompressed size is outside the supported range.");
        }
        var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(prefix[8..]);
        if (chunkSize < 4 || chunkSize > MaximumChunkSize || !IsPowerOfTwo(chunkSize))
        {
            throw new InvalidDataException("The WIM solid chunk size is invalid.");
        }
        var value = BinaryPrimitives.ReadUInt32LittleEndian(prefix[12..]) & CompressionValueMask;
        var codec = value switch
        {
            1 => WindowsImageCodec.XpressHuffman,
            2 => WindowsImageCodec.Lzx,
            3 => WindowsImageCodec.Lzms,
            _ => throw new NotSupportedException("The WIM solid compression format is not supported by this reader."),
        };
        return new WimSolidHeader((long)uncompressed, (int)chunkSize, codec);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _output.Length;
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(Span<byte> buffer)
    {
        ThrowIfDisposed();
        _cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty || _readPosition >= _output.Length)
        {
            return 0;
        }
        while (_outputPosition < _output.Length && !_atEnd)
        {
            DecodeNextChunk();
            var chunkStart = (long)(_chunkIndex - 1) * _decoded.Length;
            var chunkEnd = chunkStart + _decoded.Length;
            var overlapStart = Math.Max(chunkStart, _windowOffset);
            var overlapEnd = Math.Min(chunkEnd, _windowOffset + _output.Length);
            if (overlapEnd <= overlapStart)
            {
                continue;
            }
            var sourceOffset = (int)(overlapStart - chunkStart);
            var destinationOffset = (int)(overlapStart - _windowOffset);
            var count = (int)(overlapEnd - overlapStart);
            _decoded.AsSpan(sourceOffset, count).CopyTo(_output.AsSpan(destinationOffset));
            _outputPosition = destinationOffset + count;
        }
        if (_outputPosition >= _output.Length)
        {
            _atEnd = true;
        }
        if (_atEnd && !_hashVerified)
        {
            var actual = Sha1.ComputeHash(_output);
            if (!actual.AsSpan().SequenceEqual(_expectedHash))
            {
                throw new InvalidDataException("The SHA-1 hash of the solid WIM resource window does not match its lookup table entry.");
            }
            _hashVerified = true;
        }
        var take = Math.Min(buffer.Length, _output.Length - _readPosition);
        _output.AsSpan(_readPosition, take).CopyTo(buffer);
        _readPosition += take;
        _cancellationToken.ThrowIfCancellationRequested();
        return take;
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
        if (disposing)
        {
            _disposed = true;
        }
        base.Dispose(disposing);
    }

    private void DecodeNextChunk()
    {
        if (_chunkIndex >= _chunkLengths.Length)
        {
            _atEnd = true;
            return;
        }
        var compressedLength = _chunkLengths[_chunkIndex];
        var chunkStart = (long)_chunkIndex * _decoded.Length;
        var expectedLength = (int)Math.Min(_decoded.Length, _uncompressedSize - chunkStart);
        ReadFromSource(_source, _dataStart + _inputPosition, _compressed.AsSpan(0, compressedLength), _cancellationToken);
        _inputPosition += compressedLength;
        _chunkIndex++;
        if (compressedLength == expectedLength)
        {
            _compressed.AsSpan(0, expectedLength).CopyTo(_decoded);
        }
        else
        {
            var input = _compressed.AsSpan(0, compressedLength);
            switch (_codec)
            {
                case WindowsImageCodec.XpressHuffman:
                    if (!WindowsImageCodecs.TryDecompressXpressHuffmanBlock(input, _decoded.AsSpan(0, expectedLength), out var huffmanWritten) || huffmanWritten != expectedLength)
                    {
                        throw new InvalidDataException("The solid XPRESS Huffman chunk is malformed.");
                    }
                    break;
                case WindowsImageCodec.Lzx:
                    if (WindowsImageCodecs.DecompressLzxBlock(input, _decoded.AsSpan(0, expectedLength)) != expectedLength)
                    {
                        throw new InvalidDataException("The solid LZX chunk is malformed.");
                    }
                    break;
                case WindowsImageCodec.Lzms:
                    _lzmsDecoder!.DecompressSolidInto(input, _decoded.AsSpan(0, expectedLength));
                    break;
                default:
                    throw new NotSupportedException("The WIM solid compression format is not supported by this reader.");
            }
        }
        if (_chunkIndex == _chunkLengths.Length)
        {
            _atEnd = true;
        }
    }

    private static void ReadFromSource(Stream source, long offset, Span<byte> destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (source)
        {
            source.Position = offset;
            source.ReadExactly(destination);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static bool IsPowerOfTwo(uint value) => (value & (value - 1)) == 0;
}

internal readonly record struct WimSolidHeader(long UncompressedSize, int ChunkSize, WindowsImageCodec Codec);