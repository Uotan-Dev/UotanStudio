namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// DFU class requests carried by <c>bRequest</c>.
/// <para>由 <c>bRequest</c> 承载的 DFU 类请求。</para>
/// </summary>
public enum DfuRequest : byte
{
    /// <summary>Detach the device from DFU mode (<c>DFU_DETACH</c>, request 0).
    /// <para>使设备离开 DFU 模式（<c>DFU_DETACH</c>，请求 0）。</para></summary>
    Detach = 0,

    /// <summary>Download data or initiate the end of a download (<c>DFU_DNLOAD</c>, request 1).
    /// <para>下载数据或指示下载结束（<c>DFU_DNLOAD</c>，请求 1）。</para></summary>
    Download = 1,

    /// <summary>Upload data from the device (<c>DFU_UPLOAD</c>, request 2).
    /// <para>从设备上传数据（<c>DFU_UPLOAD</c>，请求 2）。</para></summary>
    Upload = 2,

    /// <summary>Read the six-byte device status and state (<c>DFU_GETSTATUS</c>, request 3).
    /// <para>读取六字节设备状态与状态机（<c>DFU_GETSTATUS</c>，请求 3）。</para></summary>
    GetStatus = 3,

    /// <summary>Clear a <c>dfuERROR</c> state (<c>DFU_CLRSTATUS</c>, request 4).
    /// <para>清除 <c>dfuERROR</c> 状态（<c>DFU_CLRSTATUS</c>，请求 4）。</para></summary>
    ClearStatus = 4,

    /// <summary>Read the one-byte DFU state machine value (<c>DFU_GETSTATE</c>, request 5).
    /// <para>读取一字节 DFU 状态机值（<c>DFU_GETSTATE</c>，请求 5）。</para></summary>
    GetState = 5,

    /// <summary>Abort the current transfer and return to <c>dfuIDLE</c> (<c>DFU_ABORT</c>, request 6).
    /// <para>中止当前传输并返回 <c>dfuIDLE</c>（<c>DFU_ABORT</c>，请求 6）。</para></summary>
    Abort = 6
}

/// <summary>
/// DFU state machine values carried by <c>bState</c>.
/// <para>由 <c>bState</c> 承载的 DFU 状态机取值。</para>
/// </summary>
public enum DfuState : byte
{
    /// <summary>Runtime mode idle state (<c>appIDLE</c>).
    /// <para>运行时模式的空闲状态（<c>appIDLE</c>）。</para></summary>
    AppIdle = 0,

    /// <summary>Runtime mode detach request in progress (<c>appDETACH</c>).
    /// <para>运行时模式分离请求进行中（<c>appDETACH</c>）。</para></summary>
    AppDetach = 1,

    /// <summary>DFU mode idle state (<c>dfuIDLE</c>).
    /// <para>DFU 模式空闲状态（<c>dfuIDLE</c>）。</para></summary>
    Idle = 2,

    /// <summary>Download synchronization state (<c>dfuDNLOAD-SYNC</c>).
    /// <para>下载同步状态（<c>dfuDNLOAD-SYNC</c>）。</para></summary>
    DownloadSync = 3,

    /// <summary>Download busy state while the device processes a block (<c>dfuDNBUSY</c>).
    /// <para>设备处理数据块时的下载忙状态（<c>dfuDNBUSY</c>）。</para></summary>
    DownloadBusy = 4,

    /// <summary>Download idle state ready for the next block (<c>dfuDNLOAD-IDLE</c>).
    /// <para>可接收下一数据块的下载空闲状态（<c>dfuDNLOAD-IDLE</c>）。</para></summary>
    DownloadIdle = 5,

    /// <summary>Manifestation synchronization state (<c>dfuMANIFEST-SYNC</c>).
    /// <para>固件生效同步状态（<c>dfuMANIFEST-SYNC</c>）。</para></summary>
    ManifestSync = 6,

    /// <summary>Manifestation in progress (<c>dfuMANIFEST</c>).
    /// <para>固件生效进行中（<c>dfuMANIFEST</c>）。</para></summary>
    Manifest = 7,

