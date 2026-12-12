using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Reads and writes the <c>FT_EEPROM</c> XML document FTDI's own programmer uses, so a configuration can
/// be saved, inspected and exchanged with that tool.
/// <para>读写 FTDI 自家编程器使用的 <c>FT_EEPROM</c> XML 文档，使配置可以与那个工具互通、备份与检视。</para>
/// </summary>
/// <remarks>
/// The document is treated as untrusted input: it is parsed with DTD processing and external resolution
/// disabled, and every value is validated before it reaches a chip.
/// <para>该文档按不可信输入处理：解析时禁用 DTD 处理与外部解析，每个值在到达芯片前都要校验。</para>
/// </remarks>
public static class FtdiTemplateDocument
{
    private const string RootName = "FT_EEPROM";

    /// <summary>Serializes a configuration as an <c>FT_EEPROM</c> document. <para>把配置序列化为 <c>FT_EEPROM</c> 文档。</para></summary>
    /// <param name="configuration">The values to write. <para>要写入的值。</para></param>
    /// <param name="info">The chip layout deciding which sections appear. <para>决定出现哪些段的芯片布局。</para></param>
    /// <returns>The document text, encoded UTF-16 to match the vendor's own files.
    /// <para>文档文本，按厂商自带文件的做法使用 UTF-16 编码。</para></returns>
    public static string ToXml(FtdiEepromConfiguration configuration, FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(info);

        var root = new XElement(RootName,
            new XElement("Chip_Details", new XElement("Type", info.Name)),
            new XElement("USB_Device_Descriptor",
                new XElement("VID_PID", "0"),
                new XElement("idVendor", configuration.VendorId.ToString("X4", CultureInfo.InvariantCulture)),
                new XElement("idProduct", configuration.ProductId.ToString("X4", CultureInfo.InvariantCulture)),
                new XElement("bcdUSB", DescribeBcdUsb(configuration.BcdUsb))),
            new XElement("USB_Config_Descriptor",
                new XElement("bmAttributes",
                    new XElement("RemoteWakeupEnabled", Bool(configuration.RemoteWakeup)),
                    new XElement("SelfPowered", Bool(configuration.SelfPowered)),
                    new XElement("BusPowered", Bool(!configuration.SelfPowered))),
                new XElement("IOpullDown", Bool(configuration.SuspendPullDowns)),
                new XElement("MaxPower", configuration.MaxPowerMilliamps.ToString(CultureInfo.InvariantCulture))),
            new XElement("USB_String_Descriptors",
                new XElement("Manufacturer", configuration.Manufacturer),
                new XElement("Product_Description", configuration.Product),
                new XElement("SerialNumber_Enabled", Bool(configuration.UseSerialNumber)),
                new XElement("SerialNumber", configuration.SerialNumber),
                new XElement("SerialNumberPrefix", SerialPrefix(configuration.SerialNumber)),
                new XElement("SerialNumber_AutoGenerate", "false")),
            BuildHardwareSection(configuration, info));

        var document = new XDocument(new XDeclaration("1.0", "utf-16", null), root);
        var builder = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false };
        using (var writer = XmlWriter.Create(builder, settings))
        {
            document.Save(writer);
        }

