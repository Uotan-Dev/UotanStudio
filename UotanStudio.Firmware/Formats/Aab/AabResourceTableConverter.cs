using System.Buffers.Binary;
using System.Text;
using UotanStudio.Firmware.Formats.Arsc;
using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Aab;

internal sealed record AabResourcePruneOptions
{
    internal int SdkVersion { get; init; }
    internal int DensityDpi { get; init; }
    internal IReadOnlyList<string> Languages { get; init; } = [];
}

internal sealed class AabResourceConversionResult
{
    internal byte[] ArscBytes { get; init; } = [];
    internal IReadOnlyCollection<string> ReferencedFiles { get; init; } = [];
    internal IReadOnlyCollection<string> ProtoXmlFiles { get; init; } = [];
}

/// <summary>Converts aapt2 proto resource tables from an Android App Bundle into binary ARSC with optional device pruning.</summary>
internal static class AabResourceTableConverter
{
    private const int MaximumPackages = 64;
    private const int MaximumTypes = 256;
    private const int MaximumEntries = 100_000;
    private const int MaximumConfigValues = 500_000;
    private const int MaximumComplexItems = 2_000_000;
    private const int ConfigSize = 64;
    private const uint AttrType = 0x01000000;
    private const uint AttrMin = 0x01000001;
    private const uint AttrMax = 0x01000002;
    private const uint AttrOther = 0x01000004;
    private const uint AttrZero = 0x01000005;
    private const uint AttrOne = 0x01000006;
    private const uint AttrTwo = 0x01000007;
    private const uint AttrFew = 0x01000008;
    private const uint AttrMany = 0x01000009;
    private const uint ConfigMcc = 0x0001;
    private const uint ConfigMnc = 0x0002;
    private const uint ConfigLocale = 0x0004;
    private const uint ConfigTouchscreen = 0x0008;
    private const uint ConfigKeyboard = 0x0010;
    private const uint ConfigKeyboardHidden = 0x0020;
    private const uint ConfigNavigation = 0x0040;
    private const uint ConfigOrientation = 0x0080;
    private const uint ConfigDensity = 0x0100;
    private const uint ConfigScreenSize = 0x0200;
    private const uint ConfigVersion = 0x0400;
    private const uint ConfigScreenLayout = 0x0800;
    private const uint ConfigUiMode = 0x1000;
    private const uint ConfigSmallestScreenSize = 0x2000;
    private const uint ConfigLayoutDir = 0x4000;
    private const uint ConfigScreenRound = 0x8000;
    private const uint ConfigColorMode = 0x10000;

