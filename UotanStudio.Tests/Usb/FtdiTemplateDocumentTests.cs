using UotanStudio.Comm.Protocols.Ftdi;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that the FT_Prog template document this application reads and writes round-trips the fields
/// the vendor's own files carry, so a configuration can be exchanged with that tool.
/// <para>验证本应用读写 FT_Prog 模板文档时能往返厂商自带文件所携带的字段，使配置可与该工具交换。</para>
/// </summary>
public sealed class FtdiTemplateDocumentTests
{
    private const string Ft4232HTemplate = """
        <?xml version="1.0" encoding="utf-16"?>
        <FT_EEPROM>
          <Chip_Details>
            <Type>FT4232H</Type>
          </Chip_Details>
          <USB_Device_Descriptor>
            <VID_PID>0</VID_PID>
            <idVendor>0403</idVendor>
            <idProduct>6011</idProduct>
            <bcdUSB>USB 2.0</bcdUSB>
          </USB_Device_Descriptor>
          <USB_Config_Descriptor>
            <bmAttributes>
              <RemoteWakeupEnabled>false</RemoteWakeupEnabled>
              <SelfPowered>false</SelfPowered>
              <BusPowered>true</BusPowered>
            </bmAttributes>
            <IOpullDown>false</IOpullDown>
            <MaxPower>100</MaxPower>
          </USB_Config_Descriptor>
          <USB_String_Descriptors>
            <Manufacturer>FTDI</Manufacturer>
            <Product_Description>USB &lt;-&gt; Serial Converter</Product_Description>
            <SerialNumber_Enabled>true</SerialNumber_Enabled>
            <SerialNumber>FTVFKQJD</SerialNumber>
            <SerialNumberPrefix>FT</SerialNumberPrefix>
            <SerialNumber_AutoGenerate>false</SerialNumber_AutoGenerate>
          </USB_String_Descriptors>
          <Hardware_Specific>
            <TPRDRV>0</TPRDRV>
            <Port_A>
              <VCP>true</VCP>
              <D2XX>false</D2XX>
              <RI_RS485>false</RI_RS485>
            </Port_A>
            <IO_Pins>
              <Group_A>
                <SlowSlew>false</SlowSlew>
                <Schmitt>false</Schmitt>
                <Drive>4mA</Drive>
              </Group_A>
            </IO_Pins>
          </Hardware_Specific>
        </FT_EEPROM>
        """;

    private static FtdiChipInfo Info => FtdiChipInfo.For(FtdiChipFamily.Ft4232H);

    [Fact]
    public void FromXml_VendorTemplate_ReadsTheDescriptorFields()
    {
        var configuration = FtdiTemplateDocument.FromXml(Ft4232HTemplate, Info);

        Assert.Equal(0x0403, configuration.VendorId);
        Assert.Equal(0x6011, configuration.ProductId);
        Assert.Equal(100, configuration.MaxPowerMilliamps);
        Assert.Equal("FTDI", configuration.Manufacturer);
        Assert.Equal("USB <-> Serial Converter", configuration.Product);
        Assert.Equal("FTVFKQJD", configuration.SerialNumber);
        Assert.True(configuration.UseSerialNumber);
    }

    [Fact]
    public void FromXml_VendorTemplate_ReadsThePortAndPinSections()
    {
        var configuration = FtdiTemplateDocument.FromXml(Ft4232HTemplate, Info);

        Assert.Equal(4, configuration.Channels.Count);
        Assert.Equal(FtdiChannelDriver.VirtualComPort, configuration.Channels[0].Driver);
        Assert.Equal(4, configuration.PinGroups.Count);
        Assert.Equal(FtdiPinDrive.Ma4, configuration.PinGroups[0].Drive);
    }

    [Fact]
    public void FromXml_PortDeclaringOnlyAFlatD2xxFlag_ReadsTheDriverFromThatFlag()
    {
        const string flatOnly = """
            <FT_EEPROM>
              <USB_Device_Descriptor>
                <idVendor>0403</idVendor>
                <idProduct>6011</idProduct>
              </USB_Device_Descriptor>
              <Hardware_Specific>
                <Port_A>
                  <D2XX>false</D2XX>
                </Port_A>
              </Hardware_Specific>
            </FT_EEPROM>
            """;

        var configuration = FtdiTemplateDocument.FromXml(flatOnly, Info);

        Assert.Equal(FtdiChannelDriver.VirtualComPort, configuration.Channels[0].Driver);
    }

    [Fact]
    public void FromXml_PortDeclaringAFlatD2xxFlagEnabled_ReadsTheD2xxDriver()
    {
        const string flatOnly = """
            <FT_EEPROM>
              <USB_Device_Descriptor>
                <idVendor>0403</idVendor>
                <idProduct>6011</idProduct>
              </USB_Device_Descriptor>
              <Hardware_Specific>
                <Port_A>
                  <D2XX>true</D2XX>
                </Port_A>
              </Hardware_Specific>
            </FT_EEPROM>
            """;

        Assert.Equal(FtdiChannelDriver.D2xx,
            FtdiTemplateDocument.FromXml(flatOnly, Info).Channels[0].Driver);
    }

    [Fact]
    public void ToXml_ThenFromXml_PreservesEveryEditableField()
    {
        var original = FtdiTemplateDocument.FromXml(Ft4232HTemplate, Info) with
        {
            Manufacturer = "ACME",
            Product = "Dual UART",
            SerialNumber = "ACME0009",
            MaxPowerMilliamps = 250,
            SelfPowered = true,
            RemoteWakeup = true
        };

        var text = FtdiTemplateDocument.ToXml(original, Info);
        var reread = FtdiTemplateDocument.FromXml(text, Info);

        Assert.Equal(original.Manufacturer, reread.Manufacturer);
        Assert.Equal(original.Product, reread.Product);
        Assert.Equal(original.SerialNumber, reread.SerialNumber);
        Assert.Equal(original.MaxPowerMilliamps, reread.MaxPowerMilliamps);
        Assert.Equal(original.SelfPowered, reread.SelfPowered);
        Assert.Equal(original.RemoteWakeup, reread.RemoteWakeup);
        Assert.Equal(original.Channels.Count, reread.Channels.Count);
        Assert.Equal(original.PinGroups.Count, reread.PinGroups.Count);
    }

    [Fact]
    public void FromXml_MalformedText_ReportsAStableCode()
    {
        var exception = Assert.Throws<FtdiException>(
            () => FtdiTemplateDocument.FromXml("<FT_EEPROM>", Info));

        Assert.Equal("Ftdi.Template.Malformed", exception.Code);
    }

    [Fact]
    public void FromXml_ForeignRootElement_IsRejected()
    {
        var exception = Assert.Throws<FtdiException>(
            () => FtdiTemplateDocument.FromXml("<OTHER><x>1</x></OTHER>", Info));

        Assert.Equal("Ftdi.Template.Unrecognized", exception.Code);
    }

    [Fact]
    public void FromXml_DocumentDeclaringAnEntity_IsRefusedBeforeResolution()
    {
        const string hostile = """
            <?xml version="1.0"?>
            <!DOCTYPE FT_EEPROM [<!ENTITY xxe SYSTEM "file:///c:/windows/win.ini">]>
            <FT_EEPROM><Chip_Details><Type>&xxe;</Type></Chip_Details></FT_EEPROM>
            """;

        Assert.Throws<FtdiException>(() => FtdiTemplateDocument.FromXml(hostile, Info));
    }
}