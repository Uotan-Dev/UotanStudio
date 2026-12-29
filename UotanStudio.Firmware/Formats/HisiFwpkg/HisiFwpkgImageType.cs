namespace UotanStudio.Firmware.Formats.HisiFwpkg;

/// <summary>
/// Image kinds recorded by a HiSilicon FWPKG entry; the type word stores the numeric <c>IMAGE_TYPE</c> value.
/// <para>海思 FWPKG 条目记录的镜像种类；类型字存储 <c>IMAGE_TYPE</c> 数值。</para>
/// </summary>
/// <remarks>
/// A value outside the named set is reported as <see cref="Unknown"/> while the original word stays available in
/// <see cref="HisiFwpkgImage.TypeCode"/>.
/// <para>未命名的值报告为 <see cref="Unknown"/>，原始字仍保存在 <see cref="HisiFwpkgImage.TypeCode"/> 中。</para>
/// </remarks>
public enum HisiFwpkgImageType
{
    /// <summary>The stored type word matches none of the defined image types.
    /// <para>存储的类型字不匹配任何已定义的镜像类型。</para></summary>
    Unknown = -1,

    /// <summary>Loader image (<c>IMAGE_TYPE_LOADER</c>). <para>Loader 镜像（<c>IMAGE_TYPE_LOADER</c>）。</para></summary>
    Loader = 0,

    /// <summary>Ordinary flashable image (<c>IMAGE_TYPE_NORMAL</c>). <para>普通可烧写镜像（<c>IMAGE_TYPE_NORMAL</c>）。</para></summary>
    Normal = 1,

    /// <summary>Key-value non-volatile data (<c>IMAGE_TYPE_KV_NV</c>). <para>键值非易失数据（<c>IMAGE_TYPE_KV_NV</c>）。</para></summary>
    KvNv = 2,

    /// <summary>eFuse image (<c>IMAGE_TYPE_EFUSE</c>). <para>eFuse 镜像（<c>IMAGE_TYPE_EFUSE</c>）。</para></summary>
    Efuse = 3,

    /// <summary>One-time-programmable image (<c>IMAGE_TYPE_OTP</c>). <para>一次性可编程镜像（<c>IMAGE_TYPE_OTP</c>）。</para></summary>
    Otp = 4,

    /// <summary>Flash boot image (<c>IMAGE_TYPE_FLASHBOOT</c>). <para>Flash 启动镜像（<c>IMAGE_TYPE_FLASHBOOT</c>）。</para></summary>
    FlashBoot = 5,

    /// <summary>Factory image (<c>IMAGE_TYPE_FACTORY</c>). <para>工厂镜像（<c>IMAGE_TYPE_FACTORY</c>）。</para></summary>
    Factory = 6,

    /// <summary>Version image (<c>IMAGE_TYPE_VERSION</c>). <para>版本镜像（<c>IMAGE_TYPE_VERSION</c>）。</para></summary>
    Version = 7,

    /// <summary>Security area A (<c>IMAGE_TYPE_SECURITY_A</c>). <para>安全区 A（<c>IMAGE_TYPE_SECURITY_A</c>）。</para></summary>
    SecurityA = 8,

    /// <summary>Security area B (<c>IMAGE_TYPE_SECURITY_B</c>). <para>安全区 B（<c>IMAGE_TYPE_SECURITY_B</c>）。</para></summary>
    SecurityB = 9,

    /// <summary>Security area C (<c>IMAGE_TYPE_SECURITY_C</c>). <para>安全区 C（<c>IMAGE_TYPE_SECURITY_C</c>）。</para></summary>
    SecurityC = 10,

    /// <summary>Protocol area A (<c>IMAGE_TYPE_PROTOCOL_A</c>). <para>协议区 A（<c>IMAGE_TYPE_PROTOCOL_A</c>）。</para></summary>
    ProtocolA = 11,

    /// <summary>Application area A (<c>IMAGE_TYPE_APPS_A</c>). <para>应用区 A（<c>IMAGE_TYPE_APPS_A</c>）。</para></summary>
    AppsA = 12,

    /// <summary>Radio configuration (<c>IMAGE_TYPE_RADIOCONFIG</c>). <para>射频配置（<c>IMAGE_TYPE_RADIOCONFIG</c>）。</para></summary>
    RadioConfig = 13,

    /// <summary>ROM image (<c>IMAGE_TYPE_ROM</c>). <para>ROM 镜像（<c>IMAGE_TYPE_ROM</c>）。</para></summary>
    Rom = 14,

    /// <summary>eMMC image (<c>IMAGE_TYPE_EMMC</c>). <para>eMMC 镜像（<c>IMAGE_TYPE_EMMC</c>）。</para></summary>
    Emmc = 15,

    /// <summary>Database binary (<c>IMAGE_TYPE_DATABASE</c>). <para>数据库二进制（<c>IMAGE_TYPE_DATABASE</c>）。</para></summary>
    Database = 16,

