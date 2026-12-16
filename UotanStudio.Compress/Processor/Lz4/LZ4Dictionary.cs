namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// An LZ4 dictionary : content typical of the data, which the first 64 KB of each frame (and each independent block,
/// and each block compressed with it) can reference, as if it preceded them. Writer and reader must use the same
/// dictionary. Equivalent of the native LZ4F_CDict (LZ4F_createCDict()) : created once, it can be shared by any number of
/// threads, compressions and decompressions.
/// </summary>
/// <remarks>
/// Only the last 64 KB of the content are kept : matches can't reach further. The tables the compressor uses
/// are computed on first need, and kept.
/// </remarks>
public sealed class LZ4Dictionary
{
    /// <summary>Largest useful dictionary : matches reach at most 64 KB back.</summary>
    public const int MaxSize = 64 * 1024;

    private readonly byte[] _content;

    /// <summary>Creates a dictionary from <paramref name="content"/> (copied ; only its last 64 KB are kept).</summary>
    public LZ4Dictionary(ReadOnlySpan<byte> content)
    {
        _content = content.Length > MaxSize ? content.Slice(content.Length - MaxSize).ToArray() : content.ToArray();
    }

    /// <summary>The dictionary content (at most 64 KB).</summary>
    public ReadOnlyMemory<byte> Content => _content;

    internal ReadOnlySpan<byte> Span => _content;

    private Internal.LZ4Fast.Digest? _fast;

    /// <summary>The dictionary digested for the fast levels (LZ4_loadDictSlow()), computed once.</summary>
    internal Internal.LZ4Fast.Digest Fast
    {
        get
        {
            Internal.LZ4Fast.Digest? digest = Volatile.Read(ref _fast);
            return digest ?? Interlocked.CompareExchange(ref _fast, new Internal.LZ4Fast.Digest(_content), null) ?? _fast!;
        }
    }
}