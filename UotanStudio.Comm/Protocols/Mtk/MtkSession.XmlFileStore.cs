namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    /// <summary>Gets or sets the byte limit used for device-requested host file transfers.
    /// <para>获取或设置每次设备发起的主机文件传输的字节上限。</para></summary>
    /// <value>A positive explicit limit, defaulting to 64 MiB.
    /// <para>显式的正数上限，默认为 64 MiB。</para></value>
    public long MaximumHostFileTransferBytes
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 64 * 1024 * 1024;

    /// <summary>
    /// Rejects a device-initiated file request: the current XML DA contract does not expose
    /// host-backed download, upload or file-size operations, so the request faults the session.
    /// <para>拒绝设备发起的文件请求：当前 XML DA 契约不提供主机侧下载、上传或文件大小操作，
    /// 因此该请求使会话进入故障状态。</para>
    /// </summary>
    /// <param name="request">The untrusted device-authored command.
    /// <para>不可信的设备侧命令。</para></param>
    /// <exception cref="MtkProtocolException">The command is a device-initiated file request.
    /// <para>该命令是设备发起的文件请求。</para></exception>
    private static void RejectDeviceInitiatedXmlFileRequest(MtkXmlMessage request)
    {
        if (request.Command is "CMD:DOWNLOAD-FILE" or "CMD:UPLOAD-FILE" or "CMD:FILE-SYS-OPERATION")
        {
            throw new MtkProtocolException($"The XML DA requested {request.Command} without host file support.");
        }
    }
}