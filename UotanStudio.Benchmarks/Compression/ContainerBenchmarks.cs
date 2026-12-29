using BenchmarkDotNet.Attributes;
using UotanStudio.Archive.Extraction;
using UotanStudio.Archive.Models;
using UotanStudio.Archive.Writing;
using UotanStudio.Benchmarks.Inputs;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Firmware.Formats.Cpio;

namespace UotanStudio.Benchmarks.Compression;

/// <summary>
/// Measures disk-to-disk CPIO and TAR packing and extraction by entry count and payload size. Each operation checks the record count against the fixture.
/// <para>按条目数量和载荷大小测量 CPIO 与 TAR 的磁盘打包及解包性能，每次操作都核对夹具的记录数。</para>
/// </summary>
/// <remarks>
/// Uses <see cref="CpioFormatHandler"/> for CPIO, gzip and XZ wrapped CPIO, and <see cref="CpioArchive"/> with <see cref="ArchiveFormat.Tar"/> for TAR and XZ wrapped TAR.
/// <para>CPIO 及其 gzip、XZ 封装使用 <see cref="CpioFormatHandler"/>；TAR 及其 XZ 封装使用指定 <see cref="ArchiveFormat.Tar"/> 的 <see cref="CpioArchive"/>。</para>
/// </remarks>
[MemoryDiagnoser]
public class ContainerBenchmarks
{
    private static readonly int[] EntryCountValuesSource = [1, 8, 64];

    private static readonly int[] PayloadMebibytesSource = [1, 8];

    private static readonly string[] FormatSource =
    [
        "cpio",
        "cpio.gz",
        "cpio.xz",
        "tar",
        "tar.xz"
    ];

    private string _root = "";
    private string _sourceTree = "";
    private string _unpackRoot = "";
    private int _expectedRecords;
    private long _plannedPayloadBytes;
    private long _fixtureBytes;
    private string _packOutputPath = "";

    /// <summary>
    /// Gets or sets the container dialect and compression wrapper under test.
    /// <para>获取或设置被测容器方言与压缩封装。</para>
    /// </summary>
    /// <value>
    /// <c>cpio</c>, <c>cpio.gz</c>, <c>cpio.xz</c>, <c>tar</c> or <c>tar.xz</c>. The first three run
    /// through <see cref="CpioFormatHandler"/>; the two TAR values run through the public
    /// <see cref="CpioArchive"/> API with explicit <see cref="ArchiveFormat"/> hints and therefore
    /// exercise the real TAR writer and reader instead of the CPIO writer under a TAR name.
    /// <para><c>cpio</c>、<c>cpio.gz</c>、<c>cpio.xz</c>、<c>tar</c> 或 <c>tar.xz</c>。前三个经
    /// <see cref="CpioFormatHandler"/> 运行；两个 TAR 取值经公开 <see cref="CpioArchive"/> API 并携带显式
    /// <see cref="ArchiveFormat"/> 提示运行，因此锻炼的是真正的 TAR 写入器与读取器，而不是顶着 TAR 名字的 CPIO 写入器。</para>
    /// </value>
    [ParamsSource(nameof(FormatValues))]
    public string Format { get; set; } = "cpio";

    /// <summary>
    /// Gets the container dialect values for the benchmark framework to read.
    /// <para>获取供基准框架读取的容器方言取值。</para>
    /// </summary>
    /// <value>The container combinations this class measures. <para>本类度量的容器组合。</para></value>
    public IEnumerable<string> FormatValues => FormatSource;

    /// <summary>
    /// Gets or sets the number of regular files written into the source tree.
    /// <para>获取或设置写入源树的常规文件数量。</para>
    /// </summary>
    /// <value>
    /// The entry-count axis. The same per-file payload is replicated across this many files, so the axis
    /// isolates per-entry bookkeeping and the per-call full decompression from bulk cost.
    /// <para>条目数量轴。同一单文件载荷被复制到这么多文件上，因此该轴把逐条目记账与每次调用全量解压从批量成本中分离出来。</para>
    /// </value>
    [ParamsSource(nameof(EntryCounts))]
    public int Entries { get; set; }

