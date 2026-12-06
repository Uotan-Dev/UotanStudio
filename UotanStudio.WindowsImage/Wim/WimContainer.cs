using System.Buffers.Binary;
using System.Xml.Linq;
using DiscUtils.Wim;
using UotanStudio.Hash.Digests;

namespace UotanStudio.WindowsImage.Wim;

/// <summary>Provides bounded read access to a WIM or ESD container. <para>提供 WIM 或 ESD 容器的有界只读访问。</para></summary>
public sealed class WimContainer : IWimImage
{
    private readonly Stream _stream;
    private readonly WimFile _file;
    private readonly bool _leaveOpen;
    private bool _disposed;

    private WimContainer(Stream stream, bool isEsd, bool leaveOpen)
    {
        _stream = stream;
        _file = new WimFile(stream);
        IsEsd = isEsd;
        _leaveOpen = leaveOpen;
    }

    /// <summary>Gets a value indicating whether the container uses the ESD extension. <para>获取容器是否使用 ESD 扩展名。</para></summary>
    public bool IsEsd { get; }

    /// <summary>Gets the embedded manifest XML. <para>获取嵌入的清单 XML。</para></summary>
    public string Manifest => _file.Manifest;

    /// <summary>Reads the bounded WIM header. <para>读取有界 WIM 头。</para></summary>
    public WimHeaderInfo ReadHeader() { ThrowIfDisposed(); return WimResourceReader.ReadHeader(_stream); }

    /// <summary>Reads the offset/resource table. <para>读取偏移/资源表。</para></summary>
    public IReadOnlyList<WimResourceInfo> ReadResourceTable()
    {
        ThrowIfDisposed();
        var header = ReadHeader();
        return WimResourceReader.ReadResourceTable(_stream, header.OffsetTable);
    }

    /// <summary>Finds a resource by its 20-byte hash. <para>按 20 字节哈希查找资源。</para></summary>
    public WimResourceInfo? FindResource(ReadOnlySpan<byte> hash)
    {
        if (hash.Length != 20) { throw new ArgumentException("A WIM resource hash must contain 20 bytes.", nameof(hash)); }
        var requested = hash.ToArray();
        return ReadResourceTable().FirstOrDefault(resource => resource.Hash.AsSpan().SequenceEqual(requested));
    }

    /// <summary>Opens a resource as a bounded read stream, decoding WIM chunks when it is compressed. <para>以有界读流打开资源；资源压缩时逐块解压。</para></summary>
    /// <param name="resource">The resource entry. <para>资源条目。</para></param>
    /// <returns>A bounded stream over the uncompressed resource bytes. <para>覆盖未压缩资源字节的有界流。</para></returns>
    /// <exception cref="InvalidDataException">The chunk framing or the resource hash is invalid. <para>块 framing 或资源哈希无效。</para></exception>
    /// <exception cref="NotSupportedException">The compression form is not supported. <para>不支持该压缩形态。</para></exception>
    public Stream OpenResource(WimResourceInfo resource) => OpenResource(resource, CancellationToken.None);

    /// <summary>Opens a resource as a bounded read stream with cancellation. <para>带取消支持地以有界读流打开资源。</para></summary>
    /// <param name="resource">The resource entry. <para>资源条目。</para></param>
    /// <param name="cancellationToken">Cancels chunk decoding and subsequent reads. <para>取消块解压与后续读取。</para></param>
    /// <returns>A bounded stream over the uncompressed resource bytes. <para>覆盖未压缩资源字节的有界流。</para></returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    /// <exception cref="InvalidDataException">The chunk framing or the resource hash is invalid. <para>块 framing 或资源哈希无效。</para></exception>
    /// <exception cref="NotSupportedException">The compression form is not supported. <para>不支持该压缩形态。</para></exception>
    public Stream OpenResource(WimResourceInfo resource, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        if (resource.IsSolid) { return OpenSolidResource(resource, cancellationToken); }
        if (!resource.IsCompressed) { return OpenUncompressedResource(resource); }
        return new WimCompressedResourceStream(_stream, resource, ReadHeader(), cancellationToken, IsEsd);
    }

