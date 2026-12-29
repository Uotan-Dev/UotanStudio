using System.Runtime.InteropServices;
using UotanStudio.DD.Drives;

namespace UotanStudio.DD.Writing.Unix;

internal sealed partial class UnixDiskWriteProbe : IDiskWriteProbe
{
    /// <inheritdoc />
    public bool IsElevated => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()
        ? geteuid() == 0
        : false;

    /// <inheritdoc />
    public Task<bool?> CanWriteAsync(FlashDrive drive, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(drive);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var stream = new FileStream(
                drive.DevicePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.None);
            return Task.FromResult<bool?>(true);
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult<bool?>(false);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return Task.FromResult<bool?>(null);
        }
    }

    [LibraryImport("libc", SetLastError = true)]
    private static partial uint geteuid();
}