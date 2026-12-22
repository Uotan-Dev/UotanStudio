using UotanStudio.Core.IO;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Atomically writes the planner block store to the final image file.
/// <para>把规划器块存储原子写入最终镜像文件。</para></summary>
internal static class Ext4PlannerImageWriter
{
    internal static void WriteImage(Ext4PlannerFileSystem fs, string outputPath, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("The output directory does not exist.");
        }
        var totalBytes = checked(fs.BlocksCount * fs.BlockSize);
        var tempPath = Path.Combine(directory, Path.GetFileName(fullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan))
            {
                stream.SetLength(totalBytes);
                var blocks = new List<long>();
                foreach (var entry in fs.EnumerateWrittenBlocks())
                {
                    blocks.Add(entry.Key);
                }
                blocks.Sort();
                var index = 0;
                foreach (var block in blocks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (block < 0 || block >= fs.BlocksCount)
                    {
                        throw new InvalidOperationException("A written block lies outside the filesystem.");
                    }
                    var data = fs.DirectReadBlock(block);
                    stream.Seek(block * fs.BlockSize, SeekOrigin.Begin);
                    stream.Write(data, 0, data.Length);
                    index++;
                    if ((index & 0xFF) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }
                stream.Flush(true);
            }
            AtomicPublish.Publish(tempPath, fullPath);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            throw;
        }
    }
}