    /// <summary>Opens a compressed resource whose exact uncompressed size is known. <para>打开已知精确未压缩大小的压缩资源。</para></summary>
    /// <param name="resource">The compressed resource entry. <para>压缩资源条目。</para></param>
    /// <param name="uncompressedSize">The exact number of uncompressed bytes. <para>精确的未压缩字节数。</para></param>
    /// <param name="cancellationToken">Cancels chunk decoding and subsequent reads. <para>取消块解压与后续读取。</para></param>
    /// <returns>A bounded stream over the uncompressed resource bytes. <para>覆盖未压缩资源字节的有界流。</para></returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    /// <exception cref="InvalidDataException">The chunk framing, size or resource hash is invalid. <para>块 framing、大小或资源哈希无效。</para></exception>
    /// <exception cref="NotSupportedException">The compression form is not supported. <para>不支持该压缩形态。</para></exception>
    public Stream OpenResource(WimResourceInfo resource, long uncompressedSize, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        if (resource.IsSolid) { return OpenSolidResource(resource, cancellationToken); }
        if (!resource.IsCompressed) { return OpenUncompressedResource(resource); }
        return new WimCompressedResourceStream(_stream, resource, ReadHeader(), cancellationToken, IsEsd, uncompressedSize);
    }

    /// <summary>Verifies the optional whole-image integrity table. <para>校验可选的整包完整性表。</para></summary>
    /// <param name="cancellationToken">Cancels table and chunk reads. <para>取消表与块读取。</para></param>
    /// <returns>The verification status for the checked byte range. <para>被校验字节范围的校验状态。</para></returns>
    /// <exception cref="InvalidDataException">The integrity table or the covered range is malformed. <para>完整性表或覆盖范围格式错误。</para></exception>
    /// <exception cref="NotSupportedException">The integrity table is compressed or solid. <para>完整性表经过压缩或属于 solid 资源。</para></exception>
    public WimIntegrityStatus VerifyIntegrity(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        var header = ReadHeader();
        var table = header.IntegrityTable;
        if (table.Size == 0)
        {
            return WimIntegrityStatus.NotPresent;
        }
        if (table.IsCompressed || table.IsSolid)
        {
            throw new NotSupportedException("Compressed or solid WIM integrity tables are not supported by this reader.");
        }
        if (table.Size < 12 || table.Size > int.MaxValue)
        {
            throw new InvalidDataException("The WIM integrity table size is invalid.");
        }
        const long headerLength = 208;
        var checkedEnd = checked(header.OffsetTable.Offset + header.OffsetTable.Size);
        if (header.OffsetTable.Offset < headerLength || checkedEnd > _stream.Length || checkedEnd < headerLength)
        {
            throw new InvalidDataException("The WIM integrity table covers an invalid byte range.");
        }
        var tableBytes = new byte[(int)table.Size];
        lock (_stream)
        {
            _stream.Position = table.Offset;
            _stream.ReadExactly(tableBytes);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(tableBytes.AsSpan(0, 4));
        var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(tableBytes.AsSpan(4, 4));
        var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(tableBytes.AsSpan(8, 4));
        if (declaredSize != tableBytes.Length || chunkSize == 0 || chunkSize > (1u << 27) || entryCount > (uint)((tableBytes.Length - 12) / Sha1.HashSizeInBytes) || declaredSize != 12u + (entryCount * Sha1.HashSizeInBytes))
        {
            throw new InvalidDataException("The WIM integrity table header is inconsistent with its size.");
        }
        var bytesToCheck = checkedEnd - headerLength;
        var expectedEntries = (bytesToCheck + chunkSize - 1) / chunkSize;
        if (entryCount != expectedEntries)
        {
            throw new InvalidDataException("The WIM integrity table entry count does not match the covered range.");
        }
        var scratch = new byte[(int)Math.Min(chunkSize, 1u << 20)];
        for (var index = 0u; index < entryCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = headerLength + ((long)index * chunkSize);
            var length = (int)Math.Min(chunkSize, checkedEnd - offset);
            using var hasher = Sha1.CreateAccumulator();
            lock (_stream)
            {
                _stream.Position = offset;
                var remaining = length;
                while (remaining > 0)
                {
                    var take = Math.Min(remaining, scratch.Length);
                    _stream.ReadExactly(scratch.AsSpan(0, take));
                    hasher.Append(scratch.AsSpan(0, take));
                    remaining -= take;
                }
            }
            var actual = hasher.GetHashAndReset();
            if (!actual.AsSpan().SequenceEqual(tableBytes.AsSpan(12 + (int)index * Sha1.HashSizeInBytes, Sha1.HashSizeInBytes)))
            {
                return WimIntegrityStatus.Invalid;
            }
        }
        return WimIntegrityStatus.Valid;
    }

    /// <summary>Opens one uncompressed resource as a bounded read stream. <para>以有界读流打开一个未压缩资源。</para></summary>
    /// <param name="resource">The resource entry. <para>资源条目。</para></param>
    /// <returns>A bounded stream over the resource bytes. <para>覆盖资源字节的有界流。</para></returns>
    public Stream OpenUncompressedResource(WimResourceInfo resource)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(resource);
        if (resource.IsCompressed) { throw new NotSupportedException("Compressed WIM resources require a codec-specific resource reader."); }
        if (resource.Offset < 0 || resource.Size < 0 || resource.Offset > _stream.Length || resource.Size > _stream.Length - resource.Offset) { throw new InvalidDataException("The WIM resource is outside the input bounds."); }
        return new WimBoundedStream(_stream, resource.Offset, resource.Size);
    }

