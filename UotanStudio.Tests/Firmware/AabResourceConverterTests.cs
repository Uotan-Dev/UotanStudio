using System.Text;
using UotanStudio.Firmware.Formats.Aab;
using UotanStudio.Firmware.Formats.Arsc;
using UotanStudio.Firmware.Formats.AXml;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class AabResourceConverterTests
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    [Fact]
    public void ConvertToBinaryXml_ManifestWithTypedAttributes_BuildsResourceMapAndNamespaces()
    {
        var proto = BuildManifestProtoXml();
        var bytes = AabProtoXmlConverter.ConvertToBinaryXml(proto, TestContext.Current.CancellationToken);
        var document = AXmlParser.Parse(bytes);

        Assert.Equal("manifest", document.Root.Name);
        Assert.Contains(document.Namespaces, ns => ns.Uri == AndroidNamespace && ns.Prefix == "android");
        var package = document.Root.Attributes.Single(attribute => attribute.Name == "package");
        Assert.Equal(AXmlValueType.String, package.ValueType);
        Assert.Equal("com.example.demo", package.FormatValue(document.StringPool, document.ResourceMap));
        var version = document.Root.Attributes.Single(attribute => attribute.Name == "versionCode");
        Assert.Equal(AXmlValueType.IntDec, version.ValueType);
        Assert.Equal(1u, version.ValueData);
        var label = document.Root.Attributes.Single(attribute => attribute.Name == "label");
        Assert.Equal(AXmlValueType.Reference, label.ValueType);
        Assert.Equal(0x7f0d001cu, label.ValueData);
        Assert.Equal(0x0101021bu, ResourceIdFor(document, "versionCode"));
        Assert.Equal(0x01010001u, ResourceIdFor(document, "label"));
    }

    [Fact]
    public void ConvertToBinaryXml_TruncatedInput_ThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => AabProtoXmlConverter.ConvertToBinaryXml([0x0a, 0x7f], TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => AabProtoXmlConverter.ConvertToBinaryXml([], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ConvertResources_StringsFilesAndComplexValues_RoundTripThroughArsc()
    {
        var resources = BuildResourceTable();
        var result = AabResourceTableConverter.Convert(resources, null, TestContext.Current.CancellationToken);
        var table = ArscParser.Parse(result.ArscBytes);

        Assert.Single(table.Packages);
        var package = table.Packages[0];
        Assert.Equal(0x7f, package.Id);
        Assert.Equal("com.example.demo", package.Name);
        Assert.Equal("string", package.TypeStrings.GetString(0));
        Assert.Equal("mipmap", package.TypeStrings.GetString(1));
        Assert.Equal("style", package.TypeStrings.GetString(2));

        var stringType = package.Types.First(type => type.Id == 1 && type.ConfigDescription == "default");
        var appName = stringType.Entries[0]!;
        Assert.Equal("Hello", appName.Value!.FormatValue(table.GlobalPool, package.Id));
        var polishType = package.Types.First(type => type.Id == 1 && type.ConfigDescription == "pl");
        Assert.Equal("Cześć", polishType.Entries[0]!.Value!.FormatValue(table.GlobalPool, package.Id));

        var mipmap = package.Types.First(type => type.Id == 2 && type.ConfigDescription == "d160");
        Assert.Equal("res/mipmap-mdpi-v4/ic_launcher.png", mipmap.Entries[0]!.Value!.FormatValue(table.GlobalPool, package.Id));
        var style = package.Types.First(type => type.Id == 3).Entries[0]!.Value!;
        Assert.True(style.IsComplex);
        Assert.Equal(0x7f010000u, style.Parent);
        Assert.Equal(0x01010001u, style.Maps[0].Name);
        Assert.Equal("Styled", style.Maps[0].Value.FormatValue(table.GlobalPool, package.Id));
        var array = package.Types.First(type => type.Id == 4).Entries[0]!.Value!;
        Assert.Equal(2, array.Maps.Count);
        Assert.Equal(0u, array.Maps[0].Name);
        Assert.Equal(0u, array.Maps[1].Name);
        var plural = package.Types.First(type => type.Id == 5).Entries[0]!.Value!;
        Assert.Equal(0x01000006u, plural.Maps[0].Name);
        Assert.Equal(0x01000004u, plural.Maps[1].Name);
        var attribute = package.Types.First(type => type.Id == 6).Entries[0]!.Value!;
        Assert.Contains(attribute.Maps, map => map.Name == 0x01000000u && map.Value.Data == 0x00000001u);
        Assert.Contains(attribute.Maps, map => map.Name == 0x7f010001u && map.Value.Data == 5u);
        Assert.Contains("res/mipmap-mdpi-v4/ic_launcher.png", result.ReferencedFiles);
        Assert.Empty(result.ProtoXmlFiles);
    }

    [Fact]
    public void ConvertResources_WithPrune_KeepsMatchingConfigsAndPreservesSparseEntryIds()
    {
        var resources = BuildPruneTable();
        var options = new AabResourcePruneOptions
        {
            SdkVersion = 34,
            DensityDpi = 420,
            Languages = ["pl", "pl-pl"]
        };
        var result = AabResourceTableConverter.Convert(resources, options, TestContext.Current.CancellationToken);
        var table = ArscParser.Parse(result.ArscBytes);
        var package = Assert.Single(table.Packages);

        var stringConfigs = package.Types.Where(type => type.Id == 1).Select(type => type.ConfigDescription).OrderBy(value => value, StringComparer.Ordinal).ToArray();
        Assert.Equal(["default", "pl"], stringConfigs);
        var mipmapTypes = package.Types.Where(type => type.Id == 2).ToArray();
        Assert.True(mipmapTypes.Any(type => type.ConfigDescription == "d480" && type.Entries.Count > 5 && type.Entries[5] is not null), string.Join(" | ", mipmapTypes.Select(type => $"{type.ConfigDescription}:{type.Entries.Count}:{type.Entries.Count > 5 && type.Entries[5] is not null}")));
        Assert.DoesNotContain(mipmapTypes, type => type.ConfigDescription == "d160");
        Assert.Contains(mipmapTypes, type => type.Entries.Count > 5 && type.Entries[5] is not null && type.Entries[0] is null);
        Assert.Contains("res/mipmap-xxhdpi-v4/ic_launcher.png", result.ReferencedFiles);
        Assert.Contains("res/mipmap-anydpi-v26/ic_launcher.xml", result.ReferencedFiles);
        Assert.DoesNotContain("res/mipmap-mdpi-v4/ic_launcher.png", result.ReferencedFiles);
        Assert.Equal(["res/mipmap-anydpi-v26/ic_launcher.xml"], result.ProtoXmlFiles);
    }

    [Fact]
    public void ConvertResources_DensityFallback_KeepsClosestRemainingConfig()
    {
        var entry = Entry(0, "banner", ConfigValue(ConfigDensity(240), ValueFile("res/drawable-hdpi/banner.png", 1)),
            ConfigValue(ConfigDensity(480), ValueFile("res/drawable-xxhdpi/banner.png", 1)));
        var resources = Table(Package(0x7f, "com.example.demo", Type(2, "drawable", entry)));
        var options = new AabResourcePruneOptions { DensityDpi = 160, SdkVersion = 34 };
        var result = AabResourceTableConverter.Convert(resources, options, TestContext.Current.CancellationToken);
        var table = ArscParser.Parse(result.ArscBytes);
        var type = Assert.Single(table.Packages[0].Types);
        Assert.Equal("d240", type.ConfigDescription);
        Assert.Equal(["res/drawable-hdpi/banner.png"], result.ReferencedFiles);
    }

    [Fact]
    public void ConvertResources_With500Dpi_KeepsClosest480DensityConfig()
    {
        var entry = Entry(0, "banner",
            ConfigValue(ConfigDensity(320), ValueFile("res/drawable-xhdpi/banner.png", 1)),
            ConfigValue(ConfigDensity(480), ValueFile("res/drawable-xxhdpi/banner.png", 1)),
            ConfigValue(ConfigDensity(640), ValueFile("res/drawable-xxxhdpi/banner.png", 1)));
        var resources = Table(Package(0x7f, "com.example.demo", Type(2, "drawable", entry)));
        var options = new AabResourcePruneOptions { DensityDpi = 500, SdkVersion = 34 };
        var result = AabResourceTableConverter.Convert(resources, options, TestContext.Current.CancellationToken);
        var table = ArscParser.Parse(result.ArscBytes);
        var type = Assert.Single(table.Packages[0].Types);
        Assert.Equal("d480", type.ConfigDescription);
        Assert.Equal(["res/drawable-xxhdpi/banner.png"], result.ReferencedFiles);
    }

    [Fact]
    public void ConvertResources_TruncatedInput_ThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => AabResourceTableConverter.Convert([0x12, 0x7f], null, TestContext.Current.CancellationToken));
    }

    private static uint ResourceIdFor(AXmlDocument document, string attributeName)
    {
        var index = -1;
        for (var i = 0; i < document.StringPool.Count; i++)
        {
            if (document.StringPool.GetString(i) == attributeName)
            {
                index = i;
                break;
            }
        }

        Assert.InRange(index, 0, document.ResourceMap.Count - 1);
        return document.ResourceMap[index];
    }

    private static byte[] BuildManifestProtoXml()
    {
        var namespaceDeclaration = Concat(FieldString(1, "android"), FieldString(2, AndroidNamespace));
        var package = Concat(FieldString(2, "package"), FieldString(3, "com.example.demo"));
        var versionReference = FieldBytes(7, FieldVarint(6, 1));
        var version = Concat(FieldString(1, AndroidNamespace), FieldString(2, "versionCode"), FieldString(3, "1"),
            FieldVarint(5, 0x0101021bu), FieldBytes(6, versionReference));
        var labelReference = Concat(FieldVarint(1, 0), FieldVarint(2, 0x7f0d001cu), FieldString(3, "string/app_name"));
        var label = Concat(FieldString(1, AndroidNamespace), FieldString(2, "label"), FieldString(3, "@string/app_name"),
            FieldVarint(5, 0x01010001u), FieldBytes(6, FieldBytes(1, labelReference)));
        var element = Concat(FieldBytes(1, namespaceDeclaration), FieldString(3, "manifest"),
            FieldBytes(4, package), FieldBytes(4, version), FieldBytes(4, label));
        return FieldBytes(1, element);
    }

    private static byte[] BuildResourceTable()
    {
        var strings = Type(1, "string", Entry(0, "app_name", ConfigValue([], ValueString("Hello")),
            ConfigValue(ConfigLocale("pl"), ValueString("Cześć"))));
        var mipmaps = Type(2, "mipmap", Entry(0, "ic_launcher",
            ConfigValue(ConfigDensity(160), ValueFile("res/mipmap-mdpi-v4/ic_launcher.png", 1))));
        var styleEntry = Entry(0, "AppTheme", ConfigValue([], ValueStyle(0x7f010000u,
            StyleEntry(0x01010001u, ItemString("Styled")))));
        var arrayEntry = Entry(0, "items", ConfigValue([], ValueArray(ItemString("a"), ItemString("b"))));
        var pluralEntry = Entry(0, "count", ConfigValue([], ValuePlural((1, ItemString("one")), (5, ItemString("other")))));
        var attrEntry = Entry(0, "customAttr", ConfigValue([], ValueAttribute(1, 0x7f010001u, 5u, 0x10u)));
        return Table(Package(0x7f, "com.example.demo", strings, mipmaps, Type(3, "style", styleEntry),
            Type(4, "array", arrayEntry), Type(5, "plurals", pluralEntry), Type(6, "attr", attrEntry)));
    }

    private static byte[] BuildPruneTable()
    {
        var strings = Type(1, "string", Entry(0, "app_name",
            ConfigValue([], ValueString("Hello")),
            ConfigValue(ConfigLocale("pl"), ValueString("Cześć")),
            ConfigValue(ConfigLocale("de"), ValueString("Hallo"))));
        var mipmaps = Type(2, "mipmap", Entry(5, "ic_launcher",
            ConfigValue(ConfigDensity(160), ValueFile("res/mipmap-mdpi-v4/ic_launcher.png", 1)),
            ConfigValue(ConfigDensity(480), ValueFile("res/mipmap-xxhdpi-v4/ic_launcher.png", 1)),
            ConfigValue(ConfigAnyDpi(), ValueFile("res/mipmap-anydpi-v26/ic_launcher.xml", 3))));
        return Table(Package(0x7f, "com.example.demo", strings, mipmaps));
    }

    private static byte[] ConfigLocale(string locale) => FieldString(3, locale);
    private static byte[] ConfigDensity(uint density) => FieldVarint(18, density);
    private static byte[] ConfigAnyDpi() => FieldVarint(18, 0xffff);
    private static byte[] ConfigValue(byte[] config, byte[] value) => Concat(FieldBytes(1, config), FieldBytes(2, value));
    private static byte[] ValueString(string value) => FieldBytes(4, ItemString(value));
    private static byte[] ValueFile(string path, uint type) => FieldBytes(4, FieldBytes(5, Concat(FieldString(1, path), FieldVarint(2, type))));
    private static byte[] ItemString(string value) => FieldBytes(2, FieldString(1, value));
    private static byte[] ValueStyle(uint parent, byte[] entry) => FieldBytes(5, FieldBytes(2, Concat(FieldBytes(1, Reference(parent)), FieldBytes(3, entry))));
    private static byte[] StyleEntry(uint key, byte[] item) => Concat(FieldBytes(3, Reference(key)), FieldBytes(4, item));
    private static byte[] Reference(uint id) => Concat(FieldVarint(1, 0), FieldVarint(2, id));
    private static byte[] ValueArray(params byte[][] items)
    {
        var elements = items.Select(item => FieldBytes(1, FieldBytes(3, item))).ToArray();
        return FieldBytes(5, FieldBytes(4, Concat(elements)));
    }

    private static byte[] ValuePlural(params (int Arity, byte[] Item)[] entries)
    {
        var values = entries.Select(entry => FieldBytes(1, Concat(FieldVarint(3, (ulong)entry.Arity), FieldBytes(4, entry.Item)))).ToArray();
        return FieldBytes(5, FieldBytes(5, Concat(values)));
    }

    private static byte[] ValueAttribute(uint formatFlags, uint symbolName, uint symbolValue, uint symbolType)
    {
        var attribute = Concat(FieldVarint(1, formatFlags),
            FieldBytes(4, Concat(FieldBytes(3, Reference(symbolName)), FieldVarint(4, symbolValue), FieldVarint(5, symbolType))));
        return FieldBytes(5, FieldBytes(1, attribute));
    }

    private static byte[] Table(byte[] package) => FieldBytes(2, package);
    private static byte[] Package(byte id, string name, params byte[][] types)
        => Concat(FieldBytes(1, FieldVarint(1, id)), FieldString(2, name), Concat(types.Select(type => FieldBytes(3, type)).ToArray()));
    private static byte[] Type(byte id, string name, params byte[][] entries)
        => Concat(FieldBytes(1, FieldVarint(1, id)), FieldString(2, name), Concat(entries.Select(entry => FieldBytes(3, entry)).ToArray()));
    private static byte[] Entry(int id, string name, params byte[][] configValues)
        => Concat(FieldBytes(1, FieldVarint(1, (ulong)id)), FieldString(2, name), Concat(configValues.Select(value => FieldBytes(6, value)).ToArray()));

    private static byte[] FieldVarint(int field, ulong value) => Concat(Varint(((ulong)field << 3) | 0), Varint(value));
    private static byte[] FieldString(int field, string value) => FieldBytes(field, Encoding.UTF8.GetBytes(value));
    private static byte[] FieldBytes(int field, byte[] value) => Concat(Varint(((ulong)field << 3) | 2), Varint((ulong)value.Length), value);

    private static byte[] Varint(ulong value)
    {
        var buffer = new List<byte>();
        do
        {
            var current = (byte)(value & 0x7f);
            value >>= 7;
            if (value != 0)
            {
                current |= 0x80;
            }

            buffer.Add(current);
        }
        while (value != 0);

        return [.. buffer];
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var length = parts.Sum(part => part.Length);
        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}