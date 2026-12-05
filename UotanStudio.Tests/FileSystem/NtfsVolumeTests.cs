using DiscUtils;
using DiscUtils.Ntfs;
using UotanStudio.FileSystem.Ntfs;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.FileSystem;

public sealed class NtfsVolumeTests
{
    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void Open_WritableImage_CreatesAndReadsDriverStoreFile(int sectorSize)
    {
        using var temporary = new TempDirectory();
        var imagePath = Path.Combine(temporary.Path, $"ntfs-{sectorSize}.img");
        const long imageBytes = 128L * 1024 * 1024;
        var geometry = Geometry.FromCapacity(imageBytes, sectorSize);
        var sectorCount = imageBytes / sectorSize;
        byte[] expected = "managed-ntfs-roundtrip"u8.ToArray();

        using (var image = new FileStream(imagePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            image.SetLength(imageBytes);
            using var formatted = NtfsFileSystem.Format(image, "UOTAN_TEST", geometry, 0, sectorCount);
        }

        using (var image = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var volume = NtfsVolume.Open(image))
        {
            Assert.True(volume.CanWrite);
            volume.CreateDirectory("/Windows/System32/DriverStore/FileRepository/test_driver");
            using var output = volume.OpenFile("/Windows/System32/DriverStore/FileRepository/test_driver/test.inf", FileMode.Create, FileAccess.Write);
            output.Write(expected);
        }

        using (var image = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var volume = NtfsVolume.Open(image))
        using (var input = volume.OpenFile("/Windows/System32/DriverStore/FileRepository/test_driver/test.inf", FileMode.Open, FileAccess.Read))
        using (var copy = new MemoryStream())
        {
            input.CopyTo(copy);
            Assert.Equal(expected, copy.ToArray());
        }
    }

    [Fact]
    public void Open_NonNtfsStream_RejectsInput()
    {
        using var stream = new MemoryStream(new byte[8192], writable: true);
        Assert.Throws<InvalidDataException>(() => NtfsVolume.Open(stream, leaveOpen: true));
    }
}
