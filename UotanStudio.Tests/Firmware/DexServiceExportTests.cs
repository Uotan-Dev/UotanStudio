using System.IO.Compression;
using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Models;
using UotanStudio.Services.Firmware;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// DexService directory export tests: per-class file count and naming, container entry isolation,
/// cancellation, atomic publish and input/output rejection, all built from programmatic DEX images under
/// the host temporary directory.
/// <para>DexService 目录导出测试：按类文件数量与命名、容器条目隔离、取消、原子发布以及输入输出拒绝，
/// 全部基于主机临时目录下程序化构造的 DEX 镜像。</para>
/// </summary>
public sealed class DexServiceExportTests : IDisposable
{
    private readonly string _root;
    private readonly DexService _service = DexService.Instance;

    public DexServiceExportTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "DexServiceExportTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task DecompileClassesAsync_ProgrammaticDex_WritesOneFilePerClass()
    {
        var dexPath = Path.Combine(_root, "sample.dex");
        CreateDex(
            "Lcom/example/Alpha;",
            "Lcom/example/Beta;",
            "Lcom/other/Alpha;",
            "Lcom/example/Outer$Inner;").Write(dexPath);

        var outputDirectory = Path.Combine(_root, "classes-out");
        Directory.CreateDirectory(outputDirectory);
        var alphaFile = Path.Combine(outputDirectory, "com.example.Alpha.java");
        await File.WriteAllTextAsync(alphaFile, "stale", TestContext.Current.CancellationToken);

        var result = await _service.DecompileClassesAsync(
            dexPath, outputDirectory, ct: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(4, result.Entries.Count);
        string[] expected =
        [
            "com.example.Alpha.java",
            "com.example.Beta.java",
            "com.example.Outer$Inner.java",
            "com.other.Alpha.java",
        ];
        Assert.Equal(expected, Directory.GetFiles(outputDirectory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.All(result.Entries, entry => Assert.True(File.Exists(entry), entry));
        Assert.Contains("class Alpha", await File.ReadAllTextAsync(alphaFile, TestContext.Current.CancellationToken));
        Assert.Contains("class Outer$Inner", await File.ReadAllTextAsync(
            Path.Combine(outputDirectory, "com.example.Outer$Inner.java"), TestContext.Current.CancellationToken));
        Assert.Contains("4/4", result.Summary);
        Assert.DoesNotContain("failedClasses", result.Metadata.Keys);
    }

    [Fact]
    public async Task DecompileDexAsync_ContainerEntries_DefaultFileNamesDoNotOverwrite()
    {
        var jarPath = Path.Combine(_root, "sample.jar");
        WriteContainer(
            jarPath,
            ("classes.dex", CreateDex("Lcom/example/First;").ToArray()),
            ("classes2.dex", CreateDex("Lcom/example/Second;").ToArray()));

        var first = await _service.DecompileDexAsync(
            jarPath, null, "classes.dex", ct: TestContext.Current.CancellationToken);
        var second = await _service.DecompileDexAsync(
            jarPath, null, "classes2.dex", ct: TestContext.Current.CancellationToken);

        Assert.True(first.Success, first.Summary);
        Assert.True(second.Success, second.Summary);
        var firstPath = Path.Combine(_root, "sample-classes.java");
        var secondPath = Path.Combine(_root, "sample-classes2.java");
        Assert.Equal(firstPath, first.Entries[0]);
        Assert.Equal(secondPath, second.Entries[0]);
        Assert.Contains("class First", await File.ReadAllTextAsync(firstPath, TestContext.Current.CancellationToken));
        Assert.Contains("class Second", await File.ReadAllTextAsync(secondPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DecompileContainerClassesAsync_EntriesWithSameClass_WritesSeparateSubdirectories()
    {
        var jarPath = Path.Combine(_root, "batch.jar");
        WriteContainer(
            jarPath,
            ("classes.dex", CreateDex("Lcom/example/Same;").ToArray()),
            ("classes2.dex", CreateDex("Lcom/example/Same;", "Lcom/example/Extra;").ToArray()));

        var frames = new List<DexDecompileProgress>();
        var progress = new InlineProgress<DexDecompileProgress>(frames.Add);
        var outputDirectory = Path.Combine(_root, "batch-out");

        var result = await _service.DecompileContainerClassesAsync(
            jarPath, outputDirectory, progress: progress, ct: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(3, result.Entries.Count);
        var firstEntryFile = Path.Combine(outputDirectory, "classes", "com.example.Same.java");
        var secondEntryFile = Path.Combine(outputDirectory, "classes2", "com.example.Same.java");
        Assert.True(File.Exists(firstEntryFile), firstEntryFile);
        Assert.True(File.Exists(secondEntryFile), secondEntryFile);
        Assert.True(File.Exists(Path.Combine(outputDirectory, "classes2", "com.example.Extra.java")));
        Assert.Contains("class Same", await File.ReadAllTextAsync(firstEntryFile, TestContext.Current.CancellationToken));
        Assert.Equal(2, frames.Count(frame => frame.Phase == DexDecompilePhase.EntryStarted));
        Assert.Contains(frames, frame => frame.Entry == "classes2.dex" && frame.Completed == 2 && frame.Total == 2);
        Assert.DoesNotContain("failedClasses", result.Metadata.Keys);
    }

    [Fact]
    public async Task DecompileContainerClassesAsync_DamagedEntry_RecordsFailureAndContinues()
    {
        var jarPath = Path.Combine(_root, "damaged.jar");
        WriteContainer(
            jarPath,
            ("classes.dex", CreateDex("Lcom/example/Ok;").ToArray()),
            ("classes2.dex", "not a dex"u8.ToArray()));

        var result = await _service.DecompileContainerClassesAsync(
            jarPath, Path.Combine(_root, "damaged-out"), ct: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Single(result.Entries);
        Assert.True(result.Metadata.TryGetValue("failedEntries", out var failedEntries));
        Assert.Contains("classes2.dex", failedEntries);
        Assert.True(File.Exists(Path.Combine(_root, "damaged-out", "classes", "com.example.Ok.java")));
    }

    [Fact]
    public async Task DecompileClassesAsync_CancelledToken_ThrowsOperationCanceled()
    {
        var dexPath = Path.Combine(_root, "cancelled.dex");
        CreateDex("Lcom/example/Alpha;").Write(dexPath);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _service.DecompileClassesAsync(dexPath, Path.Combine(_root, "cancelled-out"), ct: source.Token));
        Assert.False(Directory.Exists(Path.Combine(_root, "cancelled-out")));
    }

    [Fact]
    public async Task DecompileClassesAsync_FileWriteCollision_LeavesNoPartialOutput()
    {
        var dexPath = Path.Combine(_root, "collision.dex");
        CreateDex("Lcom/example/Alpha;", "Lcom/example/Beta;").Write(dexPath);
        var outputDirectory = Path.Combine(_root, "collision-out");
        Directory.CreateDirectory(outputDirectory);
        var blockedPath = Path.Combine(outputDirectory, "com.example.Alpha.java");
        Directory.CreateDirectory(blockedPath);

        var result = await _service.DecompileClassesAsync(
            dexPath, outputDirectory, ct: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Single(result.Entries);
        Assert.True(Directory.Exists(blockedPath));
        Assert.True(result.Metadata.TryGetValue("failedClasses", out var failedClasses));
        Assert.Contains("com.example.Alpha", failedClasses);
        Assert.Equal(2, Directory.GetFileSystemEntries(outputDirectory).Length);
        Assert.Single(Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public async Task DecompileDexAsync_OutputEqualsInput_ReturnsFailureWithoutWriting()
    {
        var dexPath = Path.Combine(_root, "identity.dex");
        CreateDex("Lcom/example/Alpha;").Write(dexPath);
        var before = await File.ReadAllBytesAsync(dexPath, TestContext.Current.CancellationToken);

        var result = await _service.DecompileDexAsync(
            dexPath, dexPath, ct: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("反编译输出必须不同于输入路径", result.Summary);
        Assert.Equal(before, await File.ReadAllBytesAsync(dexPath, TestContext.Current.CancellationToken));
        Assert.Empty(result.Entries);
    }

    private static DexFile CreateDex(params string[] classDescriptors)
    {
        var dex = new DexFile("035");
        dex.Strings.Add("Ljava/lang/Object;");
        dex.Types.Add("Ljava/lang/Object;");
        foreach (var descriptor in classDescriptors)
        {
            dex.Strings.Add(descriptor);
            var typeIndex = dex.Types.Count;
            dex.Types.Add(descriptor);
            dex.Classes.Add(new ClassDefinition
            {
                TypeIndex = typeIndex,
                AccessFlags = AccessFlags.Public,
                SuperclassIndex = 0
            });
        }

        return dex;
    }

    private static void WriteContainer(string path, params (string Name, byte[] Content)[] entries)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var output = entry.Open();
            output.Write(content);
        }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}