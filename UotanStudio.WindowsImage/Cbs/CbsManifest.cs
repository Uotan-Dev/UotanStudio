namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Describes one CBS file entry. <para>描述一个 CBS 文件条目。</para></summary>
public sealed record CbsFileEntry(string Name, string? SourceName, string? DestinationPath);

/// <summary>Represents a parsed CBS component manifest. <para>表示解析后的 CBS 组件清单。</para></summary>
public sealed record CbsManifest
{
    /// <summary>Gets the component identity name. <para>获取组件标识名称。</para></summary>
    public required string Name { get; init; }
    /// <summary>Gets the component version. <para>获取组件版本。</para></summary>
    public string? Version { get; init; }
    /// <summary>Gets the processor architecture. <para>获取处理器架构。</para></summary>
    public string? Architecture { get; init; }
    /// <summary>Gets the package language. <para>获取包语言。</para></summary>
    public string? Language { get; init; }
    /// <summary>Gets assembly identities found in the manifest. <para>获取清单中的 assembly identity。</para></summary>
    public IReadOnlyList<string> AssemblyIdentities { get; init; } = [];
    /// <summary>Gets file entries found in the manifest. <para>获取清单中的文件条目。</para></summary>
    public IReadOnlyList<CbsFileEntry> Files { get; init; } = [];
    /// <summary>Gets package dependencies found in the manifest. <para>获取清单中的包依赖。</para></summary>
    public IReadOnlyList<CbsPackageDependency> Dependencies { get; init; } = [];
}

/// <summary>Parses CBS XML manifests without invoking Windows services. <para>解析 CBS XML 清单且不调用 Windows 服务。</para></summary>
public static class CbsManifestParser
{
    /// <summary>Parses a bounded XML stream with DTD and external entity resolution disabled. <para>在禁用 DTD 和外部实体解析的情况下解析有界 XML 流。</para></summary>
    public static CbsManifest Parse(Stream stream, long maximumBytes = 4 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        using var bounded = new BoundedReadStream(stream, maximumBytes);
        using var reader = System.Xml.XmlReader.Create(bounded, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maximumBytes,
            MaxCharactersFromEntities = 1024,
        });
        var document = System.Xml.Linq.XDocument.Load(reader, System.Xml.Linq.LoadOptions.PreserveWhitespace);
        var identities = document.Descendants().Where(x => string.Equals(x.Name.LocalName, "assemblyIdentity", StringComparison.OrdinalIgnoreCase)).ToArray();
        var identity = identities.FirstOrDefault() ?? document.Descendants().FirstOrDefault(x => string.Equals(x.Name.LocalName, "package", StringComparison.OrdinalIgnoreCase));
        if (identity is null) { throw new InvalidDataException("The CBS manifest does not contain an identity element."); }
        var dependencies = document.Descendants().Where(x => string.Equals(x.Name.LocalName, "dependency", StringComparison.OrdinalIgnoreCase))
            .Select(x => new CbsPackageDependency((string?)x.Attribute("name") ?? throw new InvalidDataException("A CBS dependency has no name."), (string?)x.Attribute("version"), (string?)x.Attribute("processorArchitecture") ?? (string?)x.Attribute("architecture"), (string?)x.Attribute("language")))
            .ToArray();
        var files = document.Descendants().Where(x => string.Equals(x.Name.LocalName, "file", StringComparison.OrdinalIgnoreCase))
            .Select(x => new CbsFileEntry((string?)x.Attribute("name") ?? throw new InvalidDataException("A CBS file entry has no name."), (string?)x.Attribute("sourceName"), (string?)x.Attribute("destinationPath")))
            .ToArray();
        return new CbsManifest
        {
            Name = (string?)identity.Attribute("name") ?? throw new InvalidDataException("The CBS manifest identity has no name."),
            Version = (string?)identity.Attribute("version"),
            Architecture = (string?)identity.Attribute("processorArchitecture") ?? (string?)identity.Attribute("architecture"),
            Language = (string?)identity.Attribute("language"),
            AssemblyIdentities = identities.Select(x => (string?)x.Attribute("name")).OfType<string>().ToArray(),
            Files = files,
            Dependencies = dependencies,
        };
    }

    private sealed class BoundedReadStream(Stream inner, long maximumBytes) : Stream
    {
        private long _read;
        public override bool CanRead => inner.CanRead; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => Math.Min(inner.Length, maximumBytes); public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var remaining = maximumBytes - _read;
            if (remaining <= 0) { return 0; }
            var take = (int)Math.Min(buffer.Length, remaining);
            var n = inner.Read(buffer[..take]); _read += n; return n;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(Read(buffer.Span));
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}