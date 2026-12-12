using System.Diagnostics;
using System.Globalization;
using System.Text;
using UotanStudio.Benchmarks.Firmware;
using UotanStudio.Benchmarks.Inputs;
using UotanStudio.Core;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.Fat;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Benchmarks.Performance;

/// <summary>
/// Measures the end-to-end build time of every filesystem builder in the repository on identical corpora, sweeping
/// the build worker count so the parallel speedup is measured rather than assumed, and records wall time, process
/// CPU time, allocations, collection counts, image size and image digest for each combination.
/// <para>在相同语料上度量仓库内每个文件系统构建器的端到端构建时间，扫描构建工作者数量，使并行加速比是被测出来的
/// 而不是假设出来的，并为每个组合记录壁钟时间、进程 CPU 时间、分配、回收次数、镜像大小与镜像摘要。</para>
/// </summary>
/// <remarks>
/// Builders are exercised through their public path overloads only, using the same options for every worker count.
/// Corpora are materialized under the host temp directory, pinned to one timestamp, and removed when the run ends,
/// so two runs on the same machine produce the same bytes and the same images.
/// <para>构建器只经公开的路径重载调用，且每个工作者数量使用相同选项。语料在主机临时目录下物化，时间戳被固定为同一值，
/// 运行结束时删除，因此同一台机器上的两次运行产生相同字节与相同镜像。</para>
/// </remarks>
internal static class FileSystemBuildRunner
{
    private const long Mebibyte = 1024L * 1024L;
    private const int ManyFileBytes = 8 * 1024;
    private const int ManyFilesPerDirectory = 100;
    private const int ManyDirectoryCount = 20;
    private const int LargeFileMebibytes = 64;
    private const string CsvFileName = "fs-build.csv";
    private const string MachineFileName = "machine.txt";

