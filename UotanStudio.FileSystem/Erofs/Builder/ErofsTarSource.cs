using System.Globalization;
using System.Text;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Erofs.Builder;

/// <summary>
/// Reads one uncompressed tar archive from a stream and materializes it as a host tree plus the source manifest
/// that describes every entry. The reader supports POSIX ustar headers, PAX extended headers, the long-name and
/// long-link extension headers, regular files, directories, symbolic links, hard links, character and block devices,
/// FIFOs and the <c>.wh.</c> whiteout naming when requested. Entries are bounded in count, path length and metadata
/// size; every regular-file payload is streamed into the tree without being held in memory.
/// <para>从流读取一个未压缩 tar 归档，并把它展开为宿主目录树以及描述每个条目的源清单。读取器支持 POSIX ustar 头部、
/// PAX 扩展头、长名称与长链接扩展头、常规文件、目录、符号链接、硬链接、字符与块设备、FIFO，以及在请求时解释
/// <c>.wh.</c> whiteout 命名。条目数量、路径长度与元数据大小都有上限；每个常规文件负载流式写入目录树，不在内存中
/// 整体持有。</para>
/// </summary>
internal static class ErofsTarSource
{
    private const int BlockSize = 512;
    private const int MaxEntries = 1_000_000;
    private const int MaxPathCharacters = 4096;
    private const int MaxMetadataBytes = 16 * 1024 * 1024;
    private const long MaxDecodedArchiveBytes = 1L << 40;
    private const string WhiteoutPrefix = ".wh.";
    private const string OpaqueName = ".wh..wh..opq";

    /// <summary>Materializes one tar stream into <paramref name="rootDirectory"/> and returns the manifest entries
    /// keyed by image-relative path, including the root entry.</summary>
    /// <para>把一个 tar 流展开到 <paramref name="rootDirectory"/>，并返回按镜像内相对路径索引的清单条目（含根条目）。</para>
    internal static Dictionary<string, FileSystemSourceEntry> Extract(Stream tar, string rootDirectory, bool hardDereference,
        bool aufsWhiteouts, CancellationToken cancellationToken, out string? volumeName)
    {
        ArgumentNullException.ThrowIfNull(tar);
        ArgumentException.ThrowIfNullOrEmpty(rootDirectory);
        Directory.CreateDirectory(rootDirectory);
        var state = new TarExtractionState(rootDirectory, hardDereference, aufsWhiteouts, cancellationToken);
        state.Parse(tar);
        volumeName = state.VolumeName;
        return state.Entries;
    }

    /// <summary>Wraps a tar stream with transparent decoding of the compressed containers accepted for a tar source:
    /// gzip, Zstandard, XZ, bzip2 and LZ4 frame. The returned lease owns only its decoding wrappers and leaves the
    /// caller stream open; decoded bytes are bounded so a compressed archive cannot expand without limit.
    /// <para>为 tar 流包装受支持压缩容器的透明解码：gzip、Zstandard、XZ、bzip2 与 LZ4 帧。返回的租约只拥有其解码包装层，
    /// 保持调用方流打开；解码字节有上限，压缩归档无法无限展开。</para></summary>
    /// <param name="input">Readable stream; it does not need to be seekable. <para>可读流；不需要可寻址。</para></param>
    /// <returns>The lease exposing <see cref="TarInputLease.Tar"/>. <para>通过 <see cref="TarInputLease.Tar"/> 暴露解码流的租约。</para></returns>
    internal static TarInputLease Open(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var prefix = new byte[6];
        var count = 0;
        while (count < prefix.Length)
        {
            var read = input.Read(prefix, count, prefix.Length - count);
            if (read <= 0)
            {
                break;
            }

            count += read;
        }

        var format = DetectCompression(prefix.AsSpan(0, count));
        var prefixed = new PrefixStream(prefix, count, input);
        if (format == CompressionFormat.None)
        {
            return new TarInputLease(prefixed);
        }

        var decoded = CompressionService.CreateDecompressionStream(prefixed, format);
        return new TarInputLease(decoded, prefixed);
    }