    /// <summary>Flash boot image for the 3892 series (<c>IMAGE_TYPE_FLASHBOOT_3892</c>).
    /// <para>3892 系列的 Flash 启动镜像（<c>IMAGE_TYPE_FLASHBOOT_3892</c>）。</para></summary>
    FlashBoot3892 = 17,

    /// <summary>Application binary for the 3321 series (<c>IMAGE_TYPE_APP_3321</c>).
    /// <para>3321 系列的应用二进制（<c>IMAGE_TYPE_APP_3321</c>）。</para></summary>
    App3321 = 18,

    /// <summary>Signed application binary for the 3321 series (<c>IMAGE_TYPE_APP_SIGN_3321</c>).
    /// <para>3321 系列的签名应用二进制（<c>IMAGE_TYPE_APP_SIGN_3321</c>）。</para></summary>
    AppSign3321 = 19,

    /// <summary>Bluetooth binary for the 3321 series (<c>IMAGE_TYPE_BT_3321</c>).
    /// <para>3321 系列的蓝牙二进制（<c>IMAGE_TYPE_BT_3321</c>）。</para></summary>
    Bt3321 = 20,

    /// <summary>Signed Bluetooth binary for the 3321 series (<c>IMAGE_TYPE_BT_SIGN_3321</c>).
    /// <para>3321 系列的签名蓝牙二进制（<c>IMAGE_TYPE_BT_SIGN_3321</c>）。</para></summary>
    BtSign3321 = 21,

    /// <summary>DSP binary for the 3321 series (<c>IMAGE_TYPE_DSP_3321</c>).
    /// <para>3321 系列的 DSP 二进制（<c>IMAGE_TYPE_DSP_3321</c>）。</para></summary>
    Dsp3321 = 22,

    /// <summary>Signed DSP binary for the 3321 series (<c>IMAGE_TYPE_DSP_SIGN_3321</c>).
    /// <para>3321 系列的签名 DSP 二进制（<c>IMAGE_TYPE_DSP_SIGN_3321</c>）。</para></summary>
    DspSign3321 = 23,

    /// <summary>SSB digest for the 3321 series (<c>IMAGE_TYPE_SSB_SHA_3321</c>).
    /// <para>3321 系列的 SSB 摘要（<c>IMAGE_TYPE_SSB_SHA_3321</c>）。</para></summary>
    SsbSha3321 = 24,

    /// <summary>Signed SSB for the 3321 series (<c>IMAGE_TYPE_SSB_SIGN_3321</c>).
    /// <para>3321 系列的签名 SSB（<c>IMAGE_TYPE_SSB_SIGN_3321</c>）。</para></summary>
    SsbSign3321 = 25,

    /// <summary>DSP1 binary for the 3321 series (<c>IMAGE_TYPE_DSP1_3321</c>).
    /// <para>3321 系列的 DSP1 二进制（<c>IMAGE_TYPE_DSP1_3321</c>）。</para></summary>
    Dsp1_3321 = 26,

    /// <summary>Signed DSP1 binary for the 3321 series (<c>IMAGE_TYPE_DSP1_SIGN_3321</c>).
    /// <para>3321 系列的签名 DSP1 二进制（<c>IMAGE_TYPE_DSP1_SIGN_3321</c>）。</para></summary>
    Dsp1Sign_3321 = 27,

    /// <summary>Small SSB image (<c>IMAGE_TYPE_SMALL_SSB</c>).
    /// <para>小型 SSB 镜像（<c>IMAGE_TYPE_SMALL_SSB</c>）。</para></summary>
    SmallSsb = 28,

    /// <summary>Small SSB digest (<c>IMAGE_TYPE_SMALL_SSB_SHA</c>).
    /// <para>小型 SSB 摘要（<c>IMAGE_TYPE_SMALL_SSB_SHA</c>）。</para></summary>
    SmallSsbSha = 29,

    /// <summary>SSB keystore addition (<c>IMAGE_TYPE_SSB_ADD_KEYSTORE</c>).
    /// <para>SSB 附加密钥库（<c>IMAGE_TYPE_SSB_ADD_KEYSTORE</c>）。</para></summary>
    SsbAddKeystore = 30,

    /// <summary>SSB certificate addition (<c>IMAGE_TYPE_SSB_ADD_CERTIFICATE</c>).
    /// <para>SSB 附加证书（<c>IMAGE_TYPE_SSB_ADD_CERTIFICATE</c>）。</para></summary>
    SsbAddCertificate = 31,

    /// <summary>DFU image for the BS25 platform (<c>IMAGE_TYPE_DFU_BS25</c>).
    /// <para>BS25 平台的 DFU 镜像（<c>IMAGE_TYPE_DFU_BS25</c>）。</para></summary>
    DfuBs25 = 32,