    private static readonly DateTime PinnedTimeUtc = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).UtcDateTime;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Dispatches one <c>--fs-build</c> invocation.
    /// <para>派发一次 <c>--fs-build</c> 调用。</para></summary>
    /// <param name="args">Raw command-line arguments. <para>原始命令行参数。</para></param>
    /// <returns>Zero when every requested combination measured. <para>所有请求的组合都完成测量时为零。</para></returns>
    internal static int Run(string[] args)
    {
        var cases = CreateCases();
        var selectedCases = FilterCases(cases, Value(args, "--builders"));
        var corpora = ParseList(Value(args, "--corpora"), ["mixed"]);
        var workers = ParseInts(Value(args, "--worker-counts"), [1, 2, 4, 8, 16])
            .Select(static value => Math.Clamp(value, 1, FirmwareParallelism.MaximumWorkers))
            .Distinct()
            .Order()
            .ToArray();
        var repeats = Math.Max(1, ParseInt(Value(args, "--repeats"), 3));
        var warmups = Math.Max(0, ParseInt(Value(args, "--warmup"), 1));
        var single = Value(args, "--single");
        var outputDirectory = Value(args, "--out")
            ?? Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "fs-build");
        var runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmss", CultureInfo.InvariantCulture);
        if (workers.Length == 0)
        {
            throw new InvalidOperationException("--worker-counts needs at least one worker count.");
        }

        if (corpora.Length == 0)
        {
            throw new InvalidOperationException("--corpora needs at least one corpus name.");
        }

        var root = Path.Combine(Path.GetTempPath(), "uotan-fs-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var built = new Dictionary<string, Corpus>(StringComparer.Ordinal);
            Corpus GetCorpus(string name)
            {
                if (!built.TryGetValue(name, out var corpus))
                {
                    corpus = CreateCorpus(name, Path.Combine(root, name));
                    built[name] = corpus;
                    Console.WriteLine(FormattableString.Invariant(
                        $"corpus {corpus.Name}: path={corpus.Path} payload={corpus.PayloadBytes / (double)Mebibyte:F2} MiB files={corpus.FileCount}"));
                }

                return corpus;
            }

            if (single is not null)
            {
                var buildCase = selectedCases.SingleOrDefault(item => item.Name == single)
                    ?? throw new InvalidOperationException($"Unknown builder '{single}'. Known: {string.Join(", ", cases.Select(static item => item.Name))}.");
                var corpus = GetCorpus(corpora[0]);
                var workerCount = workers[0];
                var sample = Measure(corpus.Path, Path.Combine(root, "single.img"), buildCase.Build, workerCount, 0, 1);
                Console.WriteLine(FormattableString.Invariant(
                    $"single case={buildCase.Name} corpus={corpus.Name} workers={workerCount} wall_ms={sample.WallMedianMs:F1} cpu_ms={sample.CpuMedianMs:F1} image_bytes={sample.ImageBytes} sha256={sample.Sha256}"));
                return 0;
            }

            Directory.CreateDirectory(outputDirectory);
            WriteMachineNote(outputDirectory);
            var csvPath = Path.Combine(outputDirectory, CsvFileName);
            var rows = new List<Row>();
            var digests = new Dictionary<string, (string Sha, long Bytes)>(StringComparer.Ordinal);
            Console.WriteLine(FormattableString.Invariant(
                $"writers={FirmwareParallelism.Workers} default={FirmwareParallelism.DefaultWorkers} repeats={repeats} warmup={warmups} workers=[{string.Join(",", workers)}]"));

            foreach (var corpusName in corpora)
            {
                var corpus = GetCorpus(corpusName);
                foreach (var buildCase in selectedCases)
                {
                    foreach (var workerCount in workers)
                    {
                        var sample = Measure(corpus.Path, Path.Combine(root, "image.bin"), buildCase.Build,
                            workerCount, warmups, repeats);
                        var key = buildCase.Name + "|" + corpus.Name;
                        var stable = !digests.TryGetValue(key, out var known)
                            || (known.Sha == sample.Sha256 && known.Bytes == sample.ImageBytes);
                        if (!digests.ContainsKey(key))
                        {
                            digests[key] = (sample.Sha256, sample.ImageBytes);
                        }

                        var row = new Row(runId, buildCase.Name, corpus.Name, corpus.PayloadBytes, workerCount, repeats,
                            sample.WallMedianMs, sample.WallMinMs, sample.CpuMedianMs, sample.ImageBytes,
                            sample.AllocatedBytes, sample.Gen2, sample.Sha256, stable);
                        rows.Add(row);
                        AppendRow(csvPath, row);
                        Console.WriteLine(FormattableString.Invariant(
                            $"case={row.Case,-12} corpus={row.Corpus,-6} workers={workerCount,-3} wall={row.WallMedianMs,9:F1} ms cpu={row.CpuMedianMs,9:F1} ms image={row.ImageMebibytes,7:F2} MiB alloc={row.AllocatedMebibytes,8:F1} MiB gen2={row.Gen2} stable={stable}"));
                    }
                }
            }

            PrintTable(rows);
            Console.WriteLine($"csv {csvPath}");
            return 0;
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed record BuildCase(string Name, Action<string, string> Build);

    private sealed record Corpus(string Name, string Path, long PayloadBytes, int FileCount);

    private sealed record Sample(double WallMedianMs, double WallMinMs, double CpuMedianMs, long AllocatedBytes,
        int Gen2, long ImageBytes, string Sha256);

    private sealed record Row(string Run, string Case, string Corpus, long PayloadBytes, int Workers, int Repeats,
        double WallMedianMs, double WallMinMs, double CpuMedianMs, long ImageBytes, long AllocatedBytes, int Gen2,
        string Sha256, bool Stable)
    {
        internal double ImageMebibytes => ImageBytes / (double)Mebibyte;

        internal double AllocatedMebibytes => AllocatedBytes / (double)Mebibyte;

        internal string ToCsv() => string.Join(",", [
            Run, Case, Corpus,
            (PayloadBytes / (double)Mebibyte).ToString("F2", CultureInfo.InvariantCulture),
            Workers.ToString(CultureInfo.InvariantCulture),
            Repeats.ToString(CultureInfo.InvariantCulture),
            WallMedianMs.ToString("F1", CultureInfo.InvariantCulture),
            WallMinMs.ToString("F1", CultureInfo.InvariantCulture),
            CpuMedianMs.ToString("F1", CultureInfo.InvariantCulture),
            ImageMebibytes.ToString("F2", CultureInfo.InvariantCulture),
            AllocatedMebibytes.ToString("F1", CultureInfo.InvariantCulture),
            Gen2.ToString(CultureInfo.InvariantCulture),
            Sha256,
            Stable ? "yes" : "no",
        ]);
    }

    private static IReadOnlyList<BuildCase> CreateCases() =>
    [
        new("erofs-lz4", (source, output) => new ErofsBuilder().Build(source, output,
            CreateErofsOptions(ErofsCompressionAlgorithm.Lz4, highCompression: false, level: 1))),
        new("erofs-lz4-64k", (source, output) => new ErofsBuilder().Build(source, output,
            CreateErofsOptions(ErofsCompressionAlgorithm.Lz4, highCompression: false, level: 1,
                maxPclusterSize: 64 * 1024))),
        new("erofs-lz4hc", (source, output) => new ErofsBuilder().Build(source, output,
            CreateErofsOptions(ErofsCompressionAlgorithm.Lz4, highCompression: true, level: 9))),
        new("erofs-zstd", (source, output) => new ErofsBuilder().Build(source, output,
            CreateErofsOptions(ErofsCompressionAlgorithm.Zstd, highCompression: false, level: 3))),
        new("erofs-lzma", (source, output) => new ErofsBuilder().Build(source, output,
            CreateErofsOptions(ErofsCompressionAlgorithm.Lzma, highCompression: false, level: 1))),
        new("erofs-plain", (source, output) => new ErofsBuilder().Build(source, output, CreatePlainErofsOptions())),
        new("ext4", (source, output) => Ext4Builder.Build(source, output, CreateExt4Options(sparse: false))),
        new("ext4-sparse", (source, output) => Ext4Builder.Build(source, output, CreateExt4Options(sparse: true))),
        new("f2fs", (source, output) => F2fsBuilder.Build(source, output, CreateF2fsOptions(compress: false))),
        new("f2fs-lz4", (source, output) => F2fsBuilder.Build(source, output, CreateF2fsOptions(compress: true))),
        new("fat", (source, output) => FatBuilder.Build(source, output, new FatBuildOptions
        {
            VolumeLabel = "UOTAN",
            OemName = "UOTAN",
        })),
    ];

    private static IReadOnlyList<BuildCase> FilterCases(IReadOnlyList<BuildCase> cases, string? filter)
    {
        if (filter is null)
        {
            return cases;
        }

        var requested = ParseList(filter, []);
        var selected = cases.Where(item => requested.Contains(item.Name, StringComparer.Ordinal)).ToArray();
        var unknown = requested.Except(selected.Select(static item => item.Name), StringComparer.Ordinal).ToArray();
        if (unknown.Length > 0)
        {
            throw new InvalidOperationException(
                $"Unknown builder(s): {string.Join(", ", unknown)}. Known: {string.Join(", ", cases.Select(static item => item.Name))}.");
        }

        return selected;
    }

    private static ErofsOptions CreatePlainErofsOptions() => new()
    {
        Compress = false,
        BlockSize = 4096,
        Uuid = new byte[16],
        BuildTime = 1_700_000_000UL,
        BuildTimeNanoseconds = 0,
        VolumeName = "uotan-bench",
    };

    private static ErofsOptions CreateErofsOptions(ErofsCompressionAlgorithm algorithm, bool highCompression, int level,
        int maxPclusterSize = 0)
        => new()
        {
            Algorithm = algorithm,
            BlockSize = 4096,
            MaxPclusterSize = maxPclusterSize,
            CompressionLevel = level,
            Lz4HighCompression = highCompression,
            UseCompactedIndexes = false,
            UseCompacted2BIndexes = false,
            UseExtentIndexes = ErofsTriStateFeature.Disabled,
            Uuid = new byte[16],
            BuildTime = 1_700_000_000UL,
            BuildTimeNanoseconds = 0,
            VolumeName = "uotan-bench",
        };

    private static Ext4Options CreateExt4Options(bool sparse) => new()
    {
        Uuid = new byte[16],
        VolumeName = "UOTAN-BENCH",
        IncludeJournal = false,
        EnableSparse = sparse,
    };

    private static F2fsOptions CreateF2fsOptions(bool compress) => new()
    {
        Uuid = new Guid("00000000-0000-0000-0000-000000000001"),
        VolumeName = "uotan-test",
        EnableCompression = compress,
        CompressionAlgorithm = CompressionAlgorithm.Lz4,
        CompressionLevel = 1,
    };

    private static Corpus CreateCorpus(string name, string path)
    {
        switch (name)
        {
            case "mixed":
                {
                    var corpus = ErofsBenchmarkCorpus.Create(path);
                    DeleteIfPresent(Path.Combine(path, "readme-link.log"));
                    DeleteIfPresent(Path.Combine(path, "text-hardlink.log"));
                    PinTimes(path);
                    return new Corpus(name, path, corpus.PayloadBytes, corpus.FileCount);
                }

            case "many":
                {
                    Directory.CreateDirectory(path);
                    var payload = BenchCorpus.Bytes(PayloadKind.Source, 1);
                    for (var directory = 0; directory < ManyDirectoryCount; directory++)
                    {
                        var target = Path.Combine(path, FormattableString.Invariant($"dir-{directory:00}"));
                        Directory.CreateDirectory(target);
                        for (var file = 0; file < ManyFilesPerDirectory; file++)
                        {
                            var index = directory * ManyFilesPerDirectory + file;
                            var offset = (int)((long)index * ManyFileBytes % (payload.Length - ManyFileBytes));
                            File.WriteAllBytes(Path.Combine(target, FormattableString.Invariant($"file-{file:000}.bin")),
                                payload.Slice(offset, ManyFileBytes).ToArray());
                        }
                    }

                    PinTimes(path);
                    return new Corpus(name, path, (long)ManyFileBytes * ManyDirectoryCount * ManyFilesPerDirectory,
                        ManyDirectoryCount * ManyFilesPerDirectory);
                }

            case "large":
                {
                    Directory.CreateDirectory(path);
                    File.WriteAllBytes(Path.Combine(path, "large.bin"),
                        BenchCorpus.Bytes(PayloadKind.Executable, LargeFileMebibytes).ToArray());
                    PinTimes(path);
                    return new Corpus(name, path, LargeFileMebibytes * Mebibyte, 1);
                }

            default:
                throw new InvalidOperationException(
                    $"Unknown corpus '{name}'. Known: mixed, many, large.");
        }
    }

    private static Sample Measure(string source, string imagePath, Action<string, string> build, int workers,
        int warmups, int repeats)
    {
        var previous = FirmwareParallelism.Workers;
        FirmwareParallelism.Workers = workers;
        try
        {
            for (var warmup = 0; warmup < warmups; warmup++)
            {
                build(source, imagePath);
            }

            var walls = new double[repeats];
            var cpus = new double[repeats];
            var allocated = 0L;
            var gen2 = 0;
            for (var repeat = 0; repeat < repeats; repeat++)
            {
                var process = Process.GetCurrentProcess();
                process.Refresh();
                var cpuStart = process.TotalProcessorTime;
                var allocatedStart = GC.GetTotalAllocatedBytes(precise: true);
                var gen2Start = GC.CollectionCount(2);
                var clock = Stopwatch.StartNew();
                build(source, imagePath);
                clock.Stop();
                process.Refresh();
                walls[repeat] = clock.Elapsed.TotalMilliseconds;
                cpus[repeat] = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
                allocated = Math.Max(allocated, GC.GetTotalAllocatedBytes(precise: true) - allocatedStart);
                gen2 = Math.Max(gen2, GC.CollectionCount(2) - gen2Start);
            }

            Array.Sort(walls);
            Array.Sort(cpus);
            var image = new FileInfo(imagePath);
            using var stream = File.OpenRead(imagePath);
            var sha = Convert.ToHexString(Sha256.ComputeHash(stream));
            return new Sample(walls[walls.Length / 2], walls[0], cpus[cpus.Length / 2], allocated, gen2,
                image.Length, sha);
        }
        finally
        {
            FirmwareParallelism.Workers = previous;
        }
    }

    private static void PrintTable(IReadOnlyList<Row> rows)
    {
        var baselines = rows
            .GroupBy(static row => (row.Case, row.Corpus))
            .ToDictionary(static group => group.Key, static group => group
                .OrderBy(static row => row.Workers)
                .First().WallMedianMs);
        Console.WriteLine();
        Console.WriteLine("| case | corpus | workers | wall ms | speedup | cpu/wall | MiB/s | image MiB | alloc MiB | gen2 |");
        Console.WriteLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows.OrderBy(static row => row.Case, StringComparer.Ordinal)
                     .ThenBy(static row => row.Corpus, StringComparer.Ordinal)
                     .ThenBy(static row => row.Workers))
        {
            var baseline = baselines[(row.Case, row.Corpus)];
            var speedup = row.WallMedianMs > 0 ? baseline / row.WallMedianMs : 0;
            var cpuPerWall = row.WallMedianMs > 0 ? row.CpuMedianMs / row.WallMedianMs : 0;
            var throughput = row.WallMedianMs > 0
                ? row.PayloadBytes / (double)Mebibyte / (row.WallMedianMs / 1000.0)
                : 0;
            Console.WriteLine(FormattableString.Invariant(
                $"| {row.Case} | {row.Corpus} | {row.Workers} | {row.WallMedianMs:F1} | {speedup:F2}x | {cpuPerWall:F2} | {throughput:F1} | {row.ImageMebibytes:F2} | {row.AllocatedMebibytes:F1} | {row.Gen2} |"));
        }
    }

    private static void WriteMachineNote(string outputDirectory)
    {
        var path = Path.Combine(outputDirectory, MachineFileName);
        if (File.Exists(path))
        {
            return;
        }

        var text = new StringBuilder();
        text.AppendLine("machine    " + Environment.MachineName);
        text.AppendLine("os         " + System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        text.AppendLine("runtime    " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        text.AppendLine("arch       " + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
        text.AppendLine("logical    " + Environment.ProcessorCount);
        text.AppendLine("physical   " + FirmwareParallelism.DefaultWorkers);
        text.AppendLine("server gc  " + System.Runtime.GCSettings.IsServerGC);
        text.AppendLine("latency    " + System.Runtime.GCSettings.LatencyMode);
        File.WriteAllText(path, text.ToString(), Utf8NoBom);
    }

    private static void AppendRow(string csvPath, Row row)
    {
        var builder = new StringBuilder();
        if (!File.Exists(csvPath))
        {
            builder.AppendLine("run,case,corpus,payload_mib,workers,repeats,wall_median_ms,wall_min_ms,cpu_median_ms,image_mib,alloc_mib,gen2,sha256,sha_stable");
        }

        builder.AppendLine(row.ToCsv());
        File.AppendAllText(csvPath, builder.ToString(), Utf8NoBom);
    }

    private static void PinTimes(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, PinnedTimeUtc);
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(static path => path.Length)
                     .Append(root))
        {
            Directory.SetLastWriteTimeUtc(directory, PinnedTimeUtc);
        }
    }

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string? Value(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static string[] ParseList(string? value, string[] fallback)
        => value is null
            ? fallback
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int[] ParseInts(string? value, int[] fallback)
        => value is null
            ? fallback
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static item => int.Parse(item, CultureInfo.InvariantCulture))
                .ToArray();

    private static int ParseInt(string? value, int fallback)
        => value is null ? fallback : int.Parse(value, CultureInfo.InvariantCulture);
}