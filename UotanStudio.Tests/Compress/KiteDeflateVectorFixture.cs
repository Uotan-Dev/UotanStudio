using System.Text.Json;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Loads the byte-level golden vectors for the <c>kite_deflate</c> encoder from the copied <c>TestData</c> asset and
/// exposes them as immutable records parsed through <see cref="JsonDocument"/>.
/// <para>从随测试输出复制的 <c>TestData</c> 资源加载 <c>kite_deflate</c> 编码器的字节级黄金向量，
/// 并解析为不可变记录，全部经 <see cref="JsonDocument"/> 读取而不使用反射式 DTO 反序列化。
/// 输入字节按内容 SHA-256 去重存放在顶层 <c>inputs</c> 表中，case 与 sequence 记录经 <c>inputId</c> 引用该表。</para>
/// </summary>
internal sealed class KiteDeflateVectorFixture
{
    private const string RelativeAssetPath = "TestData/KiteDeflate/vectors.json";

    private static readonly Lazy<KiteDeflateVectorFixture> Shared =
        new(LoadCore, LazyThreadSafetyMode.ExecutionAndPublication);

    private KiteDeflateVectorFixture(
        IReadOnlyList<KiteDeflateSingleVector> singles,
        IReadOnlyList<KiteDeflateSequenceVector> sequences)
    {
        Singles = singles;
        Sequences = sequences;
    }

    /// <summary>The fixture parsed once per test process. <para>每个测试进程只解析一次的夹具。</para></summary>
    public static KiteDeflateVectorFixture Instance => Shared.Value;

    /// <summary>Single-call golden vectors in manifest order. <para>按 manifest 顺序排列的单次调用黄金向量。</para></summary>
    public IReadOnlyList<KiteDeflateSingleVector> Singles { get; }

    /// <summary>Sequential (encoder-reuse) golden vectors in manifest order. <para>按 manifest 顺序排列的连续调用黄金向量。</para></summary>
    public IReadOnlyList<KiteDeflateSequenceVector> Sequences { get; }

    /// <summary>Resolves one single-call vector by case name. <para>按 case 名取出一个单次调用向量。</para></summary>
    /// <param name="name">Case name as recorded in the vector manifest. <para>向量清单中的 case 名。</para></param>
    /// <returns>The matching vector. <para>匹配的向量。</para></returns>
    /// <exception cref="InvalidOperationException">No vector carries the requested name.
    /// <para>没有任何向量使用该名称。</para></exception>
    public KiteDeflateSingleVector Single(string name) =>
        Singles.FirstOrDefault(vector => vector.Name == name)
        ?? throw new InvalidOperationException($"Golden vector '{name}' is missing from {RelativeAssetPath}.");

    /// <summary>Resolves one sequential vector by case name. <para>按 case 名取出一个连续调用向量。</para></summary>
    /// <param name="name">Case name as recorded in the vector manifest. <para>向量清单中的 case 名。</para></param>
    /// <returns>The matching vector. <para>匹配的向量。</para></returns>
    /// <exception cref="InvalidOperationException">No vector carries the requested name.
    /// <para>没有任何向量使用该名称。</para></exception>
    public KiteDeflateSequenceVector Sequence(string name) =>
        Sequences.FirstOrDefault(vector => vector.Name == name)
        ?? throw new InvalidOperationException($"Sequential golden vector '{name}' is missing from {RelativeAssetPath}.");

    private static KiteDeflateVectorFixture LoadCore()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            RelativeAssetPath.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Golden vector fixture '{path}' was not copied to the test output.");
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;

        var inputs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var element in root.GetProperty("inputs").EnumerateArray())
        {
            inputs.Add(ReadString(element, "id"), DecodeBase64(element, "base64"));
        }

        var singles = new List<KiteDeflateSingleVector>();
        foreach (var element in root.GetProperty("singles").EnumerateArray())
        {
            singles.Add(new KiteDeflateSingleVector(
                ReadString(element, "name"),
                element.GetProperty("level").GetInt32(),
                element.GetProperty("dictSize").GetInt32(),
                element.GetProperty("destinationSize").GetInt32(),
                ResolveInput(element, inputs),
                element.GetProperty("expectedConsumed").GetInt32(),
                element.GetProperty("expectedProduced").GetInt32(),
                DecodeBase64(element, "outputBase64")));
        }

        var sequences = new List<KiteDeflateSequenceVector>();
        foreach (var element in root.GetProperty("sequences").EnumerateArray())
        {
            var records = new List<KiteDeflateSequenceRecord>();
            foreach (var record in element.GetProperty("records").EnumerateArray())
            {
                records.Add(new KiteDeflateSequenceRecord(
                    ResolveInput(record, inputs),
                    record.GetProperty("consumed").GetInt32(),
                    record.GetProperty("produced").GetInt32(),
                    DecodeBase64(record, "outputBase64")));
            }

            sequences.Add(new KiteDeflateSequenceVector(
                ReadString(element, "name"),
                element.GetProperty("level").GetInt32(),
                element.GetProperty("dictSize").GetInt32(),
                element.GetProperty("destinationSize").GetInt32(),
                element.GetProperty("recordCount").GetInt32(),
                records));
        }

        return new KiteDeflateVectorFixture(singles, sequences);
    }

    private static byte[] ResolveInput(JsonElement element, IReadOnlyDictionary<string, byte[]> inputs)
    {
        var inputId = ReadString(element, "inputId");

        if (!inputs.TryGetValue(inputId, out var bytes))
        {
            throw new InvalidOperationException($"Golden vector input '{inputId}' is missing from the shared input table.");
        }

        var declaredBytes = element.GetProperty("inputBytes").GetInt32();

        if (bytes.Length != declaredBytes)
        {
            throw new InvalidOperationException(
                $"Golden vector input '{inputId}' holds {bytes.Length} bytes but the case declares {declaredBytes}.");
        }

        return bytes;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.GetProperty(propertyName).GetString()
        ?? throw new InvalidOperationException($"Golden vector field '{propertyName}' is null.");

    private static byte[] DecodeBase64(JsonElement element, string propertyName) =>
        Convert.FromBase64String(ReadString(element, propertyName));
}

internal sealed class KiteDeflateSingleVector(
    string name,
    int level,
    int dictionarySize,
    int destinationSize,
    byte[] input,
    int expectedConsumed,
    int expectedProduced,
    byte[] expectedOutput)
{
    public string Name { get; } = name;

    public int Level { get; } = level;

    public int DictionarySize { get; } = dictionarySize;

    public int DestinationSize { get; } = destinationSize;

    public byte[] Input { get; } = input;

    public int ExpectedConsumed { get; } = expectedConsumed;

    public int ExpectedProduced { get; } = expectedProduced;

    public byte[] ExpectedOutput { get; } = expectedOutput;
}

internal sealed class KiteDeflateSequenceVector(
    string name,
    int level,
    int dictionarySize,
    int destinationSize,
    int recordCount,
    IReadOnlyList<KiteDeflateSequenceRecord> records)
{
    public string Name { get; } = name;

    public int Level { get; } = level;

    public int DictionarySize { get; } = dictionarySize;

    public int DestinationSize { get; } = destinationSize;

    public int RecordCount { get; } = recordCount;

    public IReadOnlyList<KiteDeflateSequenceRecord> Records { get; } = records;
}

internal sealed class KiteDeflateSequenceRecord(byte[] input, int consumed, int produced, byte[] output)
{
    public byte[] Input { get; } = input;

    public int Consumed { get; } = consumed;

    public int Produced { get; } = produced;

    public byte[] Output { get; } = output;
}