    /// <summary>Gets the zero-based boot image index, or -1 when none is declared. <para>获取从零开始的启动映像索引；未声明时为 -1。</para></summary>
    public int BootImage => _file.BootImage;

    /// <summary>Opens a WIM or ESD stream. <para>打开 WIM 或 ESD 流。</para></summary>
    /// <param name="stream">A seekable WIM stream. <para>可寻址的 WIM 流。</para></param>
    /// <param name="isEsd">A value indicating whether the source is an ESD container. <para>指示源是否为 ESD 容器。</para></param>
    /// <param name="leaveOpen">A value indicating whether the caller retains ownership of the stream. <para>指示是否由调用方继续拥有流。</para></param>
    /// <returns>A managed WIM container. <para>托管 WIM 容器。</para></returns>
    public static WimContainer Open(Stream stream, bool isEsd = false, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { throw new ArgumentException("The WIM stream must be readable and seekable.", nameof(stream)); }
        return new WimContainer(stream, isEsd, leaveOpen);
    }

    /// <summary>Opens a WIM or ESD file. <para>打开 WIM 或 ESD 文件。</para></summary>
    /// <param name="path">The image path. <para>映像路径。</para></param>
    /// <returns>A managed WIM container. <para>托管 WIM 容器。</para></returns>
    public static WimContainer Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Open(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read), string.Equals(Path.GetExtension(path), ".esd", StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<WimImageInfo> EnumerateImagesAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var manifest = ParseManifest(Manifest);
        for (var i = 0; i < _file.ImageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = manifest.Root?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "IMAGE", StringComparison.OrdinalIgnoreCase) && (string?)e.Attribute("INDEX") == (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            var windows = image?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "WINDOWS", StringComparison.OrdinalIgnoreCase));
            var languages = windows?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "LANGUAGES", StringComparison.OrdinalIgnoreCase));
            var version = windows?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "VERSION", StringComparison.OrdinalIgnoreCase));
            var name = Value(image, "NAME");
            var sizeText = Value(image, "TOTALBYTES");
            var description = Value(image, "DESCRIPTION");
            var displayName = Value(image, "DISPLAYNAME");
            var displayDescription = Value(image, "DISPLAYDESCRIPTION");
            var edition = Value(windows, "EDITIONID");
            var architecture = Value(windows, "ARCH");
            var buildText = Value(version, "BUILD");
            var language = Value(languages, "DEFAULT");
            yield return new WimImageInfo
            {
                Index = i + 1,
                Name = name,
                Description = description,
                DisplayName = displayName,
                DisplayDescription = displayDescription,
                EditionId = edition,
                Architecture = architecture,
                Build = int.TryParse(buildText, System.Globalization.CultureInfo.InvariantCulture, out var build) ? build : null,
                Language = language,
                Size = long.TryParse(sizeText, System.Globalization.CultureInfo.InvariantCulture, out var size) ? size : null,
            };
            await Task.Yield();
        }
    }

    /// <summary>Opens one file inside a one-based image index. <para>打开一个从一开始的映像索引中的文件。</para></summary>
    /// <param name="oneBasedIndex">The one-based image index. <para>从一开始的映像索引。</para></param>
    /// <param name="path">The image-relative file path. <para>映像相对文件路径。</para></param>
    /// <returns>A readable file stream. <para>可读文件流。</para></returns>
    public Stream OpenImageFile(int oneBasedIndex, string path)
    {
        var image = OpenImage(oneBasedIndex);
        try
        {
            var stream = image.OpenRead(path);
            return new OwnedImageStream(stream, image);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    /// <summary>Opens one image index as a read-only filesystem. <para>以只读文件系统打开一个映像索引。</para></summary>
    /// <param name="oneBasedIndex">The one-based image index. <para>从一开始的映像索引。</para></param>
    /// <returns>A WIM image filesystem. <para>WIM 映像文件系统。</para></returns>
    public IWimFileSystem OpenImage(int oneBasedIndex)
    {
        ThrowIfDisposed();
        if (oneBasedIndex < 1 || oneBasedIndex > _file.ImageCount) { throw new ArgumentOutOfRangeException(nameof(oneBasedIndex)); }
        return new WimFileSystemAdapter(_file.GetImage(oneBasedIndex - 1));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (!_leaveOpen) { _stream.Dispose(); }
        }
        return ValueTask.CompletedTask;
    }

    private sealed class WimBoundedStream(Stream source, long offset, long length) : Stream
    {
        private long _position;
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => length; public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }
        public override int Read(Span<byte> buffer)
        {
            var remaining = length - _position;
            if (remaining <= 0) { return 0; }
            var take = (int)Math.Min(buffer.Length, remaining);
            lock (source) { source.Position = offset + _position; var read = source.Read(buffer[..take]); _position += read; return read; }
        }
        public override int Read(byte[] buffer, int offsetBuffer, int count) => Read(buffer.AsSpan(offsetBuffer, count));
        public override long Seek(long value, SeekOrigin origin) => _position = origin switch { SeekOrigin.Begin => value, SeekOrigin.Current => _position + value, SeekOrigin.End => length + value, _ => throw new ArgumentOutOfRangeException(nameof(origin)) } is var next && next >= 0 && next <= length ? next : throw new IOException("The WIM resource seek is outside its bounds.");
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offsetBuffer, int count) => throw new NotSupportedException();
    }

    private static XDocument ParseManifest(string manifest)
    {
        const int maximumCharacters = 4 * 1024 * 1024;
        if (manifest.Length > maximumCharacters) { throw new InvalidDataException("The WIM manifest exceeds the configured XML size limit."); }
        using var text = new StringReader(manifest);
        using var reader = System.Xml.XmlReader.Create(text, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maximumCharacters,
            MaxCharactersFromEntities = 1024,
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private Stream OpenSolidResource(WimResourceInfo resource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (resource.Offset < 0 || resource.Size <= 0 || resource.Offset > long.MaxValue - resource.Size)
        {
            throw new InvalidDataException("The solid WIM blob range is invalid.");
        }
        var entries = ReadResourceTable();
        var index = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            if (SameSolidEntry(entries[i], resource))
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            throw new InvalidDataException("The solid WIM resource is not present in the resource table.");
        }
        var runStart = index;
        while (runStart > 0 && entries[runStart - 1].IsSolid)
        {
            runStart--;
        }
        var logicalBase = 0L;
        for (var i = runStart; i <= index; i++)
        {
            var entry = entries[i];
            if (!entry.IsSolid)
            {
                break;
            }
            if (entry.Size != WimSolidResourceStream.SolidResourceMagic)
            {
                continue;
            }
            var header = WimSolidResourceStream.ReadHeader(_stream, entry, cancellationToken);
            if (resource.Offset >= logicalBase && resource.Offset - logicalBase <= header.UncompressedSize && resource.Size <= header.UncompressedSize - (resource.Offset - logicalBase))
            {
                return new WimSolidResourceStream(_stream, entry, resource.Offset - logicalBase, resource.Size, resource.Hash, cancellationToken);
            }
            logicalBase += header.UncompressedSize;
        }
        throw new InvalidDataException("The solid WIM blob is not contained in any resource in its solid run.");
    }

    private static bool SameSolidEntry(WimResourceInfo left, WimResourceInfo right) =>
        left.Flags == right.Flags
        && left.Offset == right.Offset
        && left.Size == right.Size
        && left.StoredSize == right.StoredSize
        && left.PartNumber == right.PartNumber
        && left.ReferenceCount == right.ReferenceCount
        && left.Hash.AsSpan().SequenceEqual(right.Hash);

    private static string? Value(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class OwnedImageStream(Stream stream, IDisposable owner) : Stream
    {
        public override bool CanRead => stream.CanRead; public override bool CanSeek => stream.CanSeek; public override bool CanWrite => false; public override long Length => stream.Length; public override long Position { get => stream.Position; set => stream.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => stream.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => stream.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => stream.Seek(offset, origin);
        public override void Flush() => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { stream.Dispose(); owner.Dispose(); } base.Dispose(disposing); }
    }

    private sealed class WimFileSystemAdapter(WimFileSystem fileSystem) : IWimFileSystem
    {
        public IEnumerable<string> GetEntries(string path, bool recursive) => fileSystem.GetFileSystemEntries(Normalize(path), "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Select(static x => x.Replace('\\', '/'));
        public bool DirectoryExists(string path) => fileSystem.DirectoryExists(Normalize(path));
        public long GetFileLength(string path) => fileSystem.GetFileLength(Normalize(path));
        public Stream OpenRead(string path) => fileSystem.OpenFile(Normalize(path), FileMode.Open, FileAccess.Read);
        public void Dispose() => fileSystem.Dispose();
        private static string Normalize(string path) => string.IsNullOrWhiteSpace(path) ? "\\" : path.Replace('\\', '/');
    }
}

/// <summary>Defines read-only access to one WIM image filesystem. <para>定义一个 WIM 映像文件系统的只读访问。</para></summary>
public interface IWimFileSystem : IDisposable
{
    /// <summary>Enumerates filesystem entries. <para>枚举文件系统条目。</para></summary>
    IEnumerable<string> GetEntries(string path = "\\", bool recursive = false);
    /// <summary>Gets whether a directory exists. <para>获取目录是否存在。</para></summary>
    bool DirectoryExists(string path);
    /// <summary>Gets a file length. <para>获取文件长度。</para></summary>
    long GetFileLength(string path);
    /// <summary>Opens a file for reading. <para>打开文件进行读取。</para></summary>
    Stream OpenRead(string path);
}

/// <summary>Reports the result of a WIM integrity table verification. <para>报告 WIM 完整性表的校验结果。</para></summary>
public enum WimIntegrityStatus
{
    /// <summary>The WIM has no integrity table. <para>WIM 不含完整性表。</para></summary>
    NotPresent,
    /// <summary>Every checked SHA-1 digest matched. <para>所有被校验的 SHA-1 摘要均匹配。</para></summary>
    Valid,
    /// <summary>At least one checked SHA-1 digest did not match. <para>至少一个被校验的 SHA-1 摘要不匹配。</para></summary>
    Invalid,
}