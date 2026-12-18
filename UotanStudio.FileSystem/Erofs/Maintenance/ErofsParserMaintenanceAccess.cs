using UotanStudio.FileSystem.Erofs.Parser;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal static class ErofsParserMaintenanceAccess
{
    internal static byte[]? GetMetaboxBytes(ErofsParser parser) => parser.MetaboxBytesForMaintenance;

    internal static bool TryReadPackedRange(ErofsParser parser, long offset, long length, Span<byte> destination)
    {
        if (length < 0 || length > destination.Length)
        {
            return false;
        }

        if (length == 0)
        {
            return true;
        }

        if (length > int.MaxValue)
        {
            return false;
        }

        using var buffer = new MemoryStream((int)length);
        parser.WritePackedInodeRangeForMaintenance(offset, length, buffer);
        if (buffer.Length != length)
        {
            return false;
        }

        buffer.Position = 0;
        buffer.ReadExactly(destination[..(int)length]);
        return true;
    }

    internal static void ReadInodeData(ErofsParser parser, ulong nid, Stream output)
        => parser.ReadInodeDataForMaintenance(nid, output);
}