    private static CompressionFormat DetectCompression(ReadOnlySpan<byte> prefix)
    {
        if (prefix.Length >= 2 && prefix[0] == 0x1F && prefix[1] == 0x8B)
        {
            return CompressionFormat.Gzip;
        }

        if (prefix.Length >= 4 && prefix[0] == 0x28 && prefix[1] == 0xB5 && prefix[2] == 0x2F && prefix[3] == 0xFD)
        {
            return CompressionFormat.Zstd;
        }

        if (prefix.Length >= 6 && prefix[0] == 0xFD && prefix[1] == 0x37 && prefix[2] == 0x7A && prefix[3] == 0x58
            && prefix[4] == 0x5A && prefix[5] == 0x00)
        {
            return CompressionFormat.Xz;
        }

        if (prefix.Length >= 3 && prefix[0] == (byte)'B' && prefix[1] == (byte)'Z' && prefix[2] == (byte)'h')
        {
            return CompressionFormat.Bzip2;
        }

        if (prefix.Length >= 4 && prefix[0] == 0x04 && prefix[1] == 0x22 && prefix[2] == 0x4D && prefix[3] == 0x18)
        {
            return CompressionFormat.Lz4;
        }

        return CompressionFormat.None;
    }

    private sealed class TarExtractionState
    {
        private readonly string _root;
        private readonly bool _hardDereference;
        private readonly bool _aufsWhiteouts;
        private readonly CancellationToken _token;
        private readonly Dictionary<string, FileSystemSourceEntry> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _hardlinkGroups = new(StringComparer.Ordinal);
        private int _nextGroup = 1;
        private int _entryCount;
        private PaxHeader _global = new();
        private PaxHeader? _next;
        private string? _longName;
        private string? _longLink;

        internal TarExtractionState(string root, bool hardDereference, bool aufsWhiteouts, CancellationToken token)
        {
            _root = root;
            _hardDereference = hardDereference;
            _aufsWhiteouts = aufsWhiteouts;
            _token = token;
            _entries[string.Empty] = DefaultDirectory(string.Empty);
        }

        internal Dictionary<string, FileSystemSourceEntry> Entries => _entries;

        internal string? VolumeName { get; private set; }

        internal void Parse(Stream tar)
        {
            var block = new byte[BlockSize];
            while (true)
            {
                _token.ThrowIfCancellationRequested();
                var read = ReadBlock(tar, block);
                if (read == 0)
                {
                    break;
                }

                if (IsAllZero(block))
                {
                    break;
                }

                ParseHeader(block, out var rawName, out var rawLink, out var mode, out var uid, out var gid,
                    out var size, out var mtime, out var mtimeNanoseconds, out var typeFlag, out var deviceMajor,
                    out var deviceMinor, out var prefix);
                ValidateChecksum(block);
                var name = rawName;
                var link = rawLink;
                if (typeFlag == 'L' || typeFlag == 'K')
                {
                    var metadata = ReadMetadata(tar, size);
                    var text = Encoding.UTF8.GetString(metadata).TrimEnd('\0');
                    if (typeFlag == 'L')
                    {
                        _longName = text;
                    }
                    else
                    {
                        _longLink = text;
                    }

                    SkipPadding(tar, size);
                    continue;
                }

                if (typeFlag == 'x' || typeFlag == 'g')
                {
                    var metadata = ReadMetadata(tar, size);
                    var parsed = ParsePax(metadata);
                    if (typeFlag == 'g')
                    {
                        _global = parsed;
                    }
                    else
                    {
                        _next = parsed;
                    }

                    SkipPadding(tar, size);
                    continue;
                }

                if (typeFlag == 'V')
                {
                    if (size != 0)
                    {
                        SkipBytes(tar, size);
                    }

                    VolumeName = name;
                    continue;
                }

                var header = _global;
                if (_next is not null)
                {
                    header = _global.Merge(_next);
                    _next = null;
                }

                if (_longName is not null)
                {
                    name = _longName;
                    _longName = null;
                }

                if (_longLink is not null)
                {
                    link = _longLink;
                    _longLink = null;
                }

                header.Apply(ref name, ref link, ref uid, ref gid, ref size, ref mtime, ref mtimeNanoseconds);
                name = prefix.Length > 0 && !name.StartsWith('/') ? $"{prefix}/{name}" : name;
                if (++_entryCount > MaxEntries)
                {
                    throw new InvalidDataException("The tar archive exceeds the supported entry count.");
                }

                if (typeFlag == '0' && name.EndsWith('/'))
                {
                    typeFlag = '5';
                }

                var normalized = NormalizeTarPath(name);
                if (normalized.Length == 0 && typeFlag is not ('5' or '0' or '\0'))
                {
                    throw new InvalidDataException($"Tar entry '{name}' names no path.");
                }

                if (_aufsWhiteouts && typeFlag is '0' or '\0' or '5' or '1' or '2' or '3' or '4' or '6')
                {
                    if (HandleWhiteoutName(normalized, header, mode, uid, gid, mtime, mtimeNanoseconds, typeFlag))
                    {
                        SkipEntryData(tar, typeFlag, size);
                        continue;
                    }
                }

                ApplyEntry(tar, normalized, typeFlag, mode, uid, gid, mtime, mtimeNanoseconds, size, link, deviceMajor,
                    deviceMinor, header);
                SkipEntryData(tar, typeFlag, size);
            }
        }