    /// <summary>
    /// Gets the entry-count axis values for the benchmark framework to read.
    /// <para>获取供基准框架读取的条目数量轴取值。</para>
    /// </summary>
    /// <value>The file counts this class sweeps. <para>本类扫描的文件数量。</para></value>
    public IEnumerable<int> EntryCounts => EntryCountValuesSource;

    /// <summary>
    /// Gets or sets the payload size of every individual file in mebibytes.
    /// <para>获取或设置每个单独文件的载荷尺寸，单位为兆字节。</para>
    /// </summary>
    /// <value>
    /// The payload-size axis, independent of <see cref="Entries"/>. The total tree therefore ranges from
    /// 1 MiB (one 1 MiB file) to 512 MiB (64 files of 8 MiB).
    /// <para>载荷尺寸轴，与 <see cref="Entries"/> 相互独立。因此树的总大小范围为 1 MiB（一个 1 MiB 文件）
    /// 到 512 MiB（64 个 8 MiB 文件）。</para>
    /// </value>
    [ParamsSource(nameof(PayloadMebibytes))]
    public int MebibytesPerEntry { get; set; }

    /// <summary>
    /// Gets the payload-size axis values for the benchmark framework to read.
    /// <para>获取供基准框架读取的载荷尺寸轴取值。</para>
    /// </summary>
    /// <value>The per-file mebibyte counts this class sweeps. <para>本类扫描的每文件兆字节数。</para></value>
    public IEnumerable<int> PayloadMebibytes => PayloadMebibytesSource;

    /// <summary>
    /// Builds the per-run source tree from the shared corpus, the scratch directories and, for the TAR
    /// combinations, the pre-built archive each unpack measurement consumes.
    /// <para>用共享语料构建本次运行的源树、临时目录，以及 TAR 组合下每次解包测量所消费的预构建归档。</para>
    /// </summary>
    /// <exception cref="IOException">
    /// The temporary tree or the pre-built archive cannot be written.
    /// <para>无法写入临时树或预构建归档。</para>
    /// </exception>
    [GlobalSetup]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-bench-container-" + Guid.NewGuid().ToString("N"));
        _sourceTree = Path.Combine(_root, "src");
        _unpackRoot = Path.Combine(_root, "unpacked");
        Directory.CreateDirectory(_sourceTree);
        Directory.CreateDirectory(_unpackRoot);