    /// <summary>Manifestation finished and waiting for a USB reset (<c>dfuMANIFEST-WAIT-RESET</c>).
    /// <para>固件生效完成并等待 USB 复位（<c>dfuMANIFEST-WAIT-RESET</c>）。</para></summary>
    ManifestWaitReset = 8,

    /// <summary>Upload idle state (<c>dfuUPLOAD-IDLE</c>).
    /// <para>上传空闲状态（<c>dfuUPLOAD-IDLE</c>）。</para></summary>
    UploadIdle = 9,

    /// <summary>DFU error state awaiting <c>DFU_CLRSTATUS</c> (<c>dfuERROR</c>).
    /// <para>等待 <c>DFU_CLRSTATUS</c> 的 DFU 错误状态（<c>dfuERROR</c>）。</para></summary>
    Error = 10
}

/// <summary>
/// DFU status codes carried by <c>bStatus</c>.
/// <para>由 <c>bStatus</c> 承载的 DFU 状态码。</para>
/// </summary>
public enum DfuStatus : byte
{
    /// <summary>No error condition exists (<c>OK</c>, code 0).
    /// <para>无错误条件（<c>OK</c>，代码 0）。</para></summary>
    Ok = 0,

    /// <summary>The firmware is not targeted for this device (<c>errTARGET</c>, code 1).
    /// <para>固件并非面向本设备（<c>errTARGET</c>，代码 1）。</para></summary>
    ErrTarget = 1,

    /// <summary>The firmware is for this device but fails a vendor-specific test (<c>errFILE</c>, code 2).
    /// <para>固件属于本设备但未通过厂商特定测试（<c>errFILE</c>，代码 2）。</para></summary>
    ErrFile = 2,

    /// <summary>The device is unable to write memory (<c>errWRITE</c>, code 3).
    /// <para>设备无法写入内存（<c>errWRITE</c>，代码 3）。</para></summary>
    ErrWrite = 3,

    /// <summary>Memory erase failed (<c>errERASE</c>, code 4).
    /// <para>内存擦除失败（<c>errERASE</c>，代码 4）。</para></summary>
    ErrErase = 4,

    /// <summary>Memory erase check failed (<c>errCHECK_ERASED</c>, code 5).
    /// <para>内存擦除检查失败（<c>errCHECK_ERASED</c>，代码 5）。</para></summary>
    ErrCheckErased = 5,

    /// <summary>Memory programming failed (<c>errPROG</c>, code 6).
    /// <para>内存编程失败（<c>errPROG</c>，代码 6）。</para></summary>
    ErrProg = 6,

    /// <summary>Verification of programmed memory failed (<c>errVERIFY</c>, code 7).
    /// <para>已编程内存校验失败（<c>errVERIFY</c>，代码 7）。</para></summary>
    ErrVerify = 7,

    /// <summary>The received address is out of range (<c>errADDRESS</c>, code 8).
    /// <para>收到的地址超出范围（<c>errADDRESS</c>，代码 8）。</para></summary>
    ErrAddress = 8,

    /// <summary>Zero-length DNLOAD was received before the device had all data (<c>errNOTDONE</c>, code 9).
    /// <para>设备尚未收齐数据时收到零长 DNLOAD（<c>errNOTDONE</c>，代码 9）。</para></summary>
    ErrNotDone = 9,

    /// <summary>The device firmware is corrupt and cannot return to runtime mode (<c>errFIRMWARE</c>, code 10).
    /// <para>设备固件损坏且无法返回运行时模式（<c>errFIRMWARE</c>，代码 10）。</para></summary>
    ErrFirmware = 10,

    /// <summary>Vendor-specific error described by <c>iString</c> (<c>errVENDOR</c>, code 11).
    /// <para>由 <c>iString</c> 描述的厂商特定错误（<c>errVENDOR</c>，代码 11）。</para></summary>
    ErrVendor = 11,

    /// <summary>Unexpected USB reset signalling was detected (<c>errUSBR</c>, code 12).
    /// <para>检测到意外的 USB 复位信号（<c>errUSBR</c>，代码 12）。</para></summary>
    ErrUsbr = 12,

