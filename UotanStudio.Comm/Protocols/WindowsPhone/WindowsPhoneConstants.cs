namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Wire and read-budget constants of the Nokia Care Suite JSON-RPC protocol spoken on the Lumia normal-mode
/// NewCombi bulk interface. The known VID/PID pairs live in <c>WindowsPhoneNormalModeTable</c> under
/// <c>Knowledge/Ports</c>.
/// <para>Lumia 正常模式 NewCombi 批量接口所讲 Nokia Care Suite JSON-RPC 协议的线路与读取预算常量。已知 VID/PID
/// 组合位于 <c>Knowledge/Ports</c> 下的 <c>WindowsPhoneNormalModeTable</c>。</para>
/// </summary>
internal static class WindowsPhoneConstants
{
    /// <summary>Canonical protocol token. <para>规范协议标记。</para></summary>
    internal const string ProtocolToken = "windowsphone";

    /// <summary>JSON-RPC version and the property name that carries it.
    /// <para>JSON-RPC 版本及其属性名。</para></summary>
    internal const string JsonRpcVersion = "2.0";

    /// <summary>Property name added to every request's parameter object.
    /// <para>每个请求参数对象都必须携带的属性名。</para></summary>
    internal const string MessageVersionProperty = "MessageVersion";

    /// <summary>Parameter object version every request declares.
    /// <para>每个请求声明的参数对象版本。</para></summary>
    internal const int MessageVersion = 0;

    /// <summary>Parameter name that selects the SIM subscription of <c>ReadSerialNumber</c>.
    /// <para><c>ReadSerialNumber</c> 选择 SIM 订阅的参数名。</para></summary>
    internal const string SubscriptionIdProperty = "SubscriptionId";

    /// <summary>Largest single bulk IN read, matching the 0x10000-byte backend buffer.
    /// <para>单次批量 IN 读取上限，与后端 0x10000 字节缓冲区一致。</para></summary>
    internal const int ReadBufferBytes = 0x10000;

    /// <summary>Upper bound on one response assembled from successive bulk IN reads.
    /// <para>由连续批量 IN 读取拼装的单个响应字节上限。</para></summary>
    internal const int MaximumResponseBytes = 0x100000;

    /// <summary>Upper bound on successive bulk IN reads for one response.
    /// <para>单个响应允许的连续批量 IN 读取次数上限。</para></summary>
    internal const int MaximumResponseReads = MaximumResponseBytes / ReadBufferBytes;

    /// <summary>Per-transfer timeout in milliseconds for writes and reads.
    /// <para>每次写入与读取的传输超时（毫秒）。</para></summary>
    internal const int TransferTimeoutMs = 5000;

    /// <summary>Largest byte array accepted from one response property.
    /// <para>单个响应属性可接受的字节数组长度上限。</para></summary>
    internal const int MaximumByteArrayLength = 65536;

    /// <summary>Length of a MAC address reported for Bluetooth and WLAN.
    /// <para>蓝牙与 WLAN 上报的 MAC 地址长度。</para></summary>
    internal const int MacAddressLength = 6;

    /// <summary>Length of a Nokia public id when the device reports one.
    /// <para>设备上报的 Nokia 公共 ID 长度。</para></summary>
    internal const int PublicIdLength = 20;

    /// <summary>Maximum number of error-message characters copied into a diagnostic.
    /// <para>诊断中复制的错误消息字符上限。</para></summary>
    internal const int MaximumErrorTextLength = 200;
}