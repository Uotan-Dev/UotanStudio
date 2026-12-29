using System.Numerics;

namespace UotanStudio.Comm.Protocols.Mtk.Sla;

/// <summary>
/// An immutable, explicitly loaded catalog of Boot ROM SLA keys in tab-separated
/// <c>vendor / name / modulus / privateExponent</c> form.
/// <para>以制表符分隔的 <c>vendor / name / modulus / privateExponent</c> 形式显式加载的
/// Boot ROM SLA 密钥不可变集合。</para>
/// </summary>
public sealed class MtkBromSlaKeyCatalog : IMtkBromSlaProvider
{
    private readonly MtkBromSlaKey[] _keys;

    /// <summary>
    /// Creates a catalog from an explicit key sequence.
    /// <para>由显式密钥序列创建目录。</para>
    /// </summary>
    /// <param name="keys">The candidate keys in trial order.
    /// <para>按尝试顺序排列的候选密钥。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="keys"/> is null.
    /// <para><paramref name="keys"/> 为 null。</para></exception>
    public MtkBromSlaKeyCatalog(IEnumerable<MtkBromSlaKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _keys = [.. keys];
    }

    /// <summary>Gets an empty catalog that authorizes no device.
    /// <para>获取不授权任何设备的空目录。</para></summary>
    public static MtkBromSlaKeyCatalog Empty { get; } = new([]);

    /// <summary>Gets the candidate keys in trial order.
    /// <para>按尝试顺序获取候选密钥。</para></summary>
    public IReadOnlyList<MtkBromSlaKey> Keys => _keys;

    /// <summary>
    /// Parses a tab-separated key catalog; blank lines and lines starting with <c>#</c> are ignored.
    /// <para>解析制表符分隔的密钥目录；忽略空行与以 <c>#</c> 开头的行。</para>
    /// </summary>
    /// <param name="text">The catalog text with hexadecimal modulus and private exponent columns.
    /// <para>包含十六进制模数与私钥指数列的目录文本。</para></param>
    /// <returns>The parsed catalog.
    /// <para>解析得到的目录。</para></returns>
    /// <exception cref="ArgumentException">A line is malformed or a key is invalid.
    /// <para>某一行格式错误或密钥无效。</para></exception>
    public static MtkBromSlaKeyCatalog FromText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var keys = new List<MtkBromSlaKey>();
        var lineNumber = 0;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var columns = trimmed.Split('\t');
            if (columns.Length != 4)
            {
                throw new ArgumentException($"Line {lineNumber} must have four tab-separated columns.", nameof(text));
            }

            var name = string.IsNullOrWhiteSpace(columns[1]) ? columns[0] : $"{columns[0]}/{columns[1]}";
            keys.Add(new MtkBromSlaKey(name, ParseHex(columns[2], lineNumber), ParseHex(columns[3], lineNumber)));
        }

        return new MtkBromSlaKeyCatalog(keys);
    }

    /// <summary>
    /// Reads a tab-separated key catalog from a local file.
    /// <para>从本地文件读取制表符分隔的密钥目录。</para>
    /// </summary>
    /// <param name="path">The catalog file path.
    /// <para>目录文件路径。</para></param>
    /// <returns>The parsed catalog.
    /// <para>解析得到的目录。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or whitespace.
    /// <para><paramref name="path"/> 为 null 或空白。</para></exception>
    /// <exception cref="ArgumentException">A line is malformed or a key is invalid.
    /// <para>某一行格式错误或密钥无效。</para></exception>
    public static MtkBromSlaKeyCatalog FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return FromText(File.ReadAllText(path));
    }

    private static BigInteger ParseHex(string column, int lineNumber)
    {
        var text = column.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length == 0)
        {
            throw new ArgumentException($"Line {lineNumber} has an empty hexadecimal integer.", nameof(column));
        }

        if ((text.Length & 1) != 0)
        {
            text = "0" + text;
        }

        try
        {
            return new BigInteger(Convert.FromHexString(text), isUnsigned: true, isBigEndian: true);
        }
        catch (FormatException error)
        {
            throw new ArgumentException($"Line {lineNumber} has an invalid hexadecimal integer.", nameof(column), error);
        }
    }
}