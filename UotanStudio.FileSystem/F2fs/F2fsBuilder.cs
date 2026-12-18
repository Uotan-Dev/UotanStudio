using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.F2fs;

/// <summary>
/// Builds F2FS images through the format and tree-loading planners: every overload publishes exactly what the planners assemble.
/// <para>经格式化与目录树装载规划器构建 F2FS 镜像：每个重载发布的正是规划器装配出的镜像。</para>
/// </summary>
public sealed class F2fsBuilder
{
    /// <summary>Builds an F2FS image from sourceDirectory and returns it as a byte array.
    /// <para>从 sourceDirectory 构建 F2FS 镜像并以字节数组返回。</para></summary>
    /// <param name="sourceDirectory">Source directory tree whose files, directories and symlinks are embedded.</param>
    /// <param name="options">Build options; <see langword="null"/> applies the Android defaults.</param>
    /// <returns>The complete F2FS image bytes.</returns>
    [Obsolete("Loads the entire image into memory. Use Build(sourceDirectory, outputPath) or Build(sourceDirectory, Stream) instead.")]
    public static byte[] Build(string sourceDirectory, F2fsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        var temporaryPath = Path.Combine(PathRoots.TempRoot, $"uotan-f2fs-{Guid.NewGuid():N}.tmp");
        try
        {
            Build(sourceDirectory, temporaryPath, options);
            using var image = new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (image.Length > Array.MaxLength)
            {
                throw new InvalidOperationException($"Image size {image.Length} exceeds the maximum byte-array length.");
            }

            var result = new byte[(int)image.Length];
            image.ReadExactly(result);
            return result;
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    /// <summary>Builds an F2FS image from sourceDirectory and atomically writes it to outputPath.
    /// <para>从 sourceDirectory 构建 F2FS 镜像并原子写入 outputPath。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed.</param>
    /// <param name="outputPath">Destination image path; replaced only after the temporary file is fully written and flushed.</param>
    /// <param name="options">Build options; <see langword="null"/> applies the Android defaults.</param>
    public static void Build(string sourceDirectory, string outputPath, F2fsOptions? options = null)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        var effective = options ?? new F2fsOptions();
        effective.Validate();
        F2fsPlannerImageBuilder.Build(sourceDirectory, outputPath, effective, progress: null);
    }

    /// <summary>Managed F2FS build path with byte progress for the payload stage.
    /// <para>带负载阶段字节进度的托管 F2FS 构建路径。</para></summary>
    internal static void BuildWithProgress(string sourceDirectory, string outputPath, F2fsOptions? options,
        IProgress<(long Processed, long Total)>? progress)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        var effective = options ?? new F2fsOptions();
        effective.Validate();
        F2fsPlannerImageBuilder.Build(sourceDirectory, outputPath, effective, progress);
    }

    /// <summary>Builds an F2FS image from sourceDirectory and atomically writes it to outputPath.
    /// <para>从 sourceDirectory 构建 F2FS 镜像并原子写入 outputPath。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed.</param>
    /// <param name="outputPath">Destination image path.</param>
    /// <param name="options">Build options; <see langword="null"/> applies the Android defaults.</param>
    /// <returns>A task that completes once the image has been published.</returns>
    public static Task BuildAsync(string sourceDirectory, string outputPath, F2fsOptions? options = null)
    {
        Build(sourceDirectory, outputPath, options);
        return Task.CompletedTask;
    }

    /// <summary>Builds an F2FS image from sourceDirectory starting at the output stream's current position.
    /// <para>从 sourceDirectory 构建 F2FS 镜像并从输出流当前 Position 写入。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed.</param>
    /// <param name="output">Writable destination stream; the image is written from the current position.</param>
    /// <param name="options">Build options; <see langword="null"/> applies the Android defaults.</param>
    public static void Build(string sourceDirectory, Stream output, F2fsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        var effective = options ?? new F2fsOptions();
        effective.Validate();
        F2fsPlannerImageBuilder.Build(sourceDirectory, output, effective);
    }
}