    internal static AabResourceConversionResult Convert(ReadOnlySpan<byte> resourcesPb, AabResourcePruneOptions? prune, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (resourcesPb.Length == 0)
        {
            return new AabResourceConversionResult();
        }

        var packages = ParsePackages(resourcesPb, cancellationToken);
        var referencedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var protoXmlFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new ResourceTable();
        var keptAnyPackage = false;
        foreach (var package in packages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keptPackage = ConvertPackage(package, prune, output, referencedFiles, protoXmlFiles, cancellationToken);
            if (keptPackage)
            {
                keptAnyPackage = true;
            }
        }

        if (!keptAnyPackage)
        {
            return new AabResourceConversionResult
            {
                ReferencedFiles = referencedFiles.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray(),
                ProtoXmlFiles = protoXmlFiles.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray()
            };
        }

        return new AabResourceConversionResult
        {
            ArscBytes = ArscWriter.Write(output),
            ReferencedFiles = referencedFiles.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray(),
            ProtoXmlFiles = protoXmlFiles.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    private static List<ProtoPackage> ParsePackages(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var packages = new List<ProtoPackage>();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 2 && wire == 2)
            {
                if (packages.Count >= MaximumPackages)
                {
                    throw new InvalidDataException("AAB resource table exceeds the package limit.");
                }

                packages.Add(ParsePackage(reader.ReadBytes(), cancellationToken));
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return packages;
    }

    private static ProtoPackage ParsePackage(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var package = new ProtoPackage();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    package.Id = ReadPackageOrTypeId(reader.ReadBytes(), cancellationToken);
                    break;
                case 2 when wire == 2:
                    package.Name = reader.ReadString();
                    break;
                case 3 when wire == 2:
                    package.Types.Add(ParseType(reader.ReadBytes(), cancellationToken));
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return package;
    }

    private static byte ReadPackageOrTypeId(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        uint id = 0;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 0)
            {
                id = reader.ReadUInt32();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        if (id > byte.MaxValue)
        {
            throw new InvalidDataException("AAB resource package or type id exceeds 255.");
        }

        return (byte)id;
    }

    private static ProtoType ParseType(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var type = new ProtoType();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    type.Id = ReadPackageOrTypeId(reader.ReadBytes(), cancellationToken);
                    break;
                case 2 when wire == 2:
                    type.Name = reader.ReadString();
                    break;
                case 3 when wire == 2:
                    if (type.Entries.Count >= MaximumEntries)
                    {
                        throw new InvalidDataException("AAB resource type exceeds the entry limit.");
                    }

                    type.Entries.Add(ParseEntry(reader.ReadBytes(), cancellationToken));
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return type;
    }

    private static int ReadEntryId(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        uint id = 0;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 0)
            {
                id = reader.ReadUInt32();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        if (id > 0xffff)
        {
            throw new InvalidDataException("AAB resource entry id exceeds 65535.");
        }

        return (int)id;
    }

    private static ProtoEntry ParseEntry(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var entry = new ProtoEntry();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    entry.Id = ReadEntryId(reader.ReadBytes(), cancellationToken);
                    break;
                case 2 when wire == 2:
                    entry.Name = reader.ReadString();
                    break;
                case 6 when wire == 2:
                    if (entry.ConfigValues.Count >= 4096)
                    {
                        throw new InvalidDataException("AAB resource entry exceeds the configuration limit.");
                    }

                    entry.ConfigValues.Add(ParseConfigValue(reader.ReadBytes(), cancellationToken));
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return entry;
    }

    private static ProtoConfigValue ParseConfigValue(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var value = new ProtoConfigValue();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    value.Config = ParseConfiguration(reader.ReadBytes(), cancellationToken);
                    break;
                case 2 when wire == 2:
                    value.Value = ParseValue(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        value.Config ??= ConfigInfo.Default();
        return value;
    }

    private static ProtoValue ParseValue(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var value = new ProtoValue();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 4 when wire == 2:
                    value.Item = ParseItem(reader.ReadBytes(), cancellationToken);
                    break;
                case 5 when wire == 2:
                    value.Compound = ParseCompound(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return value;
    }

    private static ProtoCompound? ParseCompound(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        ProtoCompound? compound = null;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    compound = ParseAttribute(reader.ReadBytes(), cancellationToken);
                    break;
                case 2 when wire == 2:
                    compound = ParseStyle(reader.ReadBytes(), cancellationToken);
                    break;
                case 3 when wire == 2:
                    compound = new ProtoCompound(ProtoCompoundKind.Styleable);
                    reader.SkipField(wire);
                    break;
                case 4 when wire == 2:
                    compound = ParseArray(reader.ReadBytes(), cancellationToken);
                    break;
                case 5 when wire == 2:
                    compound = ParsePlural(reader.ReadBytes(), cancellationToken);
                    break;
                case 6 when wire == 2:
                    compound = new ProtoCompound(ProtoCompoundKind.Macro);
                    reader.SkipField(wire);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return compound;
    }

    private static ProtoCompound ParseAttribute(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var compound = new ProtoCompound(ProtoCompoundKind.Attribute);
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 0:
                    compound.FormatFlags = reader.ReadUInt32();
                    break;
                case 2 when wire == 0:
                    compound.MinInt = unchecked((int)reader.ReadVarint());
                    break;
                case 3 when wire == 0:
                    compound.MaxInt = unchecked((int)reader.ReadVarint());
                    break;
                case 4 when wire == 2:
                    compound.Symbols.Add(ParseAttributeSymbol(reader.ReadBytes(), cancellationToken));
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return compound;
    }

    private static ProtoAttributeSymbol ParseAttributeSymbol(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var symbol = new ProtoAttributeSymbol();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 3 when wire == 2:
                    symbol.NameId = ReadReferenceId(reader.ReadBytes(), cancellationToken);
                    break;
                case 4 when wire == 0:
                    symbol.Value = reader.ReadUInt32();
                    break;
                case 5 when wire == 0:
                    symbol.Type = reader.ReadUInt32();
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return symbol;
    }

    private static ProtoCompound ParseStyle(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var compound = new ProtoCompound(ProtoCompoundKind.Style);
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    compound.ParentId = ReadReferenceId(reader.ReadBytes(), cancellationToken);
                    break;
                case 3 when wire == 2:
                    compound.StyleEntries.Add(ParseStyleEntry(reader.ReadBytes(), cancellationToken));
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return compound;
    }

    private static ProtoStyleEntry ParseStyleEntry(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var entry = new ProtoStyleEntry();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 3 when wire == 2:
                    entry.KeyId = ReadReferenceId(reader.ReadBytes(), cancellationToken);
                    break;
                case 4 when wire == 2:
                    entry.Item = ParseItem(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return entry;
    }

    private static ProtoCompound ParseArray(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var compound = new ProtoCompound(ProtoCompoundKind.Array);
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                var item = ParseArrayElement(reader.ReadBytes(), cancellationToken);
                if (item is not null)
                {
                    compound.ArrayItems.Add(item);
                }
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return compound;
    }

    private static ProtoItem? ParseArrayElement(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        ProtoItem? item = null;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 3 && wire == 2)
            {
                item = ParseItem(reader.ReadBytes(), cancellationToken);
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return item;
    }

    private static ProtoCompound ParsePlural(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var compound = new ProtoCompound(ProtoCompoundKind.Plural);
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                var item = ParsePluralEntry(reader.ReadBytes(), cancellationToken);
                if (item is not null)
                {
                    compound.PluralEntries.Add(item.Value);
                }
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return compound;
    }

    private static (int Arity, ProtoItem Item)? ParsePluralEntry(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var arity = 0;
        ProtoItem? item = null;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 3 when wire == 0:
                    arity = (int)reader.ReadUInt32();
                    break;
                case 4 when wire == 2:
                    item = ParseItem(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return item is null ? null : (arity, item);
    }

    private static ProtoItem ParseItem(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var item = new ProtoItem();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    ParseReference(reader.ReadBytes(), item, cancellationToken);
                    break;
                case 2 when wire == 2:
                case 3 when wire == 2:
                case 4 when wire == 2:
                    item.Kind = ProtoItemKind.String;
                    item.StringValue = ReadFirstString(reader.ReadBytes(), cancellationToken);
                    break;
                case 5 when wire == 2:
                    ParseFileReference(reader.ReadBytes(), item, cancellationToken);
                    break;
                case 6 when wire == 2:
                    item.Kind = ProtoItemKind.Id;
                    item.IdValue = 0;
                    SkipMessage(reader.ReadBytes(), cancellationToken);
                    break;
                case 7 when wire == 2:
                    item.Kind = ProtoItemKind.Primitive;
                    item.Primitive = AabProtoPrimitive.Parse(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return item;
    }

    private static void ParseReference(ReadOnlySpan<byte> data, ProtoItem item, CancellationToken cancellationToken)
    {
        item.Kind = ProtoItemKind.Reference;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 0:
                    item.ReferenceType = reader.ReadUInt32();
                    break;
                case 2 when wire == 0:
                    item.ReferenceId = reader.ReadUInt32();
                    break;
                case 5 when wire == 0:
                    item.ReferenceDynamic = reader.ReadVarint() != 0;
                    break;
                case 5 when wire == 2:
                    item.ReferenceDynamic = ReadBooleanMessage(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }
    }

    private static void ParseFileReference(ReadOnlySpan<byte> data, ProtoItem item, CancellationToken cancellationToken)
    {
        item.Kind = ProtoItemKind.File;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    item.FilePath = NormalizeResourcePath(reader.ReadString());
                    break;
                case 2 when wire == 0:
                    item.FileType = reader.ReadUInt32();
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }
    }

    private static uint ReadReferenceId(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        uint id = 0;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 2 && wire == 0)
            {
                id = reader.ReadUInt32();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return id;
    }

    private static string ReadFirstString(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var value = string.Empty;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                value = reader.ReadString();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return value;
    }

    private static bool ReadBooleanMessage(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var result = false;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 0)
            {
                result = reader.ReadVarint() != 0;
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return result;
    }

    private static void SkipMessage(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out _, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader.SkipField(wire);
        }
    }

    private static ConfigInfo ParseConfiguration(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var config = new ConfigInfo();
        var bytes = config.Bytes;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 0:
                    WriteUInt16(bytes, 4, reader.ReadUInt32());
                    break;
                case 2 when wire == 0:
                    WriteUInt16(bytes, 6, reader.ReadUInt32());
                    break;
                case 3 when wire == 2:
                    ApplyLocale(bytes, reader.ReadString(), config);
                    break;
                case 4 when wire == 0:
                    bytes[28] = (byte)((bytes[28] & ~0x0c0) | (reader.ReadUInt32() switch { 1 => 0x040, 2 => 0x080, _ => 0 }));
                    break;
                case 5 when wire == 0:
                    WriteUInt16(bytes, 20, reader.ReadUInt32());
                    break;
                case 6 when wire == 0:
                    WriteUInt16(bytes, 22, reader.ReadUInt32());
                    break;
                case 7 when wire == 0:
                    WriteUInt16(bytes, 32, reader.ReadUInt32());
                    break;
                case 8 when wire == 0:
                    WriteUInt16(bytes, 34, reader.ReadUInt32());
                    break;
                case 9 when wire == 0:
                    WriteUInt16(bytes, 30, reader.ReadUInt32());
                    break;
                case 10 when wire == 0:
                    bytes[28] = (byte)((byte)(bytes[28] & 0xf0) | (byte)(reader.ReadUInt32() & 0x0f));
                    break;
                case 11 when wire == 0:
                    bytes[28] = (byte)((bytes[28] & 0xcf) | (reader.ReadUInt32() switch { 1 => 0x20, 2 => 0x10, _ => 0 }));
                    break;
                case 12 when wire == 0:
                    bytes[48] = (byte)((bytes[48] & 0xfc) | (reader.ReadUInt32() switch { 1 => 0x02, 2 => 0x01, _ => 0 }));
                    break;
                case 13 when wire == 0:
                    bytes[49] = (byte)((bytes[49] & 0xfc) | (reader.ReadUInt32() switch { 1 => 0x02, 2 => 0x01, _ => 0 }));
                    break;
                case 14 when wire == 0:
                    bytes[49] = (byte)((bytes[49] & 0xf3) | (reader.ReadUInt32() switch { 1 => 0x08, 2 => 0x04, _ => 0 }));
                    break;
                case 15 when wire == 0:
                    bytes[12] = (byte)(reader.ReadUInt32() & 0xff);
                    break;
                case 16 when wire == 0:
                    bytes[29] = (byte)((byte)(bytes[29] & 0xf0) | (byte)(reader.ReadUInt32() & 0x0f));
                    break;
                case 17 when wire == 0:
                    bytes[29] = (byte)((bytes[29] & 0xcf) | (reader.ReadUInt32() switch { 1 => 0x20, 2 => 0x10, _ => 0 }));
                    break;
                case 18 when wire == 0:
                    WriteUInt16(bytes, 14, reader.ReadUInt32());
                    break;
                case 19 when wire == 0:
                    bytes[13] = (byte)(reader.ReadUInt32() & 0xff);
                    break;
                case 20 when wire == 0:
                    bytes[18] = (byte)((byte)(bytes[18] & 0xfc) | (byte)(reader.ReadUInt32() & 0x03));
                    break;
                case 21 when wire == 0:
                    bytes[16] = (byte)(reader.ReadUInt32() & 0xff);
                    break;
                case 22 when wire == 0:
                    bytes[18] = (byte)((bytes[18] & 0xf3) | (reader.ReadUInt32() switch { 1 => 0x04, 2 => 0x08, _ => 0 }));
                    break;
                case 23 when wire == 0:
                    bytes[17] = (byte)(reader.ReadUInt32() & 0xff);
                    break;
                case 24 when wire == 0:
                    WriteUInt16(bytes, 24, reader.ReadUInt32());
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), ConfigSize);
        config.Density = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(14, 2));
        config.SdkVersion = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(24, 2));
        config.Flags = ComputeConfigFlags(config);
        return config;
    }

    private static uint ComputeConfigFlags(ConfigInfo config)
    {
        var bytes = config.Bytes;
        uint flags = 0;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4, 2)) != 0) flags |= ConfigMcc;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6, 2)) != 0) flags |= ConfigMnc;
        if (config.Language.Length > 0) flags |= ConfigLocale;
        if (bytes[12] != 0) flags |= ConfigOrientation;
        if (bytes[13] != 0) flags |= ConfigTouchscreen;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(14, 2)) != 0) flags |= ConfigDensity;
        if (bytes[16] != 0) flags |= ConfigKeyboard;
        if (bytes[17] != 0) flags |= ConfigNavigation;
        if ((bytes[18] & 0x0f) != 0) flags |= ConfigKeyboardHidden;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(20, 2)) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(22, 2)) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(32, 2)) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(34, 2)) != 0)
            flags |= ConfigScreenSize;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(24, 2)) != 0) flags |= ConfigVersion;
        if ((bytes[28] & 0x0f) != 0 || (bytes[28] & 0x30) != 0) flags |= ConfigScreenLayout;
        if ((bytes[28] & 0xc0) != 0) flags |= ConfigLayoutDir;
        if (bytes[29] != 0) flags |= ConfigUiMode;
        if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(30, 2)) != 0) flags |= ConfigSmallestScreenSize;
        if (bytes[48] != 0) flags |= ConfigScreenRound;
        if (bytes[49] != 0) flags |= ConfigColorMode;
        return flags;
    }

    private static void ApplyLocale(byte[] bytes, string locale, ConfigInfo config)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return;
        }

        var language = string.Empty;
        var region = string.Empty;
        var script = string.Empty;
        var variant = string.Empty;
        var text = locale.Trim().Replace('_', '-');
        if (text.StartsWith("b+", StringComparison.OrdinalIgnoreCase))
        {
            var parts = text[2..].Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) language = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var part = parts[i];
                if (script.Length == 0 && part.Length == 4 && part.All(char.IsLetter))
                {
                    script = part;
                }
                else if (region.Length == 0 && ((part.Length == 2 && part.All(char.IsLetter)) || (part.Length == 3 && part.All(char.IsDigit))))
                {
                    region = part;
                }
                else if (variant.Length == 0 && part.Length <= 8)
                {
                    variant = part;
                }
            }
        }
        else
        {
            var parts = text.Split('-', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) language = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.StartsWith('r') && part.Length is 3 or 4 && region.Length == 0)
                {
                    region = part[1..];
                }
                else if (script.Length == 0 && part.Length == 4 && part.All(char.IsLetter))
                {
                    script = part;
                }
                else if (region.Length == 0 && ((part.Length == 2 && part.All(char.IsLetter)) || (part.Length == 3 && part.All(char.IsDigit))))
                {
                    region = part;
                }
                else if (variant.Length == 0 && part.Length <= 8)
                {
                    variant = part;
                }
            }
        }

        language = language.ToLowerInvariant();
        region = region.ToUpperInvariant();
        if (language.Length > 0 && language.All(char.IsLetter) && language.Length is 2 or 3)
        {
            config.Language = language;
            PackLocale(code => (byte)code, bytes, 8, language, 'a');
        }

        if (region.Length > 0 && ((region.Length == 2 && region.All(char.IsLetter)) || (region.Length == 3 && region.All(char.IsDigit))))
        {
            PackLocale(code => (byte)code, bytes, 10, region, '0');
        }

        if (script.Length == 4)
        {
            var title = char.ToUpperInvariant(script[0]) + script[1..].ToLowerInvariant();
            var ascii = Encoding.ASCII.GetBytes(title);
            Array.Copy(ascii, 0, bytes, 36, 4);
        }

        if (variant.Length > 0 && variant.Length <= 8)
        {
            var ascii = Encoding.ASCII.GetBytes(variant);
            Array.Copy(ascii, 0, bytes, 40, ascii.Length);
        }
    }

    private static void PackLocale(Func<char, byte> encode, byte[] bytes, int offset, string value, char basis)
    {
        if (value.Length == 2)
        {
            bytes[offset] = encode(value[0]);
            bytes[offset + 1] = encode(value[1]);
            return;
        }

        var c0 = value[0] - basis;
        var c1 = value[1] - basis;
        var c2 = value[2] - basis;
        bytes[offset] = (byte)(0x80 | ((c2 & 0x1f) << 2) | ((c1 >> 3) & 0x03));
        bytes[offset + 1] = (byte)((c0 & 0x1f) | ((c1 & 0x07) << 5));
    }

    private static void WriteUInt16(byte[] bytes, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset, 2), (ushort)Math.Min(value, ushort.MaxValue));
    }

    private static bool ConvertPackage(ProtoPackage package, AabResourcePruneOptions? prune, ResourceTable output,
        HashSet<string> referencedFiles, HashSet<string> protoXmlFiles, CancellationToken cancellationToken)
    {
        var keptTypes = new List<(ProtoType Type, List<(ProtoEntry Entry, List<ProtoConfigValue> Configs)> Entries)>();
        var count = 0;
        foreach (var type in package.Types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type.Name.Equals("styleable", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var entries = new List<(ProtoEntry Entry, List<ProtoConfigValue> Configs)>();
            foreach (var entry in type.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var valid = new List<ProtoConfigValue>();
                foreach (var configValue in entry.ConfigValues)
                {
                    if (configValue.Value.Compound?.Kind == ProtoCompoundKind.Styleable
                        || configValue.Value.Compound?.Kind == ProtoCompoundKind.Macro)
                    {
                        continue;
                    }

                    valid.Add(configValue);
                }

                if (valid.Count == 0)
                {
                    continue;
                }

                var selected = prune is null ? valid : PruneConfigValues(valid, prune);
                if (selected.Count == 0)
                {
                    continue;
                }

                foreach (var configValue in selected)
                {
                    CollectFiles(configValue.Value, referencedFiles, protoXmlFiles);
                }

                entries.Add((entry, selected));
            }

            if (entries.Count > 0)
            {
                keptTypes.Add((type, entries));
                count += entries.Count;
                if (count > MaximumEntries)
                {
                    throw new InvalidDataException("AAB resource table exceeds the entry limit.");
                }
            }
        }

        if (keptTypes.Count == 0)
        {
            return false;
        }

        if (package.Id == 0 || package.Name.Length == 0)
        {
            throw new InvalidDataException("AAB resource package is missing its id or name.");
        }

        var resPackage = new ResPackage { Id = package.Id, Name = package.Name };
        var typeIds = keptTypes.Select(item => (int)item.Type.Id).Distinct().OrderBy(id => id).ToArray();
        var maxTypeId = typeIds[^1];
        if (maxTypeId > byte.MaxValue)
        {
            throw new InvalidDataException("AAB resource type id exceeds 255.");
        }

        for (var index = 0; index < maxTypeId; index++)
        {
            var typeId = (byte)(index + 1);
            var match = keptTypes.FirstOrDefault(item => item.Type.Id == typeId);
            var name = match.Type is not null ? match.Type.Name : "__gap_" + typeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var poolIndex = resPackage.TypeStrings.Intern(name);
            if (poolIndex != index)
            {
                _ = resPackage.TypeStrings.Intern(name + "_" + typeId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        foreach (var (type, entries) in keptTypes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var maxEntryId = entries.Max(item => (int)item.Entry.Id);
            var flags = new uint[maxEntryId + 1];
            foreach (var (entry, configs) in entries)
            {
                var entryId = entry.Id;
                var keyIndex = resPackage.KeyStrings.Intern(entry.Name);
                for (var i = 0; i < configs.Count; i++)
                {
                    var configValue = configs[i];
                    var config = configValue.Config!;
                    flags[entryId] |= config.Flags;
                    var resType = new ResType
                    {
                        Id = type.Id,
                        TypeNameIndex = type.Id - 1,
                        ConfigHex = System.Convert.ToHexString(config.Bytes)
                    };
                    var value = ConvertValue(configValue.Value, output, cancellationToken);
                    if (value is null)
                    {
                        continue;
                    }

                    var resEntry = new ResEntry
                    {
                        KeyIndex = keyIndex,
                        Flags = (ushort)(value.IsComplex ? 1 : 0),
                        Value = value
                    };
                    resType.SetEntry(entryId, resEntry);
                    resPackage.Types.Add(resType);
                }
            }

            resPackage.TypeSpecFlags[type.Id] = flags;
        }

        output.Packages.Add(resPackage);
        return true;
    }

    private static List<ProtoConfigValue> PruneConfigValues(List<ProtoConfigValue> values, AabResourcePruneOptions prune)
    {
        var kept = new List<ProtoConfigValue>();
        foreach (var value in values)
        {
            if (Matches(value.Config!, prune))
            {
                kept.Add(value);
            }
        }

        if (kept.Count > 0)
        {
            return kept;
        }

        var languageFiltered = values.Where(value => MatchesSdkAndLanguage(value.Config!, prune)).ToList();
        var candidates = languageFiltered.Count > 0 ? languageFiltered : values;
        ProtoConfigValue? best = null;
        foreach (var candidate in candidates)
        {
            var config = candidate.Config!;
            if (config.Density == 0)
            {
                best = candidate;
                break;
            }

            if (config.Density is 0xfffe or 0xffff && best is null)
            {
                best = candidate;
            }
        }

        if (best is null)
        {
            best = candidates.OrderBy(value => prune.DensityDpi > 0 ? Math.Abs((int)value.Config!.Density - prune.DensityDpi) : 0).First();
        }

        kept.Add(best);
        return kept;
    }

    private static bool Matches(ConfigInfo config, AabResourcePruneOptions prune)
        => MatchesSdkAndLanguage(config, prune) && MatchesDensity(config, prune);

    private static bool MatchesSdkAndLanguage(ConfigInfo config, AabResourcePruneOptions prune)
    {
        if (prune.SdkVersion > 0 && config.SdkVersion > prune.SdkVersion)
        {
            return false;
        }

        if (prune.Languages.Count > 0 && config.Language.Length > 0)
        {
            foreach (var language in prune.Languages)
            {
                var normalized = language.Trim().Replace('_', '-').ToLowerInvariant();
                if (normalized.Length == 0)
                {
                    continue;
                }

                if (normalized.Equals(config.Language, StringComparison.Ordinal)
                    || normalized.StartsWith(config.Language + "-", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        return true;
    }

    private static bool MatchesDensity(ConfigInfo config, AabResourcePruneOptions prune)
    {
        if (prune.DensityDpi <= 0 || config.Density == 0 || config.Density is 0xfffe or 0xffff)
        {
            return true;
        }

        return DensityBucket(config.Density) == DensityBucket(prune.DensityDpi);
    }

    private static int DensityBucket(int density)
    {
        if (density <= 0) return 0;
        if (density <= 140) return 120;
        if (density <= 200) return 160;
        if (density <= 213) return 213;
        if (density <= 280) return 240;
        if (density <= 360) return 320;
        if (density <= 480) return 480;
        return 640;
    }

    private static void CollectFiles(ProtoValue value, HashSet<string> files, HashSet<string> protoXml)
    {
        if (value.Item is { } item)
        {
            CollectItemFiles(item, files, protoXml);
            return;
        }

        if (value.Compound is not { } compound)
        {
            return;
        }

        switch (compound.Kind)
        {
            case ProtoCompoundKind.Style:
                foreach (var entry in compound.StyleEntries) CollectItemFiles(entry.Item, files, protoXml);
                break;
            case ProtoCompoundKind.Array:
                foreach (var arrayItem in compound.ArrayItems) CollectItemFiles(arrayItem, files, protoXml);
                break;
            case ProtoCompoundKind.Plural:
                foreach (var (_, pluralItem) in compound.PluralEntries) CollectItemFiles(pluralItem, files, protoXml);
                break;
            case ProtoCompoundKind.Attribute:
                break;
        }
    }

    private static void CollectItemFiles(ProtoItem? item, HashSet<string> files, HashSet<string> protoXml)
    {
        if (item is not { Kind: ProtoItemKind.File } || string.IsNullOrEmpty(item.FilePath))
        {
            return;
        }

        files.Add(item.FilePath);
        if (item.FileType == 3)
        {
            protoXml.Add(item.FilePath);
        }
    }

    private static ResValue? ConvertValue(ProtoValue value, ResourceTable output, CancellationToken cancellationToken)
    {
        if (value.Item is { } item)
        {
            return ConvertItem(item, output, cancellationToken);
        }

        if (value.Compound is { } compound)
        {
            return ConvertCompound(compound, output, cancellationToken);
        }

        return null;
    }

    private static ResValue ConvertItem(ProtoItem item, ResourceTable output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (item.Kind)
        {
            case ProtoItemKind.Reference:
                return new ResValue
                {
                    Type = item.ReferenceDynamic
                        ? (item.ReferenceType == 1 ? ResValueType.DynamicAttribute : ResValueType.DynamicReference)
                        : (item.ReferenceType == 1 ? ResValueType.Attribute : ResValueType.Reference),
                    Data = item.ReferenceId
                };
            case ProtoItemKind.String:
                return new ResValue
                {
                    Type = ResValueType.String,
                    Data = unchecked((uint)output.GlobalPool.Intern(item.StringValue ?? string.Empty))
                };
            case ProtoItemKind.File:
                return new ResValue
                {
                    Type = ResValueType.String,
                    Data = unchecked((uint)output.GlobalPool.Intern(item.FilePath ?? string.Empty))
                };
            case ProtoItemKind.Id:
                return new ResValue { Type = ResValueType.IntDec, Data = item.IdValue };
            case ProtoItemKind.Primitive when item.Primitive is { } primitive:
                return new ResValue { Type = (ResValueType)primitive.Type, Data = primitive.Data };
            default:
                return new ResValue { Type = ResValueType.Null, Data = 0 };
        }
    }

    private static ResValue ConvertCompound(ProtoCompound compound, ResourceTable output, CancellationToken cancellationToken)
    {
        var result = new ResValue { IsComplex = true };
        switch (compound.Kind)
        {
            case ProtoCompoundKind.Style:
                result.Parent = compound.ParentId;
                foreach (var entry in compound.StyleEntries)
                {
                    result.Maps.Add(new ResMap { Name = entry.KeyId, Value = ConvertItem(entry.Item, output, cancellationToken) });
                }
                break;
            case ProtoCompoundKind.Array:
                foreach (var item in compound.ArrayItems)
                {
                    result.Maps.Add(new ResMap { Name = 0, Value = ConvertItem(item, output, cancellationToken) });
                }
                break;
            case ProtoCompoundKind.Plural:
                foreach (var (arity, item) in compound.PluralEntries)
                {
                    result.Maps.Add(new ResMap { Name = PluralName(arity), Value = ConvertItem(item, output, cancellationToken) });
                }
                break;
            case ProtoCompoundKind.Attribute:
                result.Maps.Add(new ResMap { Name = AttrType, Value = new ResValue { Type = ResValueType.IntDec, Data = compound.FormatFlags } });
                if (compound.MinInt != 0)
                {
                    result.Maps.Add(new ResMap { Name = AttrMin, Value = new ResValue { Type = ResValueType.IntDec, Data = unchecked((uint)compound.MinInt) } });
                }
                if (compound.MaxInt != 0)
                {
                    result.Maps.Add(new ResMap { Name = AttrMax, Value = new ResValue { Type = ResValueType.IntDec, Data = unchecked((uint)compound.MaxInt) } });
                }
                foreach (var symbol in compound.Symbols)
                {
                    var type = symbol.Type == 0 ? ResValueType.IntDec : (ResValueType)(byte)symbol.Type;
                    result.Maps.Add(new ResMap { Name = symbol.NameId, Value = new ResValue { Type = type, Data = symbol.Value } });
                }
                break;
        }

        return result;
    }

    private static uint PluralName(int arity) => arity switch
    {
        0 => AttrZero,
        1 => AttrOne,
        2 => AttrTwo,
        3 => AttrFew,
        4 => AttrMany,
        _ => AttrOther
    };

    private static string NormalizeResourcePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized[2..];
        while (normalized.StartsWith('/')) normalized = normalized[1..];
        return normalized;
    }

    private sealed class ConfigInfo
    {
        internal byte[] Bytes { get; } = new byte[ConfigSize];
        internal int Density;
        internal int SdkVersion;
        internal string Language = string.Empty;
        internal uint Flags;

        internal static ConfigInfo Default()
        {
            var config = new ConfigInfo();
            BinaryPrimitives.WriteUInt32LittleEndian(config.Bytes.AsSpan(0, 4), ConfigSize);
            return config;
        }
    }

    private sealed class ProtoPackage
    {
        internal byte Id;
        internal string Name = string.Empty;
        internal List<ProtoType> Types { get; } = [];
    }

    private sealed class ProtoType
    {
        internal byte Id;
        internal string Name = string.Empty;
        internal List<ProtoEntry> Entries { get; } = [];
    }

    private sealed class ProtoEntry
    {
        internal int Id;
        internal string Name = string.Empty;
        internal List<ProtoConfigValue> ConfigValues { get; } = [];
    }

    private sealed class ProtoConfigValue
    {
        internal ConfigInfo? Config;
        internal ProtoValue Value = new();
    }

    private sealed class ProtoValue
    {
        internal ProtoItem? Item;
        internal ProtoCompound? Compound;
    }

    private enum ProtoCompoundKind { Attribute, Style, Styleable, Array, Plural, Macro }

    private sealed class ProtoCompound
    {
        internal ProtoCompound(ProtoCompoundKind kind) => Kind = kind;
        internal ProtoCompoundKind Kind { get; }
        internal uint FormatFlags;
        internal int MinInt;
        internal int MaxInt;
        internal uint ParentId;
        internal List<ProtoAttributeSymbol> Symbols { get; } = [];
        internal List<ProtoStyleEntry> StyleEntries { get; } = [];
        internal List<ProtoItem> ArrayItems { get; } = [];
        internal List<(int Arity, ProtoItem Item)> PluralEntries { get; } = [];
    }

    private sealed class ProtoAttributeSymbol
    {
        internal uint NameId;
        internal uint Value;
        internal uint Type;
    }

    private sealed class ProtoStyleEntry
    {
        internal uint KeyId;
        internal ProtoItem Item = new();
    }

    private enum ProtoItemKind { None, Reference, String, File, Id, Primitive }

    private sealed class ProtoItem
    {
        internal ProtoItemKind Kind;
        internal uint ReferenceId;
        internal uint ReferenceType;
        internal bool ReferenceDynamic;
        internal string? StringValue;
        internal string? FilePath;
        internal uint FileType;
        internal uint IdValue;
        internal AabPrimitiveValue? Primitive;
    }
}