        return builder.ToString();
    }
    /// <summary>
    /// Parses an <c>FT_EEPROM</c> document into a configuration. Fields the document omits keep their
    /// default, so a hand-written file only needs the values it cares about.
    /// <para>把 <c>FT_EEPROM</c> 文档解析为配置。文档省略的字段保持默认值，因此手写文件只需写出关心的值。</para>
    /// </summary>
    /// <param name="xml">The document text. <para>文档文本。</para></param>
    /// <param name="info">The layout to interpret the hardware section against. <para>用于解释硬件段的布局。</para></param>
    /// <returns>The parsed configuration. <para>解析得到的配置。</para></returns>
    /// <exception cref="FtdiException">The text is not a well-formed <c>FT_EEPROM</c> document.
    /// <para>文本不是格式良好的 <c>FT_EEPROM</c> 文档。</para></exception>
    public static FtdiEepromConfiguration FromXml(string xml, FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (string.IsNullOrWhiteSpace(xml))
        {
            throw new FtdiException("Ftdi.Template.Empty", "The template document is empty.");
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FtdiException("Ftdi.Template.Malformed",
                $"The template document is not well-formed XML: {ex.Message}", ex);
        }

        var root = document.Root;
        if (root is null || !string.Equals(root.Name.LocalName, RootName, StringComparison.Ordinal))
        {
            throw new FtdiException("Ftdi.Template.Unrecognized",
                $"The document root is not '{RootName}'.");
        }

        var device = root.Element("USB_Device_Descriptor");
        var config = root.Element("USB_Config_Descriptor");
        var strings = root.Element("USB_String_Descriptors");
        var hardware = root.Element("Hardware_Specific");
        var attributes = config?.Element("bmAttributes");
        return new FtdiEepromConfiguration
        {
            VendorId = ReadHex(device?.Element("idVendor"), FtdiConstants.VendorId),
            ProductId = ReadHex(device?.Element("idProduct"), info.DefaultBcdDevice == 0 ? (ushort)0 : (ushort)0),
            BcdDevice = info.DefaultBcdDevice,
            BcdUsb = ParseBcdUsb(device?.Element("bcdUSB")?.Value),
            SelfPowered = ReadBool(attributes?.Element("SelfPowered")),
            RemoteWakeup = ReadBool(attributes?.Element("RemoteWakeupEnabled")),
            MaxPowerMilliamps = ReadInt(config?.Element("MaxPower"), 100),
            SuspendPullDowns = ReadBool(config?.Element("IOpullDown")),
            Manufacturer = strings?.Element("Manufacturer")?.Value ?? string.Empty,
            Product = strings?.Element("Product_Description")?.Value ?? string.Empty,
            SerialNumber = strings?.Element("SerialNumber")?.Value ?? string.Empty,
            UseSerialNumber = ReadBool(strings?.Element("SerialNumber_Enabled"), true),
            Channels = ParseChannels(hardware, info),
            PinGroups = ParsePinGroups(hardware, info)
        };
    }
    private static XElement BuildHardwareSection(FtdiEepromConfiguration configuration, FtdiChipInfo info)
    {
        var hardware = new XElement("Hardware_Specific");
        for (var index = 0; index < configuration.Channels.Count && index < info.ChannelCount; index++)
        {
            hardware.Add(BuildPort(configuration.Channels[index], index, info));
        }

        if (info.IoPinGroupCount == 0)
        {
            return hardware;
        }

        var pins = new XElement("IO_Pins");
        for (var index = 0; index < configuration.PinGroups.Count && index < info.IoPinGroupCount; index++)
        {
            var group = configuration.PinGroups[index];
            pins.Add(new XElement($"Group_{(char)('A' + index)}",
                new XElement("SlowSlew", Bool(group.SlowSlew)),
                new XElement("Schmitt", Bool(group.SchmittTrigger)),
                new XElement("Drive", DescribeDrive(group.Drive))));
        }

        hardware.Add(pins);
        return hardware;
    }

    /// <summary>
    /// Emits one channel in the shape the vendor's files use for that family: the dual-channel families
    /// nest the driver under a <c>Driver</c> element and carry a <c>Hardware</c> mode block, the quad
    /// family keeps the flags flat on the port, and the single-channel documents put one flat
    /// <c>D2XX</c> flag on the hardware section itself.
    /// <para>按厂商文件对该系列使用的形状输出一个通道：双通道系列把驱动嵌在 <c>Driver</c> 元素下并带一个
    /// <c>Hardware</c> 模式块，四通道系列把标志平铺在端口上，单通道文档则在硬件段本身上放一个平铺的
    /// <c>D2XX</c> 标志。</para>
    /// </summary>
    /// <param name="channel">The channel values. <para>通道值。</para></param>
    /// <param name="index">The channel index, zero based. <para>从零开始的通道索引。</para></param>
    /// <param name="info">The chip layout. <para>芯片布局。</para></param>
    /// <returns>The port element for this channel. <para>该通道的端口元素。</para></returns>
    private static XElement BuildPort(FtdiChannelConfig channel, int index, FtdiChipInfo info)
    {
        var virtualComPort = channel.Driver is FtdiChannelDriver.VirtualComPort;
        var portName = $"Port_{(char)('A' + index)}";
        if (info.Family is FtdiChipFamily.Ft2232C or FtdiChipFamily.Ft2232H)
        {
            return new XElement(portName,
                new XElement("Hardware",
                    new XElement("UART", Bool(channel.Mode is FtdiChannelMode.Uart)),
                    new XElement("_245FIFO", Bool(channel.Mode is FtdiChannelMode.Fifo)),
                    new XElement("CPUFIFO", Bool(channel.Mode is FtdiChannelMode.CpuFifo)),
                    new XElement("OPTO", Bool(channel.Mode is FtdiChannelMode.Opto)),
                    new XElement("HighIO", "false")),
                new XElement("Driver",
                    new XElement("VCP", Bool(virtualComPort)),
                    new XElement("D2XX", Bool(!virtualComPort))));
        }

        var flat = new XElement(portName,
            new XElement("VCP", Bool(virtualComPort)),
            new XElement("D2XX", Bool(!virtualComPort)));
        if (info.Family is FtdiChipFamily.Ft4232H)
        {
            flat.Add(new XElement("RI_RS485", Bool(channel.Rs485Enabled)));
        }

        return flat;
    }

    private static IReadOnlyList<FtdiChannelConfig> ParseChannels(XElement? hardware, FtdiChipInfo info)
    {
        if (hardware is null || info.ChannelCount == 0)
        {
            return [];
        }

        var channels = new FtdiChannelConfig[info.ChannelCount];
        for (var index = 0; index < channels.Length; index++)
        {
            var port = hardware.Element($"Port_{(char)('A' + index)}");
            channels[index] = new FtdiChannelConfig
            {
                Mode = ParseChannelMode(port),
                Driver = ParseDriver(port ?? hardware),
                Rs485Enabled = ReadBool(port?.Element("RI_RS485"))
            };
        }

        return channels;
    }

    /// <summary>
    /// Resolves the driver a document names for one channel. The vendor's files express the same fact in
    /// three shapes, so this reads the nested driver block first, then the flat flags, and treats a
    /// disabled D2XX flag as an enabled VCP flag rather than as "unknown".
    /// <para>解析文档为某个通道声明的驱动。厂商文件用三种形状表达同一事实，因此先读嵌套的驱动块，再读平铺标志，
    /// 并把被关闭的 D2XX 标志理解为已启用的 VCP 标志，而不是「未知」。</para>
    /// </summary>
    /// <param name="scope">The port element, or the hardware section for a single-channel document.
    /// <para>端口元素；单通道文档时为硬件段。</para></param>
    /// <returns>The driver the document names, defaulting to D2XX when it names neither.
    /// <para>文档声明的驱动；两者都未声明时为 D2XX。</para></returns>
    private static FtdiChannelDriver ParseDriver(XElement scope)
    {
        var driver = scope.Element("Driver") ?? scope;
        var vcp = driver.Element("VCP");
        if (vcp is not null)
        {
            return ReadBool(vcp) ? FtdiChannelDriver.VirtualComPort : FtdiChannelDriver.D2xx;
        }

        var d2xx = driver.Element("D2XX");
        if (d2xx is not null)
        {
            return ReadBool(d2xx) ? FtdiChannelDriver.D2xx : FtdiChannelDriver.VirtualComPort;
        }

        return FtdiChannelDriver.D2xx;
    }

    private static FtdiChannelMode ParseChannelMode(XElement? port)
    {
        var hardware = port?.Element("Hardware");
        if (hardware is null)
        {
            return FtdiChannelMode.Uart;
        }

        if (ReadBool(hardware.Element("_245FIFO")))
        {
            return FtdiChannelMode.Fifo;
        }

        if (ReadBool(hardware.Element("CPUFIFO")))
        {
            return FtdiChannelMode.CpuFifo;
        }

        return ReadBool(hardware.Element("OPTO")) ? FtdiChannelMode.Opto : FtdiChannelMode.Uart;
    }

    private static IReadOnlyList<FtdiPinGroupConfig> ParsePinGroups(XElement? hardware, FtdiChipInfo info)
    {
        var pins = hardware?.Element("IO_Pins");
        if (pins is null || info.IoPinGroupCount == 0)
        {
            return [];
        }

        var groups = new FtdiPinGroupConfig[info.IoPinGroupCount];
        for (var index = 0; index < groups.Length; index++)
        {
            var group = pins.Element($"Group_{(char)('A' + index)}");
            groups[index] = new FtdiPinGroupConfig
            {
                Drive = ParseDrive(group?.Element("Drive")?.Value),
                SchmittTrigger = ReadBool(group?.Element("Schmitt")),
                SlowSlew = ReadBool(group?.Element("SlowSlew"))
            };
        }

        return groups;
    }

    private static FtdiPinDrive ParseDrive(string? value) => value switch
    {
        "8mA" => FtdiPinDrive.Ma8,
        "12mA" => FtdiPinDrive.Ma12,
        "16mA" => FtdiPinDrive.Ma16,
        _ => FtdiPinDrive.Ma4
    };

    private static string DescribeDrive(FtdiPinDrive drive) => drive switch
    {
        FtdiPinDrive.Ma8 => "8mA",
        FtdiPinDrive.Ma12 => "12mA",
        FtdiPinDrive.Ma16 => "16mA",
        _ => "4mA"
    };

    private static string DescribeBcdUsb(ushort value) => value switch
    {
        0x0110 => "USB 1.1",
        0x0200 => "USB 2.0",
        _ => $"USB {value >> 8}.{(value >> 4) & 0x0F}"
    };

    private static ushort ParseBcdUsb(string? value) => value switch
    {
        null or "" => 0x0200,
        "USB 1.1" => 0x0110,
        "USB 2.0" => 0x0200,
        _ => ParseBcdText(value)
    };

    private static ushort ParseBcdText(string value)
    {
        var digits = value.Replace("USB", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        var parts = digits.Split('.');
        if (parts.Length == 2 &&
            byte.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) &&
            byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minor))
        {
            return (ushort)((major << 8) | (minor & 0x0F) << 4);
        }

        return 0x0200;
    }

    private static string SerialPrefix(string serialNumber)
    {
        if (serialNumber.Length == 0)
        {
            return "FT";
        }

        var digits = 0;
        while (digits < serialNumber.Length && char.IsAsciiLetter(serialNumber[digits]))
        {
            digits++;
        }

        return digits == 0 ? "FT" : serialNumber[..digits];
    }

    private static string Bool(bool value) => value ? "true" : "false";

    private static bool ReadBool(XElement? element, bool fallback = false)
        => element is null ? fallback : bool.TryParse(element.Value, out var value) ? value : fallback;

    private static int ReadInt(XElement? element, int fallback)
        => element is not null && int.TryParse(element.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static ushort ReadHex(XElement? element, ushort fallback)
        => element is not null && ushort.TryParse(element.Value, NumberStyles.HexNumber,
            CultureInfo.InvariantCulture, out var value) ? value : fallback;
}