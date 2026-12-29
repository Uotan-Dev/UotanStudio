namespace UotanStudio.Firmware.Formats.UpdateApp;

internal enum UpdateAppFlavor
{
    /// <summary>The container exposes no named payload entry, so no flavour can be inferred.
    /// <para>容器不含任何命名载荷条目，无法推断风格。</para></summary>
    NotApplicable,

    /// <summary>Every named entry uses the canonical Huawei header with a non-zero CRC16 block size.
    /// <para>所有命名条目均使用带非零 CRC16 分块大小的华为标准头部。</para></summary>
    HuaweiVerified,

    /// <summary>Every named entry uses the legacy short-header form without a CRC16 table, as read by
    /// Unisoc/Spreadtrum-style <c>update.app</c> splitters.
    /// <para>所有命名条目均使用无 CRC16 表的旧式短头部，即 Unisoc/展锐风格 <c>update.app</c> 拆分器读取的形式。</para></summary>
    UnisocLegacy,

    /// <summary>Named entries mix the canonical and legacy header generations.
    /// <para>命名条目混合了标准头部与旧式短头部两代形式。</para></summary>
    Mixed
}