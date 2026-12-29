using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Services.Flash;

internal sealed class MtkIoTNorPlan : IDisposable
{
    internal sealed record Step(string Name, long Offset, long Length, long PartitionSize, string Path, FileStream? Source);

    private readonly List<Step> _steps = [];
    internal IReadOnlyList<Step> Steps => _steps;

    private MtkIoTNorPlan() { }

    internal static MtkIoTNorPlan Prepare(MtkScatterPackageResolution package, ushort code,
        IReadOnlyList<MtkScatterPartition> selected, string? readDirectory)
    {
        if (!MtkChipCatalog.SupportsLegacyIoT(code) || !MtkScatterPackage.IsIoTNor(package.Storage)
            || selected.Count is 0 or > MtkScatterPackage.MaxPlanSteps
            || !string.Equals(package.Platform, $"MT{code:X4}", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The NOR layout, selected partitions or chip platform do not match the IoT target.");
        }

        var plan = new MtkIoTNorPlan();
        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in selected)
            {
                if (!MtkScatterPackage.IsIoTNorRegion(part) || !package.Storage.Partitions.Contains(part)
                    || part.Size > uint.MaxValue || part.PhysicalStartAddress > uint.MaxValue - part.Size
                    || string.IsNullOrWhiteSpace(part.Name) || part.Name.Length > 100
                    || !part.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
                    || !names.Add(part.Name))
                {
                    throw new InvalidDataException("The NOR extent is unsafe, ambiguous or outside the device address space.");
                }
                foreach (var other in package.Storage.Partitions)
                {
                    if (ReferenceEquals(part, other) || other.Storage != part.Storage || other.Size == 0)
                    {
                        continue;
                    }
                    var left = part.PhysicalStartAddress;
                    var right = other.PhysicalStartAddress;
                    if (left <= right ? right - left < part.Size : left - right < other.Size)
                    {
                        throw new InvalidDataException("Overlapping NOR partitions are not permitted.");
                    }
                }

                var offset = (long)part.PhysicalStartAddress;
                var size = (long)part.Size;
                if (readDirectory is not null)
                {
                    var path = Path.Combine(readDirectory, $"{offset:X8}_{part.Name}.bin");
                    if (!Directory.Exists(readDirectory) || File.Exists(path) || Directory.Exists(path))
                    {
                        throw new IOException("The NOR readback directory is missing or the output already exists.");
                    }
                    plan._steps.Add(new(part.Name, offset, size, size, path, null));
                    continue;
                }

                var row = package.Rows.Single(r => ReferenceEquals(r.Partition, part));
                if (!part.IsDownload || row.Length <= 0 || row.Length > size || offset % 512 != 0 || row.Length % 512 != 0
                    || Path.GetFileName(row.ImagePath) != part.FileName || part.FileName.Contains(':')
                    || (File.GetAttributes(row.ImagePath) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("IoT NOR writes require a local raw image within the partition and aligned to 512 bytes.");
                }
                var source = new FileStream(row.ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
                plan._steps.Add(new(part.Name, offset, row.Length, size, row.ImagePath, source));
                if (source.Length != row.Length || IsSparse(source))
                {
                    throw new InvalidDataException("The NOR image changed length or contains an Android sparse header.");
                }
            }
            return plan;
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    private static bool IsSparse(FileStream source)
    {
        Span<byte> header = stackalloc byte[4];
        source.ReadExactly(header);
        source.Position = 0;
        return BinaryPrimitives.ReadUInt32LittleEndian(header) == SparseFormat.SparseHeaderMagic;
    }

    internal void ValidateCapacity(long capacity)
    {
        if (capacity is <= 0 or > uint.MaxValue || _steps.Any(s => s.Offset > capacity - s.PartitionSize))
        {
            throw new InvalidDataException("The selected NOR partitions exceed the reported device capacity.");
        }
    }

    internal static async Task ExecuteStepAsync(MtkSession session, Step step, bool confirmed, bool verify,
        IProgress<long> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (step.Source is { } source)
        {
            if (!confirmed || source.Position != 0 || source.Length != step.Length)
            {
                throw new InvalidOperationException("The NOR write is unconfirmed or the source is no longer ready.");
            }
            var digest = verify ? await Sha256.ComputeHashAsync(source, token).ConfigureAwait(false) : null;
            source.Position = 0;
            await session.WriteLegacyIoTNorAsync(step.Offset, step.Length, source, confirmed, progress: progress,
                cancellationToken: token).ConfigureAwait(false);
            if (digest is not null)
            {
                using var sink = new HashingWriteStream(Stream.Null, leaveOpen: true);
                await session.ReadLegacyIoTNorAsync(step.Offset, step.Length, sink, cancellationToken: token).ConfigureAwait(false);
                if (sink.BytesWritten != step.Length || !digest.AsSpan().SequenceEqual(sink.GetHashAndReset()))
                {
                    throw new IOException("The IoT NOR readback differs from the source image.");
                }
            }
            return;
        }

        var temporary = step.Path + ".uotan-" + Guid.NewGuid().ToString("N");
        var staging = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        try
        {
            await using (staging.ConfigureAwait(false))
            {
                await session.ReadLegacyIoTNorAsync(step.Offset, step.Length, staging, progress: progress,
                    cancellationToken: token).ConfigureAwait(false);
                await staging.FlushAsync(token).ConfigureAwait(false);
                if (staging.Length != step.Length)
                {
                    throw new IOException("Incomplete IoT NOR readback.");
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, step.Path, overwrite: false);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var step in _steps)
        {
            step.Source?.Dispose();
        }
    }
}