    /// <summary>Unexpected power-on reset was detected (<c>errPOR</c>, code 13).
    /// <para>检测到意外的上电复位（<c>errPOR</c>，代码 13）。</para></summary>
    ErrPor = 13,

    /// <summary>An unknown error occurred (<c>errUNKNOWN</c>, code 14).
    /// <para>发生未知错误（<c>errUNKNOWN</c>，代码 14）。</para></summary>
    ErrUnknown = 14,

    /// <summary>The device stalled an unexpected request (<c>errSTALLEDPKT</c>, code 15).
    /// <para>设备对意外请求返回 STALL（<c>errSTALLEDPKT</c>，代码 15）。</para></summary>
    ErrStalledPacket = 15
}

/// <summary>
/// English diagnostics for DFU status codes and state values, matching the USB DFU 1.1 specification.
/// <para>与 USB DFU 1.1 规范一致的 DFU 状态码与状态值英文诊断。</para>
/// </summary>
public static class DfuDescriptions
{
    /// <summary>Describes one DFU status code.
    /// <para>描述一个 DFU 状态码。</para></summary>
    /// <param name="status">The status code to describe. <para>要描述的状态码。</para></param>
    /// <returns>A short English diagnostic; unknown values are reported as unrecognized.
    /// <para>简短的英文诊断；未知取值报告为无法识别。</para></returns>
    public static string Describe(DfuStatus status) => status switch
    {
        DfuStatus.Ok => "No error condition is present.",
        DfuStatus.ErrTarget => "Firmware is not targeted for use by this device.",
        DfuStatus.ErrFile => "Firmware is for this device but fails some vendor-specific test.",
        DfuStatus.ErrWrite => "Device is unable to write memory.",
        DfuStatus.ErrErase => "Memory erase function failed.",
        DfuStatus.ErrCheckErased => "Memory erase check failed.",
        DfuStatus.ErrProg => "Program memory function failed.",
        DfuStatus.ErrVerify => "Programmed memory failed verification.",
        DfuStatus.ErrAddress => "Cannot program memory due to received address that is out of range.",
        DfuStatus.ErrNotDone => "Received DFU_DNLOAD with wLength = 0, but the device does not think that it has all data yet.",
        DfuStatus.ErrFirmware => "Device firmware is corrupt and cannot return to run-time operations.",
        DfuStatus.ErrVendor => "iString indicates a vendor-specific error.",
        DfuStatus.ErrUsbr => "Device detected unexpected USB reset signalling.",
        DfuStatus.ErrPor => "Device detected unexpected power-on reset.",
        DfuStatus.ErrUnknown => "An unknown error occurred.",
        DfuStatus.ErrStalledPacket => "Device stalled an unexpected request.",
        _ => $"Unrecognized DFU status code 0x{(byte)status:X2}."
    };

    /// <summary>Describes one DFU state value.
    /// <para>描述一个 DFU 状态值。</para></summary>
    /// <param name="state">The state value to describe. <para>要描述的状态值。</para></param>
    /// <returns>The short state name; unknown values are reported as unrecognized.
    /// <para>简短状态名；未知取值报告为无法识别。</para></returns>
    public static string Describe(DfuState state) => state switch
    {
        DfuState.AppIdle => "appIDLE",
        DfuState.AppDetach => "appDETACH",
        DfuState.Idle => "dfuIDLE",
        DfuState.DownloadSync => "dfuDNLOAD-SYNC",
        DfuState.DownloadBusy => "dfuDNBUSY",
        DfuState.DownloadIdle => "dfuDNLOAD-IDLE",
        DfuState.ManifestSync => "dfuMANIFEST-SYNC",
        DfuState.Manifest => "dfuMANIFEST",
        DfuState.ManifestWaitReset => "dfuMANIFEST-WAIT-RESET",
        DfuState.UploadIdle => "dfuUPLOAD-IDLE",
        DfuState.Error => "dfuERROR",
        _ => $"unknown(0x{(byte)state:X2})"
    };
}