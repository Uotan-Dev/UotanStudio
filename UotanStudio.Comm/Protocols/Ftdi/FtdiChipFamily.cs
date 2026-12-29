namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// FTDI EEPROM-backed USB bridge chip family, as reported by the device's D2XX device type or inferred
/// from its VID/PID pair. The family decides the byte layout of the configuration area, the pins exposed
/// by <c>FT_Prog</c>'s hardware page and the default serial-number prefix.
/// <para>FTDI 以 EEPROM 保存配置的 USB 桥接芯片系列，来自设备的 D2XX 设备类型或由 VID/PID 推断。
/// 系列决定配置区的字节布局、<c>FT_Prog</c> 硬件页暴露的引脚以及默认序列号前缀。</para>
/// </summary>
public enum FtdiChipFamily
{
    /// <summary>
    /// The chip could not be identified, so no layout may be assumed and editing must stay raw-byte only.
    /// <para>无法识别芯片，因此不得假定任何布局，编辑只能是原始字节。</para>
    /// </summary>
    Unknown,

    /// <summary>FT232AM, the original 8-bit configuration layout. <para>FT232AM，最早的 8 位配置布局。</para></summary>
    Ft232Am,

    /// <summary>FT232BM / FT245BM. <para>FT232BM / FT245BM 芯片。</para></summary>
    Ft232Bm,

    /// <summary>FT2232C / FT2232D, the first dual-channel layout. <para>FT2232C / FT2232D，首个双通道布局。</para></summary>
    Ft2232C,

    /// <summary>FT232R / FT245R with the internal EEPROM. <para>FT232R / FT245R，使用内置 EEPROM。</para></summary>
    Ft232R,

    /// <summary>FT2232H, dual channel with four IO pin groups. <para>FT2232H，双通道并带四组 IO 引脚。</para></summary>
    Ft2232H,

    /// <summary>FT4232H, four channel. <para>FT4232H，四通道。</para></summary>
    Ft4232H,

    /// <summary>FT232H, single channel high speed. <para>FT232H，单通道高速。</para></summary>
    Ft232H,

    /// <summary>FT260, a HID-class bridge whose configuration is not the 93Cxx EEPROM layout.
    /// <para>FT260，HID 类桥接芯片，其配置并非 93Cxx EEPROM 布局。</para></summary>
    Ft260
}