    /// <summary>SPI initialization image for the 2131 series (<c>IMAGE_TYPE_INIT_SPI_2131</c>).
    /// <para>2131 系列的 SPI 初始化镜像（<c>IMAGE_TYPE_INIT_SPI_2131</c>）。</para></summary>
    InitSpi2131 = 33,

    /// <summary>DDR training image (<c>IMAGE_TYPE_DDR</c>). <para>DDR 训练镜像（<c>IMAGE_TYPE_DDR</c>）。</para></summary>
    Ddr = 40,

    /// <summary>Original U-Boot image (<c>IMAGE_TYPE_UBOOT_ORIGIN</c>).
    /// <para>原始 U-Boot 镜像（<c>IMAGE_TYPE_UBOOT_ORIGIN</c>）。</para></summary>
    UbootOrigin = 41,

    /// <summary>ESBC over UART (<c>IMAGE_TYPE_ESBC_UART</c>). <para>经 UART 的 ESBC（<c>IMAGE_TYPE_ESBC_UART</c>）。</para></summary>
    EsbcUart = 42,

    /// <summary>ESBC over fastboot (<c>IMAGE_TYPE_ESBC_FASTBOOT</c>).
    /// <para>经 fastboot 的 ESBC（<c>IMAGE_TYPE_ESBC_FASTBOOT</c>）。</para></summary>
    EsbcFastboot = 43,

    /// <summary>Fastboot image covering every partition (<c>IMAGE_TYPE_ALL_FASTBOOT</c>).
    /// <para>覆盖全部分区的 fastboot 镜像（<c>IMAGE_TYPE_ALL_FASTBOOT</c>）。</para></summary>
    AllFastboot = 44,

    /// <summary>ESBC image (<c>IMAGE_TYPE_ESBC</c>). <para>ESBC 镜像（<c>IMAGE_TYPE_ESBC</c>）。</para></summary>
    Esbc = 45,

    /// <summary>U-Boot image (<c>IMAGE_TYPE_UBOOT</c>). <para>U-Boot 镜像（<c>IMAGE_TYPE_UBOOT</c>）。</para></summary>
    Uboot = 46,

    /// <summary>Kernel image (<c>IMAGE_TYPE_KERNEL</c>). <para>内核镜像（<c>IMAGE_TYPE_KERNEL</c>）。</para></summary>
    Kernel = 47,

    /// <summary>Read-write root filesystem (<c>IMAGE_TYPE_ROOTFS_RW</c>).
    /// <para>可读写根文件系统（<c>IMAGE_TYPE_ROOTFS_RW</c>）。</para></summary>
    RootfsRw = 48,

    /// <summary>Read-only root filesystem (<c>IMAGE_TYPE_ROOTFS_RO</c>).
    /// <para>只读根文件系统（<c>IMAGE_TYPE_ROOTFS_RO</c>）。</para></summary>
    RootfsRo = 49,

    /// <summary>JFFS2 framework image (<c>IMAGE_TYPE_FWK_JFFS2</c>).
    /// <para>JFFS2 框架镜像（<c>IMAGE_TYPE_FWK_JFFS2</c>）。</para></summary>
    FwkJffs2 = 50,

    /// <summary>SquashFS framework image (<c>IMAGE_TYPE_FWK_SQUASHFS</c>).
    /// <para>SquashFS 框架镜像（<c>IMAGE_TYPE_FWK_SQUASHFS</c>）。</para></summary>
    FwkSquashfs = 51,

    /// <summary>Flash binary for the 3321 series (<c>IMAGE_TYPE_FLASH_BIN_3321</c>).
    /// <para>3321 系列的 Flash 二进制（<c>IMAGE_TYPE_FLASH_BIN_3321</c>）。</para></summary>
    FlashBin3321 = 100,

    /// <summary>eMMC binary for the 3321 series (<c>IMAGE_TYPE_EMMC_BIN_3321</c>).
    /// <para>3321 系列的 eMMC 二进制（<c>IMAGE_TYPE_EMMC_BIN_3321</c>）。</para></summary>
    EmmcBin3321 = 101,

    /// <summary>Digest binary for the 3321 series (<c>IMAGE_TYPE_SHA_3321</c>).
    /// <para>3321 系列的摘要二进制（<c>IMAGE_TYPE_SHA_3321</c>）。</para></summary>
    Sha3321 = 102,

    /// <summary>OTP binary for the 3321 series (<c>IMAGE_TYPE_OTP_BIN_3321</c>).
    /// <para>3321 系列的 OTP 二进制（<c>IMAGE_TYPE_OTP_BIN_3321</c>）。</para></summary>
    OtpBin3321 = 103,

    /// <summary>Compressed binary (<c>IMAGE_TYPE_COMPRESS_BIN</c>).
    /// <para>压缩二进制（<c>IMAGE_TYPE_COMPRESS_BIN</c>）。</para></summary>
    CompressedBin = 104,
}