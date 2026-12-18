using System.Buffers.Binary;
using UotanStudio.Core;
using UotanStudio.Core.IO;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceReadHandle : IDisposable
{
    private readonly IDisposable owner;

    internal Ext4MaintenanceReadHandle(Stream stream, IDisposable owner)
    {
        Stream = stream;
        this.owner = owner;
    }

    internal Stream Stream { get; }

    public void Dispose() => owner.Dispose();
}

internal static class Ext4MaintenanceImageSource
{
    internal static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.GetFullPath(path);
    }

    internal static bool IsSparseImage(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        if (stream.Length < 4)
        {
            return false;
        }

        Span<byte> magic = stackalloc byte[4];
        stream.ReadExactly(magic);
        return BinaryPrimitives.ReadUInt32LittleEndian(magic) == BlockImageMagic.SparseHeaderMagic;
    }

    internal static Ext4MaintenanceReadHandle OpenReadable(string path)
    {
        var fullPath = NormalizePath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Image file not found: '{fullPath}'.", fullPath);
        }

        if (IsSparseImage(fullPath))
        {
            var view = SparseContainerAccess.Resolve().OpenLogicalView(fullPath);
            return new Ext4MaintenanceReadHandle(view.Logical, view);
        }

        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        return new Ext4MaintenanceReadHandle(stream, stream);
    }

    internal static string StageRawCopy(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var source = NormalizePath(inputPath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"Image file not found: '{source}'.", source);
        }

        var destination = NormalizePath(outputPath);
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException("The output path must have a parent directory.", nameof(outputPath));
        }

        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsSparseImage(source))
            {
                SparseContainerAccess.Resolve().ConvertSparseToRaw([source], temporary, cancellationToken);
            }
            else
            {
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
                using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan);
                input.CopyTo(output, 65536);
                output.Flush(true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return temporary;
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    internal static void Publish(string stagedPath, string destinationPath)
        => AtomicPublish.Publish(stagedPath, NormalizePath(destinationPath));

    internal static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}