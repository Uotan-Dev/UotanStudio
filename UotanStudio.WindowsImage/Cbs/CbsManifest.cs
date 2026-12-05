namespace UotanStudio.WindowsImage.Cbs;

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
}

/// <summary>Parses CBS XML manifests without invoking Windows services. <para>解析 CBS XML 清单且不调用 Windows 服务。</para></summary>
public static class CbsManifestParser
{
    /// <summary>Parses a bounded XML stream. <para>解析有界 XML 流。</para></summary>
    public static CbsManifest Parse(Stream stream, long maximumBytes = 4 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var bounded = new BoundedReadStream(stream, maximumBytes);
        var document = System.Xml.Linq.XDocument.Load(bounded, System.Xml.Linq.LoadOptions.PreserveWhitespace);
        var identity = document.Descendants().FirstOrDefault(x => string.Equals(x.Name.LocalName, "assemblyIdentity", StringComparison.OrdinalIgnoreCase))
            ?? document.Descendants().FirstOrDefault(x => string.Equals(x.Name.LocalName, "package", StringComparison.OrdinalIgnoreCase));
        if (identity is null) { throw new InvalidDataException("The CBS manifest does not contain an identity element."); }
        return new CbsManifest
        {
            Name = (string?)identity.Attribute("name") ?? throw new InvalidDataException("The CBS manifest identity has no name."),
            Version = (string?)identity.Attribute("version"),
            Architecture = (string?)identity.Attribute("processorArchitecture") ?? (string?)identity.Attribute("architecture"),
            Language = (string?)identity.Attribute("language"),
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
            if (remaining <= 0) { throw new InvalidDataException("CBS manifest exceeds the configured size limit."); }
            var take = (int)Math.Min(buffer.Length, remaining);
            var n = inner.Read(buffer[..take]); _read += n; return n;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(Read(buffer.Span));
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
