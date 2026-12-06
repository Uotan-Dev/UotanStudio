namespace UotanStudio.WindowsImage.Cbs;

internal enum CbsJournalRecordKind : byte
{
    FileCopy = 1,
    RegistryValue = 2,
    ServiceValue = 3,
    ServiceKeyCreated = 4,
}

internal sealed record CbsJournalRecord(
    CbsJournalRecordKind Kind,
    string Path,
    string? KeyOrBackup,
    string? ValueName,
    int ValueType,
    byte[]? Data,
    bool Existed);

internal sealed record CbsJournalHeader(string Description, IReadOnlyList<string> Roots);

internal static class CbsJournal
{
    private const int Version = 1;
    private const int MaximumRoots = 32;
    private const int MaximumRecords = 100000;

    internal static void WriteHeader(Stream stream, CbsJournalHeader header)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(header);
        stream.WriteByte((byte)'C');
        stream.WriteByte((byte)'B');
        stream.WriteByte((byte)'S');
        stream.WriteByte((byte)'J');
        CbsBinaryIo.WriteInt32(stream, Version);
        CbsBinaryIo.WriteString(stream, header.Description);
        if (header.Roots.Count is < 1 or > MaximumRoots)
        {
            throw new InvalidDataException("A CBS journal has an invalid number of roots.");
        }

        CbsBinaryIo.WriteInt32(stream, header.Roots.Count);
        foreach (var root in header.Roots)
        {
            CbsBinaryIo.WriteString(stream, root);
        }
    }

    internal static void WriteRecord(Stream stream, CbsJournalRecord record)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(record);
        stream.WriteByte((byte)record.Kind);
        CbsBinaryIo.WriteString(stream, record.Path);
        CbsBinaryIo.WriteString(stream, record.KeyOrBackup);
        CbsBinaryIo.WriteString(stream, record.ValueName);
        CbsBinaryIo.WriteInt32(stream, record.ValueType);
        CbsBinaryIo.WriteBlob(stream, record.Data);
        stream.WriteByte(record.Existed ? (byte)1 : (byte)0);
    }

    internal static (CbsJournalHeader Header, List<CbsJournalRecord> Records) Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var magic = CbsBinaryIo.ReadExactly(stream, 4);
        if (magic[0] != (byte)'C' || magic[1] != (byte)'B' || magic[2] != (byte)'S' || magic[3] != (byte)'J')
        {
            throw new InvalidDataException("The CBS journal header is invalid.");
        }

        if (CbsBinaryIo.ReadInt32(stream) != Version)
        {
            throw new InvalidDataException("The CBS journal version is unsupported.");
        }

        var description = CbsBinaryIo.ReadString(stream) ?? string.Empty;
        var rootCount = CbsBinaryIo.ReadInt32(stream);
        if (rootCount is < 1 or > MaximumRoots)
        {
            throw new InvalidDataException("A CBS journal has an invalid number of roots.");
        }

        var roots = new List<string>(rootCount);
        for (var i = 0; i < rootCount; i++)
        {
            roots.Add(CbsBinaryIo.ReadString(stream) ?? throw new InvalidDataException("A CBS journal root is invalid."));
        }

        var records = new List<CbsJournalRecord>();
        while (stream.Position < stream.Length)
        {
            if (records.Count >= MaximumRecords)
            {
                throw new InvalidDataException("A CBS journal has too many records.");
            }

            var kind = (CbsJournalRecordKind)CbsBinaryIo.ReadByte(stream);
            if (!Enum.IsDefined(kind))
            {
                throw new InvalidDataException("A CBS journal record kind is unknown.");
            }

            var path = CbsBinaryIo.ReadString(stream) ?? throw new InvalidDataException("A CBS journal record path is invalid.");
            var keyOrBackup = CbsBinaryIo.ReadString(stream);
            var valueName = CbsBinaryIo.ReadString(stream);
            var valueType = CbsBinaryIo.ReadInt32(stream);
            var data = CbsBinaryIo.ReadBlob(stream);
            var existed = CbsBinaryIo.ReadByte(stream) == 1;
            records.Add(new CbsJournalRecord(kind, path, keyOrBackup, valueName, valueType, data, existed));
        }

        return (new CbsJournalHeader(description, roots), records);
    }
}