        private bool HandleWhiteoutName(string path, PaxHeader header, uint mode, uint uid, uint gid, long mtime,
            uint mtimeNanoseconds, char typeFlag)
        {
            if (path.Length == 0)
            {
                return false;
            }

            var separator = path.LastIndexOf('/');
            var parent = separator < 0 ? string.Empty : path[..separator];
            var name = separator < 0 ? path : path[(separator + 1)..];
            if (string.Equals(name, OpaqueName, StringComparison.Ordinal))
            {
                EnsureDirectory(parent, header);
                AddDirectoryXattr(parent, "trusted.overlay.opaque", "y"u8.ToArray());
                return true;
            }

            if (!name.StartsWith(WhiteoutPrefix, StringComparison.Ordinal) || name.Length <= WhiteoutPrefix.Length)
            {
                return false;
            }

            var targetName = name[WhiteoutPrefix.Length..];
            if (targetName is "." or "..")
            {
                return true;
            }

            var target = parent.Length == 0 ? targetName : $"{parent}/{targetName}";
            EnsureDirectory(parent, header);
            RemoveSubtree(target);
            DeleteHostPath(target);
            var whiteout = new FileSystemSourceEntry
            {
                Path = target,
                Kind = FileSystemSourceEntryKind.CharacterDevice,
                Mode = (ushort)((mode & 0xFFF) | 0x2000),
                Uid = uid,
                Gid = gid,
                MtimeSeconds = mtime,
                MtimeNanoseconds = mtimeNanoseconds,
                Rdev = 0,
                Xattrs = header.Xattrs.Count == 0 ? null : new Dictionary<string, byte[]>(header.Xattrs, StringComparer.Ordinal),
            };
            _entries[target] = whiteout;
            return true;
        }

        private void ApplyEntry(Stream tar, string path, char typeFlag, uint mode, uint uid, uint gid, long mtime,
            uint mtimeNanoseconds, long size, string link, uint deviceMajor, uint deviceMinor, PaxHeader header)
        {
            if (path.Length == 0)
            {
                if (typeFlag is not ('5' or '0' or '\0'))
                {
                    throw new InvalidDataException("A tar entry naming the root must be a directory.");
                }

                _entries[string.Empty] = DirectoryEntry(string.Empty, mode, uid, gid, mtime, mtimeNanoseconds, header);
                return;
            }

            var separator = path.LastIndexOf('/');
            var parent = separator < 0 ? string.Empty : path[..separator];
            EnsureDirectory(parent, header);
            var kind = KindOf(typeFlag);
            switch (kind)
            {
                case FileSystemSourceEntryKind.Directory:
                    if (File.Exists(HostPath(path)))
                    {
                        File.Delete(HostPath(path));
                    }

                    RemoveDescendants(path);
                    _entries[path] = DirectoryEntry(path, mode, uid, gid, mtime, mtimeNanoseconds, header);
                    break;
                case FileSystemSourceEntryKind.RegularFile:
                    RemoveSubtree(path);
                    DeleteHostPath(path);
                    Directory.CreateDirectory(Path.GetDirectoryName(HostPath(path))!);
                    WriteRegularFile(tar, path, size);
                    _entries[path] = Entry(path, kind, mode, uid, gid, mtime, mtimeNanoseconds, header: header);
                    break;
                case FileSystemSourceEntryKind.Symlink:
                    RemoveSubtree(path);
                    DeleteHostPath(path);
                    _entries[path] = Entry(path, kind, mode, uid, gid, mtime, mtimeNanoseconds, symlinkTarget: link,
                        header: header);
                    break;
                case FileSystemSourceEntryKind.CharacterDevice:
                case FileSystemSourceEntryKind.BlockDevice:
                    RemoveSubtree(path);
                    DeleteHostPath(path);
                    var rdev = (deviceMajor == 0 && deviceMinor == 0)
                        ? 0u
                        : EncodeDevice((uint)deviceMajor, (uint)deviceMinor);
                    _entries[path] = Entry(path, kind, mode, uid, gid, mtime, mtimeNanoseconds, rdev: rdev, header: header);
                    break;
                case FileSystemSourceEntryKind.Fifo:
                case FileSystemSourceEntryKind.Socket:
                    RemoveSubtree(path);
                    DeleteHostPath(path);
                    _entries[path] = Entry(path, kind, mode, uid, gid, mtime, mtimeNanoseconds, header: header);
                    break;
                default:
                    throw new InvalidDataException($"Tar entry '{path}' has an unsupported kind.");
            }

            if (typeFlag == '1')
            {
                ApplyHardlink(path, link, mode, uid, gid, mtime, mtimeNanoseconds, header);
            }
        }

