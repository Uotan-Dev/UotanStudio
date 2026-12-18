using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Maintenance;
using UotanStudio.FileSystem.F2fs.Models;

namespace UotanStudio.Tests.Firmware;

internal static class F2fsMaintenanceFixture
{
    public const long FixedBuildTime = 1_700_000_000L;

    public static readonly Guid FixedUuid = Guid.Parse("12345678-1234-5678-9abc-def012345678");

    public const int BlockSize = 4096;

    public static void CreateTree(string root, bool withCompressible = false)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "hello.txt"), "hello f2fs maintenance", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(root, "blob.bin"), [0, 1, 2, 254, 255, 128, 127, 16, 32, 48]);
        var sub = Path.Combine(root, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "inner.txt"), "inner content", new UTF8Encoding(false));
        var payload = new byte[9000];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 31 + 7);
        }

        File.WriteAllBytes(Path.Combine(root, "large.bin"), payload);
        if (withCompressible)
        {
            var compressible = new byte[64 * 1024];
            Array.Fill(compressible, (byte)'A');
            File.WriteAllBytes(Path.Combine(root, "compressible.txt"), compressible);
        }
    }

    public static void Build(string sourceRoot, string imagePath, long? imageSizeBytes = null, bool compression = false,
        bool readOnly = false)
    {
        F2fsBuilder.Build(sourceRoot, imagePath, new F2fsOptions
        {
            BuildTime = FixedBuildTime,
            Uuid = FixedUuid,
            VolumeName = "maint",
            ImageSizeBytes = imageSizeBytes,
            EnableCompression = compression,
            ReadOnly = readOnly,
        });
    }

    public static byte[] ReadImage(string path) => File.ReadAllBytes(path);

    public static void PatchImage(string path, Action<byte[]> patch)
    {
        var bytes = File.ReadAllBytes(path);
        patch(bytes);
        File.WriteAllBytes(path, bytes);
    }

    public static F2fsSuperblock ReadSuperblock(byte[] image) => F2fsSuperblock.FromBytes(image.AsSpan(1024));

    public static uint ReadUInt32(byte[] data, long offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)offset));

    public static ushort ReadUInt16(byte[] data, long offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((int)offset));

    public static ulong ReadUInt64(byte[] data, long offset) => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan((int)offset));

    public static void WriteUInt32(byte[] data, long offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan((int)offset), value);

    public static void WriteUInt16(byte[] data, long offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan((int)offset), value);

    public static void WriteUInt64(byte[] data, long offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan((int)offset), value);

    public static byte[] ReadBlock(byte[] image, uint block)
    {
        var result = new byte[BlockSize];
        Array.Copy(image, checked((long)block * BlockSize), result, 0, BlockSize);
        return result;
    }

    public static void WriteBlock(byte[] image, uint block, byte[] data)
        => Array.Copy(data, 0, image, checked((long)block * BlockSize), BlockSize);

    public static F2fsMaintenanceVolume OpenVolume(byte[] image, out F2fsIssueCollector issues, out MemoryStream stream)
    {
        issues = new F2fsIssueCollector();
        stream = new MemoryStream(image, writable: false);
        return F2fsMaintenanceVolume.Open(stream, writable: false, issues);
    }

    public static uint GetInodeBlock(byte[] image, uint ino)
    {
        var volume = OpenVolume(image, out _, out var stream);
        try
        {
            if (!volume.TryReadNatEntry(ino, out var nat))
            {
                throw new InvalidOperationException($"No NAT entry for inode {ino}.");
            }

            return nat.BlockAddress;
        }
        finally
        {
            stream.Dispose();
        }
    }

    public static F2fsInode ReadInode(byte[] image, uint ino)
    {
        var page = ReadBlock(image, GetInodeBlock(image, ino));
        var sb = ReadSuperblock(image);
        return F2fsInode.FromBytes(page, (sb.Feature & 0x40) != 0);
    }

    public static byte[] ReadInodePage(byte[] image, uint ino) => ReadBlock(image, GetInodeBlock(image, ino));

    public static void WriteInodePage(byte[] image, uint ino, byte[] page) => WriteBlock(image, GetInodeBlock(image, ino), page);

    public static uint GetRootDirectoryBlock(byte[] image)
    {
        var rootIno = ReadSuperblock(image).RootIno;
        var inode = ReadInode(image, rootIno);
        var page = ReadInodePage(image, rootIno);
        var addressOffset = 360 + inode.ExtraIsizeWords * 4;
        return ReadUInt32(page, addressOffset);
    }

    public static DentryLocation FindDentry(byte[] block, string name)
    {
        const int slots = 214;
        const int entries = 30;
        const int namesBase = entries + slots * 11;
        for (var position = 0; position < slots; position++)
        {
            if ((block[position >> 3] & (1 << (position & 7))) == 0)
            {
                continue;
            }

            var dentryOffset = entries + position * 11;
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(dentryOffset + 8));
            if (nameLength == 0 || nameLength > 255)
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(block, namesBase + position * 8, nameLength);
            if (!string.Equals(text, name, StringComparison.Ordinal))
            {
                position += (nameLength + 7) / 8 - 1;
                continue;
            }

            return new DentryLocation(
                (uint)position,
                dentryOffset,
                namesBase + position * 8,
                BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(dentryOffset)),
                BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(dentryOffset + 4)),
                nameLength,
                block[dentryOffset + 10]);
        }

        throw new InvalidOperationException($"Directory entry '{name}' was not found.");
    }

    public static uint FindDentryInode(byte[] image, string name)
        => FindDentry(ReadBlock(image, GetRootDirectoryBlock(image)), name).Inode;

    public readonly record struct DentryLocation(uint Position, int DentryOffset, int NameOffset, uint Hash,
        uint Inode, ushort NameLength, byte FileType);

    public static byte[] ReadF2fsFile(string imagePath, string relativePath)
    {
        using var parser = new F2fsParser(imagePath);
        using var output = new MemoryStream();
        parser.ReadFile(relativePath, output);
        return output.ToArray();
    }

    public static IReadOnlyList<string> ListF2fsPaths(string imagePath)
    {
        using var parser = new F2fsParser(imagePath);
        return [.. parser.ListFiles().Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal)];
    }

    public static string Describe(IEnumerable<F2fsMaintenanceIssue> issues)
        => string.Join(" | ", issues.Select(static issue => $"{issue.Code}: {issue.Message}"));
}