        var corpus = BenchCorpus.Bytes(PayloadKind.Source, MebibytesPerEntry);
        for (var index = 0; index < Entries; index++)
        {
            var bucket = Path.Combine(_sourceTree, FormattableString.Invariant($"bucket-{index % 4}"));
            Directory.CreateDirectory(bucket);
            var path = Path.Combine(bucket, FormattableString.Invariant($"entry-{index}.bin"));
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920);
            file.Write(corpus);
        }

        _plannedPayloadBytes = (long)Entries * corpus.Length;

        ArchivePath = Path.Combine(_root, "archive" + SuffixFor(Format));
        if (IsArchiveApiFormat(Format))
        {
            _expectedRecords = BuildTarFixture(ArchivePath);
        }
        else
        {
            var pack = new CpioFormatHandler().PackAsync(_sourceTree, ArchivePath).GetAwaiter().GetResult();
            if (!pack.Success)
            {
                throw new IOException(FormattableString.Invariant($"Fixture pack failed for '{Format}': {pack.Summary}"));
            }

            _expectedRecords = pack.Entries.Count;
        }

        _fixtureBytes = new FileInfo(ArchivePath).Length;
        _packOutputPath = Path.Combine(_root, "packed" + SuffixFor(Format));
    }

    /// <summary>
    /// Gets the absolute path of the archive this case produces or consumes.
    /// <para>获取本用例生成或消费的归档的绝对路径。</para>
    /// </summary>
    /// <value>The per-case archive path inside the per-run root. <para>本次运行根目录内按用例区分的归档路径。</para></value>
    public string ArchivePath { get; private set; } = "";

    /// <summary>
    /// Packs the source directory into the configured container, from disk to disk.
    /// <para>把源目录打包进所配置的容器，从磁盘到磁盘。</para>
    /// </summary>
    /// <returns>
    /// The number of records the container reported writing, cross-checked against the fixture so a pack
    /// that silently drops records fails the measurement instead of reporting a fast result.
    /// <para>容器报告已写入的记录数量；与夹具交叉校验，使静默丢弃记录的打包令测量失败，而不是报告一个快速结果。</para>
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The pack failed, it produced a different record count than the fixture holds, or a raw dialect
    /// produced different bytes than the fixture did.
    /// <para>打包失败、其记录数量与夹具不一致，或裸方言产出的字节与夹具不同。</para>
    /// </exception>
    [Benchmark]
    public int Pack()
    {
        var written = IsArchiveApiFormat(Format)
            ? PackTar(_sourceTree, _packOutputPath, Format.EndsWith(".xz", StringComparison.Ordinal))
            : PackCpio(_sourceTree, _packOutputPath);
        VerifyEntryCount(written, "Pack");
        VerifyProducedArchive(_packOutputPath);
        return written;
    }

    private void VerifyProducedArchive(string path)
    {
        var produced = new FileInfo(path).Length;
        if (produced == 0)
        {
            throw new InvalidOperationException(FormattableString.Invariant($"Pack wrote an empty archive for '{Format}'."));
        }

        if (_fixtureBytes != produced
            && !Format.EndsWith(".gz", StringComparison.Ordinal)
            && !Format.EndsWith(".xz", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Pack produced {produced} bytes but the raw fixture held {_fixtureBytes} for '{Format}'."));
        }
    }

    /// <summary>
    /// Unpacks the configured container into a fresh directory, from disk to disk.
    /// <para>把所配置的容器解包到全新目录，从磁盘到磁盘。</para>
    /// </summary>
    /// <returns>
    /// The number of records the container reported extracting, cross-checked against the fixture.
    /// <para>容器报告已解出的记录数量；与夹具交叉校验。</para>
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The unpack failed, or it produced a different record count than the fixture holds.
    /// <para>解包失败，或其记录数量与夹具不一致。</para>
    /// </exception>
    [Benchmark]
    public int Unpack()
    {
        if (Directory.Exists(_unpackRoot))
        {
            Directory.Delete(_unpackRoot, recursive: true);
        }

        Directory.CreateDirectory(_unpackRoot);
        int extracted;
        if (IsArchiveApiFormat(Format))
        {
            using var file = File.OpenRead(ArchivePath);
            using var source = Format.EndsWith(".xz", StringComparison.Ordinal) ? DecompressXz(file) : file;
            extracted = new CpioArchive().ExtractToDirectory(
                source, _unpackRoot, new ExtractOptions { Overwrite = true }, ArchiveFormat.Tar, out _).Count;
        }
        else
        {
            var result = new CpioFormatHandler().UnpackAsync(ArchivePath, _unpackRoot).GetAwaiter().GetResult();
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    FormattableString.Invariant($"Unpack failed for '{Format}': {result.Summary}"));
            }

            extracted = result.Entries.Count;
        }

        VerifyEntryCount(extracted, "Unpack");
        return extracted;
    }

    /// <summary>
    /// Deletes the per-run root, which holds the source tree, the unpack destinations and every produced
    /// archive. The deletion is guarded so a setup failure cannot mask the original error.
    /// <para>删除本次运行的根目录，其中包含源树、解包目标与所有生成的归档。删除带有保护，使安装失败不会掩盖原始错误。</para>
    /// </summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        if (_root.Length == 0)
        {
            return;
        }

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool IsArchiveApiFormat(string format)
        => format.StartsWith("tar", StringComparison.Ordinal);

    private static string SuffixFor(string format) => format switch
    {
        "cpio" => ".cpio",
        "cpio.gz" => ".cpio.gz",
        "cpio.xz" => ".cpio.xz",
        "tar" => ".tar",
        "tar.xz" => ".tar.xz",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported container format."),
    };

    private static int PackCpio(string sourceTree, string outputPath)
    {
        File.Delete(outputPath);
        var result = new CpioFormatHandler().PackAsync(sourceTree, outputPath).GetAwaiter().GetResult();
        if (!result.Success)
        {
            throw new InvalidOperationException(FormattableString.Invariant($"Pack failed: {result.Summary}"));
        }

        return result.Entries.Count;
    }

    private void VerifyEntryCount(int actual, string operation)
    {
        if (actual != _expectedRecords)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"{operation} produced {actual} records but {_expectedRecords} were expected."));
        }
    }

    private int BuildTarFixture(string archivePath)
        => PackTar(_sourceTree, archivePath, Format.EndsWith(".xz", StringComparison.Ordinal));

    private static int PackTar(string sourceTree, string outputPath, bool compressWithXz)
    {
        File.Delete(outputPath);
        var entries = ReadDirectoryEntriesForTar(sourceTree);
        if (compressWithXz)
        {
            var rawPath = outputPath + ".inner";
            try
            {
                using (var raw = new FileStream(rawPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
                {
                    new CpioArchive().SaveAll(raw, entries, ArchiveFormat.Tar, new WriteOptions());
                    raw.Flush(true);
                }

                using var plain = File.OpenRead(rawPath);
                using var encoded = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
                CompressionService.Compress(plain, encoded, CompressionFormat.Xz);
                encoded.Flush(true);
            }
            finally
            {
                File.Delete(rawPath);
            }
        }
        else
        {
            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
            new CpioArchive().SaveAll(output, entries, ArchiveFormat.Tar, new WriteOptions());
            output.Flush(true);
        }

        using var verify = File.OpenRead(outputPath);
        using var decoded = compressWithXz
            ? DecompressXz(verify)
            : verify;
        return new CpioArchive().ListEntries(decoded, ArchiveFormat.Tar).Count;
    }

    private static Stream DecompressXz(Stream source)
    {
        var scratch = new MemoryStream();
        CompressionService.Decompress(source, scratch, CompressionFormat.Xz, long.MaxValue);
        scratch.Position = 0;
        return scratch;
    }

    private static List<ArchiveEntry> ReadDirectoryEntriesForTar(string sourceTree)
    {
        var root = Path.GetFullPath(sourceTree);
        var entries = new List<ArchiveEntry>
        {
            new()
            {
                Name = ".",
                Data = [],
                Metadata = new ArchiveEntryMetadata
                {
                    Mode = 0x41ED,
                    UserId = 0,
                    GroupId = 0,
                    LinkCount = 1,
                    ModificationTimeUnixSeconds = 1_700_000_000,
                    FileType = CpioFileType.Directory,
                    UnixPermissions = 0x1ED,
                },
            },
        };

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            entries.Add(BuildEntry(directory, root, isDirectory: true));
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            entries.Add(BuildEntry(file, root, isDirectory: false));
        }

        return entries;
    }

    private static ArchiveEntry BuildEntry(string path, string root, bool isDirectory)
    {
        var name = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (isDirectory)
        {
            return new ArchiveEntry
            {
                Name = name,
                Data = [],
                Metadata = new ArchiveEntryMetadata
                {
                    Mode = 0x41ED,
                    UserId = 0,
                    GroupId = 0,
                    LinkCount = 1,
                    ModificationTimeUnixSeconds = 1_700_000_000,
                    FileType = CpioFileType.Directory,
                    UnixPermissions = 0x1ED,
                },
            };
        }

        var length = new FileInfo(path).Length;
        return new ArchiveEntry
        {
            Name = name,
            Data = [],
            DeclaredDataLength = length,
            DataStreamFactory = () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920),
            Metadata = new ArchiveEntryMetadata
            {
                Mode = 0x81A4,
                UserId = 0,
                GroupId = 0,
                LinkCount = 1,
                ModificationTimeUnixSeconds = 1_700_000_000,
                FileType = CpioFileType.Regular,
                UnixPermissions = 0x1A4,
            },
        };
    }
}