        private void ApplyHardlink(string path, string link, uint mode, uint uid, uint gid, long mtime,
            uint mtimeNanoseconds, PaxHeader header)
        {
            var target = NormalizeTarPath(link);
            if (target.Length == 0 || !_entries.TryGetValue(target, out var targetEntry)
                || targetEntry.Kind != FileSystemSourceEntryKind.RegularFile)
            {
                throw new InvalidDataException($"Tar hard link '{path}' names '{link}', which is not an earlier regular file.");
            }

            RemoveSubtree(path);
            DeleteHostPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(HostPath(path))!);
            try
            {
                File.Copy(HostPath(target), HostPath(path), overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"Tar hard link '{path}' could not copy '{target}'.", exception);
            }

            if (_hardDereference)
            {
                _entries[path] = Entry(path, FileSystemSourceEntryKind.RegularFile, mode, uid, gid, mtime,
                    mtimeNanoseconds, header: header);
                return;
            }

            if (!_hardlinkGroups.TryGetValue(target, out var group))
            {
                group = _nextGroup++;
                _hardlinkGroups[target] = group;
                _entries[target] = targetEntry with { HardlinkGroup = group };
            }

            _hardlinkGroups[path] = group;
            _entries[path] = targetEntry with { Path = path, HardlinkGroup = group };
        }

        private void EnsureDirectory(string path, PaxHeader header)
        {
            if (path.Length == 0)
            {
                return;
            }

            var separator = path.LastIndexOf('/');
            var parent = separator < 0 ? string.Empty : path[..separator];
            EnsureDirectory(parent, header);
            if (!_entries.ContainsKey(path))
            {
                _entries[path] = DefaultDirectory(path);
            }
        }

        private void AddDirectoryXattr(string path, string name, byte[] value)
        {
            if (!_entries.TryGetValue(path, out var entry))
            {
                return;
            }

            var xattrs = entry.Xattrs is null
                ? new Dictionary<string, byte[]>(StringComparer.Ordinal)
                : new Dictionary<string, byte[]>(entry.Xattrs, StringComparer.Ordinal);
            xattrs[name] = value;
            _entries[path] = entry with { Xattrs = xattrs };
        }

        private void RemoveSubtree(string path)
        {
            RemoveDescendants(path);
            _entries.Remove(path);
            _hardlinkGroups.Remove(path);
        }

        private void RemoveDescendants(string path)
        {
            var prefix = path + "/";
            var removed = _entries.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            foreach (var key in removed)
            {
                _entries.Remove(key);
                _hardlinkGroups.Remove(key);
            }
        }

        private void DeleteHostPath(string path)
        {
            var host = HostPath(path);
            try
            {
                if (Directory.Exists(host))
                {
                    Directory.Delete(host, recursive: true);
                }
                else if (File.Exists(host))
                {
                    File.Delete(host);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"Tar entry '{path}' could not replace its host placeholder.", exception);
            }
        }

