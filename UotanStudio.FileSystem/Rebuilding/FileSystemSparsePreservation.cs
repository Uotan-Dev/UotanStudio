using UotanStudio.Core;
using UotanStudio.Core.Bridges;
using UotanStudio.Core.Repacking;

namespace UotanStudio.FileSystem.Rebuilding;

internal sealed class FileSystemSparsePreservation : ISparsePreservationBridge
{
    internal static FileSystemSparsePreservation Instance { get; } = new();

    /// <inheritdoc/>
    public Task<FirmwareOpResult> UnpackPreservedAsync(IReadonlyFormatHandler handler, string sourcePath,
        string outputDirectory, UnpackOptions? options, CancellationToken cancellationToken,
        Func<string, Task<FirmwareOpResult>> unpack)
        => FileSystemPreservation.UnpackAsync(handler, sourcePath, outputDirectory, options, cancellationToken, unpack);

    /// <inheritdoc/>
    public void ConfigurePreservedMetadata(RepackMetadata metadata, string sourcePath, string outputDirectory)
        => FileSystemRepackMetadata.Configure(metadata, sourcePath, outputDirectory, sparse: true);

    /// <inheritdoc/>
    public Task CapturePreservedMetadataAsync(RepackMetadata metadata, string sourcePath, string outputDirectory,
        string metadataDirectory, CancellationToken cancellationToken)
        => FileSystemRepackMetadata.CaptureAsync(metadata, sourcePath, outputDirectory, metadataDirectory,
            cancellationToken, sparse: true);

    /// <inheritdoc/>
    public bool TryRestorePreserved(string inputDirectory, string outputPath, string format,
        CancellationToken cancellationToken, Action<IReadOnlyDictionary<string, string>>? rebuildReport)
        => FileSystemPreservation.TryRestore(inputDirectory, outputPath, format, cancellationToken, rebuildReport);
}