        private string HostPath(string path)
            => Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));

        private void WriteRegularFile(Stream tar, string path, long size)
        {
            if (size < 0)
            {
                throw new InvalidDataException($"Tar entry '{path}' carries a negative size.");
            }

            var host = HostPath(path);
            using var output = new FileStream(host, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            CopyBytes(tar, output, size);
        }

        private void SkipEntryData(Stream tar, char typeFlag, long size)
        {
            if (typeFlag is '0' or '\0' or '7' || typeFlag == '1')
            {
                if (typeFlag == '1')
                {
                    if (size != 0)
                    {
                        SkipBytes(tar, size);
                    }

                    return;
                }

                SkipPadding(tar, size);
                return;
            }

            if (size != 0)
            {
                SkipBytes(tar, size);
            }
        }

        private void CopyBytes(Stream input, Stream output, long count)
        {
            var buffer = new byte[1 << 20];
            var remaining = count;
            while (remaining > 0)
            {
                _token.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min((long)buffer.Length, remaining);
                var read = input.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    throw new InvalidDataException("The tar archive ended inside a file payload.");
                }

                output.Write(buffer, 0, read);
                remaining -= read;
            }
        }

        private void SkipPadding(Stream tar, long size)
        {
            var padding = (int)((BlockSize - (size % BlockSize)) % BlockSize);
            if (padding != 0)
            {
                SkipExact(tar, padding);
            }
        }

        private void SkipBytes(Stream tar, long size)
        {
            SkipExact(tar, checked(size + ((BlockSize - (size % BlockSize)) % BlockSize)));
        }

        private void SkipExact(Stream tar, long count)
        {
            var buffer = new byte[1 << 16];
            var remaining = count;
            while (remaining > 0)
            {
                _token.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min((long)buffer.Length, remaining);
                var read = tar.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    throw new InvalidDataException("The tar archive ended inside an entry payload.");
                }

                remaining -= read;
            }
        }

        private static int ReadBlock(Stream tar, byte[] block)
        {
            var total = 0;
            while (total < block.Length)
            {
                var read = tar.Read(block, total, block.Length - total);
                if (read == 0)
                {
                    if (total == 0)
                    {
                        return 0;
                    }

                    throw new InvalidDataException("The tar archive ended inside a header block.");
                }

                total += read;
            }

            return total;
        }

        private static byte[] ReadMetadata(Stream tar, long size)
        {
            if (size < 0 || size > MaxMetadataBytes)
            {
                throw new InvalidDataException("The tar extended header exceeds the supported metadata size.");
            }

            var data = new byte[(int)size];
            var total = 0;
            while (total < data.Length)
            {
                var read = tar.Read(data, total, data.Length - total);
                if (read <= 0)
                {
                    throw new InvalidDataException("The tar archive ended inside an extended header.");
                }

                total += read;
            }

            return data;
        }
    }

    private sealed class PaxHeader
    {
        internal Dictionary<string, byte[]> Xattrs { get; } = new(StringComparer.Ordinal);
        internal string? Path { get; set; }
        internal string? LinkPath { get; set; }
        internal long? Size { get; set; }
        internal long? Uid { get; set; }
        internal long? Gid { get; set; }
        internal long? Mtime { get; set; }
        internal uint? MtimeNanoseconds { get; set; }

        internal PaxHeader Merge(PaxHeader overrides)
        {
            var merged = new PaxHeader
            {
                Path = overrides.Path ?? Path,
                LinkPath = overrides.LinkPath ?? LinkPath,
                Size = overrides.Size ?? Size,
                Uid = overrides.Uid ?? Uid,
                Gid = overrides.Gid ?? Gid,
                Mtime = overrides.Mtime ?? Mtime,
                MtimeNanoseconds = overrides.MtimeNanoseconds ?? MtimeNanoseconds,
            };
            foreach (var pair in Xattrs)
            {
                merged.Xattrs[pair.Key] = pair.Value;
            }

            foreach (var pair in overrides.Xattrs)
            {
                merged.Xattrs[pair.Key] = pair.Value;
            }

            return merged;
        }

        internal void Apply(ref string name, ref string link, ref uint uid, ref uint gid, ref long size, ref long mtime,
            ref uint mtimeNanoseconds)
        {
            if (Path is { Length: > 0 } path)
            {
                name = path;
            }

            if (LinkPath is { Length: > 0 } linkPath)
            {
                link = linkPath;
            }

            if (Size is { } parsedSize)
            {
                if (parsedSize < 0)
                {
                    throw new InvalidDataException("The tar archive carries a negative extended size.");
                }

                size = parsedSize;
            }

            if (Uid is { } parsedUid)
            {
                uid = CheckedIdentifier(parsedUid, "user");
            }

            if (Gid is { } parsedGid)
            {
                gid = CheckedIdentifier(parsedGid, "group");
            }

            if (Mtime is { } parsedMtime)
            {
                mtime = parsedMtime;
                mtimeNanoseconds = MtimeNanoseconds ?? 0;
            }
            else if (MtimeNanoseconds is { } nanoseconds)
            {
                mtimeNanoseconds = nanoseconds;
            }
        }
    }

    private static PaxHeader ParsePax(byte[] data)
    {
        var header = new PaxHeader();
        var index = 0;
        while (index < data.Length)
        {
            var space = Array.IndexOf(data, (byte)' ', index);
            if (space <= index)
            {
                throw new InvalidDataException("The tar PAX header has an invalid record length.");
            }

            if (!int.TryParse(Encoding.ASCII.GetString(data, index, space - index), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var length) || length <= 0 || index + length > data.Length)
            {
                throw new InvalidDataException("The tar PAX header record length is invalid.");
            }

            var end = index + length;
            if (data[end - 1] != (byte)'\n')
            {
                throw new InvalidDataException("The tar PAX header record is not newline-terminated.");
            }

            var equals = Array.IndexOf(data, (byte)'=', space + 1, end - space - 2);
            if (equals <= space)
            {
                throw new InvalidDataException("The tar PAX header record carries no key.");
            }

            var key = Encoding.UTF8.GetString(data, space + 1, equals - space - 1);
            var valueStart = equals + 1;
            var valueLength = end - 1 - valueStart;
            var value = data.AsSpan(valueStart, valueLength);
            if (key == "path")
            {
                if (valueLength > 0)
                {
                    header.Path = Encoding.UTF8.GetString(value);
                }
            }
            else if (key == "linkpath")
            {
                if (valueLength > 0)
                {
                    header.LinkPath = Encoding.UTF8.GetString(value);
                }
            }
            else if (key == "size")
            {
                header.Size = ParsePaxInteger(value, "size");
            }
            else if (key == "uid")
            {
                header.Uid = ParsePaxInteger(value, "uid");
            }
            else if (key == "gid")
            {
                header.Gid = ParsePaxInteger(value, "gid");
            }
            else if (key == "mtime")
            {
                ParsePaxMtime(value, header);
            }
            else if (key.StartsWith("SCHILY.xattr.", StringComparison.Ordinal))
            {
                header.Xattrs[key["SCHILY.xattr.".Length..]] = value.ToArray();
            }
            else if (key.StartsWith("LIBARCHIVE.xattr.", StringComparison.Ordinal))
            {
                var attributeName = Uri.UnescapeDataString(key["LIBARCHIVE.xattr.".Length..]);
                try
                {
                    header.Xattrs[attributeName] = Convert.FromBase64String(Encoding.ASCII.GetString(value));
                }
                catch (FormatException exception)
                {
                    throw new InvalidDataException("The tar PAX extended attribute value is not valid base64.", exception);
                }
            }

            index = end;
        }

        return header;
    }

    private static long ParsePaxInteger(ReadOnlySpan<byte> value, string name)
    {
        if (!long.TryParse(Encoding.ASCII.GetString(value), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out var parsed) || parsed < 0)
        {
            throw new InvalidDataException($"The tar PAX header carries an invalid {name}.");
        }

        return parsed;
    }

    private static void ParsePaxMtime(ReadOnlySpan<byte> value, PaxHeader header)
    {
        var text = Encoding.ASCII.GetString(value);
        var dot = text.IndexOf('.');
        var secondsText = dot < 0 ? text : text[..dot];
        if (!long.TryParse(secondsText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds))
        {
            throw new InvalidDataException("The tar PAX header carries an invalid modification time.");
        }

        var nanoseconds = 0u;
        if (dot >= 0)
        {
            var fraction = text[(dot + 1)..];
            if (fraction.Length == 0 || fraction.Length > 9 || !fraction.All(char.IsAsciiDigit))
            {
                throw new InvalidDataException("The tar PAX header carries an invalid modification time fraction.");
            }

            var digits = fraction.Length;
            nanoseconds = uint.Parse(fraction, CultureInfo.InvariantCulture);
            while (digits < 9)
            {
                nanoseconds *= 10;
                digits++;
            }

            if (seconds < 0 && nanoseconds != 0)
            {
                seconds--;
                nanoseconds = 1_000_000_000 - nanoseconds;
            }
        }

        header.Mtime = seconds;
        header.MtimeNanoseconds = nanoseconds;
    }

    private static void ParseHeader(byte[] block, out string name, out string link, out uint mode, out uint uid,
        out uint gid, out long size, out long mtime, out uint mtimeNanoseconds, out char typeFlag,
        out uint deviceMajor, out uint deviceMinor, out string prefix)
    {
        name = ReadText(block, 0, 100);
        mode = (uint)(ParseNumber(block.AsSpan(100, 8)) & 0xFFF);
        uid = CheckedIdentifier(ParseNumber(block.AsSpan(108, 8)), "user");
        gid = CheckedIdentifier(ParseNumber(block.AsSpan(116, 8)), "group");
        size = ParseNumber(block.AsSpan(124, 12));
        if (size < 0)
        {
            throw new InvalidDataException("The tar header carries a negative size.");
        }

        mtime = ParseNumber(block.AsSpan(136, 12));
        mtimeNanoseconds = 0;
        typeFlag = (char)block[156];
        if (typeFlag == '\0')
        {
            typeFlag = '0';
        }

        link = ReadText(block, 157, 100);
        prefix = ReadText(block, 345, 155);
        var major = ParseNumber(block.AsSpan(329, 8));
        var minor = ParseNumber(block.AsSpan(337, 8));
        if (major < 0 || minor < 0 || major > uint.MaxValue || minor > uint.MaxValue)
        {
            throw new InvalidDataException("The tar header carries an invalid device number.");
        }

        deviceMajor = (uint)major;
        deviceMinor = (uint)minor;
    }

    private static void ValidateChecksum(byte[] block)
    {
        var stored = ParseNumber(block.AsSpan(148, 8));
        var unsignedSum = 0u;
        var signedSum = 0;
        for (var index = 0; index < block.Length; index++)
        {
            var value = index is >= 148 and < 156 ? (byte)' ' : block[index];
            unsignedSum += value;
            signedSum += unchecked((sbyte)value);
        }

        if (stored != unsignedSum && stored != signedSum)
        {
            throw new InvalidDataException("The tar header checksum does not match its content.");
        }
    }

    private static long ParseNumber(ReadOnlySpan<byte> field)
    {
        if (field.Length == 0)
        {
            return 0;
        }

        if ((field[0] & 0x80) != 0)
        {
            long value = field[0] & 0x7F;
            var negative = (value & 0x40) != 0;
            if (negative)
            {
                value = value | ~0x7FL;
            }

            for (var index = 1; index < field.Length; index++)
            {
                value = (value << 8) | field[index];
            }

            return value;
        }

        var end = field.Length;
        while (end > 0 && (field[end - 1] == 0 || field[end - 1] == (byte)' '))
        {
            end--;
        }

        var start = 0;
        while (start < end && field[start] == (byte)' ')
        {
            start++;
        }

        if (start == end)
        {
            return 0;
        }

        long result = 0;
        for (var index = start; index < end; index++)
        {
            var digit = field[index];
            if (digit is < (byte)'0' or > (byte)'7')
            {
                throw new InvalidDataException("The tar header field is not a valid octal number.");
            }

            result = checked((result << 3) + (digit - (byte)'0'));
        }

        return result;
    }

    private static uint CheckedIdentifier(long value, string name)
    {
        if (value < 0 || value > uint.MaxValue)
        {
            throw new InvalidDataException($"The tar archive carries an out-of-range {name} identifier.");
        }

        return (uint)value;
    }

    private static string ReadText(byte[] block, int offset, int length)
    {
        var field = block.AsSpan(offset, length);
        var end = field.IndexOf((byte)0);
        if (end >= 0)
        {
            field = field[..end];
        }

        return Encoding.UTF8.GetString(field);
    }

    private static string NormalizeTarPath(string path)
    {
        if (path.Contains('\\') || path.Contains('\0'))
        {
            throw new InvalidDataException($"Tar entry name '{path}' contains an unsupported character.");
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                throw new InvalidDataException($"Tar entry name '{path}' escapes the archive root.");
            }

            kept.Add(segment);
        }

        if (path.StartsWith('/'))
        {
            throw new InvalidDataException($"Tar entry name '{path}' is absolute.");
        }

        var normalized = string.Join('/', kept);
        if (normalized.Length > MaxPathCharacters)
        {
            throw new InvalidDataException($"Tar entry name '{path}' exceeds the supported path length.");
        }

        return normalized;
    }

    private static FileSystemSourceEntryKind KindOf(char typeFlag)
    {
        return typeFlag switch
        {
            '0' or '7' => FileSystemSourceEntryKind.RegularFile,
            '1' => FileSystemSourceEntryKind.RegularFile,
            '2' => FileSystemSourceEntryKind.Symlink,
            '3' => FileSystemSourceEntryKind.CharacterDevice,
            '4' => FileSystemSourceEntryKind.BlockDevice,
            '5' => FileSystemSourceEntryKind.Directory,
            '6' => FileSystemSourceEntryKind.Fifo,
            _ => throw new InvalidDataException($"The tar archive uses unsupported entry type '{typeFlag}'."),
        };
    }

    private static FileSystemSourceEntry DefaultDirectory(string path) => new()
    {
        Path = path,
        Kind = FileSystemSourceEntryKind.Directory,
        Mode = 0x41ED,
        Uid = 0,
        Gid = 0,
        MtimeSeconds = 0,
        MtimeNanoseconds = 0,
    };

    private static FileSystemSourceEntry DirectoryEntry(string path, uint mode, uint uid, uint gid, long mtime,
        uint mtimeNanoseconds, PaxHeader header)
        => Entry(path, FileSystemSourceEntryKind.Directory, mode, uid, gid, mtime, mtimeNanoseconds, header: header);

    private static FileSystemSourceEntry Entry(string path, FileSystemSourceEntryKind kind, uint mode, uint uid,
        uint gid, long mtime, uint mtimeNanoseconds, string? symlinkTarget = null, uint rdev = 0, PaxHeader? header = null)
    {
        var typeBits = FileSystemSourceEntry.TypeBitsOf(kind);
        var fullMode = (ushort)(typeBits | (mode & 0xFFF));
        return new FileSystemSourceEntry
        {
            Path = path,
            Kind = kind,
            Mode = fullMode,
            Uid = uid,
            Gid = gid,
            MtimeSeconds = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            SymlinkTarget = kind == FileSystemSourceEntryKind.Symlink ? symlinkTarget ?? string.Empty : null,
            Rdev = kind is FileSystemSourceEntryKind.CharacterDevice or FileSystemSourceEntryKind.BlockDevice ? rdev : 0,
            Xattrs = header is { Xattrs.Count: > 0 }
                ? new Dictionary<string, byte[]>(header.Xattrs, StringComparer.Ordinal)
                : null,
        };
    }

    private static uint EncodeDevice(uint major, uint minor)
        => (minor & 0xff) | (major << 8) | ((minor & ~0xffu) << 12);

    private static bool IsAllZero(byte[] block)
    {
        foreach (var value in block)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Owns the decoding wrappers opened for one tar stream and exposes the bounded tar byte stream.
    /// <para>拥有为单个 tar 流打开的解码包装并暴露有界的 tar 字节流。</para></summary>
    internal sealed class TarInputLease : IDisposable
    {
        private readonly Stream[] _owned;

        internal TarInputLease(PrefixStream prefix) : this(null, prefix)
        {
        }

        internal TarInputLease(Stream? decoded, PrefixStream prefix)
        {
            _owned = decoded is null ? [prefix] : [decoded, prefix];
            Tar = new BoundedReadStream(_owned[0], MaxDecodedArchiveBytes);
        }

        internal Stream Tar { get; }

        public void Dispose()
        {
            foreach (var stream in _owned)
            {
                stream.Dispose();
            }
        }
    }

    internal sealed class PrefixStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly int _prefixLength;
        private readonly Stream _inner;
        private int _offset;

        internal PrefixStream(byte[] prefix, int prefixLength, Stream inner)
        {
            _prefix = prefix;
            _prefixLength = prefixLength;
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0)
            {
                return 0;
            }

            if (_offset < _prefixLength)
            {
                var take = Math.Min(buffer.Length, _prefixLength - _offset);
                _prefix.AsSpan(_offset, take).CopyTo(buffer);
                _offset += take;
                return take;
            }

            return _inner.Read(buffer);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maximumBytes;
        private long _readBytes;

        internal BoundedReadStream(Stream inner, long maximumBytes)
        {
            _inner = inner;
            _maximumBytes = maximumBytes;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = _inner.Read(buffer);
            _readBytes = checked(_readBytes + read);
            if (_readBytes > _maximumBytes)
            {
                throw new InvalidDataException("The decoded tar archive exceeds the supported size.");
            }

            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}