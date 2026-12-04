using UotanStudio.Comm.Protocols.Unisoc;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// One UNISOC download endpoint as the loader-stage handshake reported it.
/// <para>加载阶段握手上报的一个紫光展锐下载端点。</para>
/// </summary>
/// <param name="Stage">Loader stage the handshake identified. <para>握手识别出的加载阶段。</para></param>
/// <param name="Version">Raw version reply payload, when one was received.
/// <para>收到的版本应答原文；未收到时为 <see langword="null"/>。</para></param>
/// <param name="SecureBoot">Reports an unprotected Boot ROM reply (<c>SPRD3</c>) as <see langword="false"/>.
/// <para>未锁定 Boot ROM 的应答（<c>SPRD3</c>）为 <see langword="false"/>。</para></param>
public sealed record UnisocDeviceStatus(UnisocBootStage Stage, byte[]? Version, bool SecureBoot)
{
    /// <summary>Version text decoded from the reply, or the stage name when no reply arrived.
    /// <para>由应答解码的版本文字；没有应答时为阶段名。</para></summary>
    /// <value>Printable text. <para>可打印文本。</para></value>
    public string VersionText => Version is { } bytes && bytes.Length > 0
        ? System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\0')
        : Stage.ToString();
}

/// <summary>
/// One partition a UNISOC read-back pulls: its name, byte range and the destination file the bytes land in.
/// <para>紫光展锐回读拉取的一个分区：名称、字节范围与字节落盘的目标文件。</para>
/// </summary>
/// <param name="Name">Partition name the progress reports carry. <para>进度上报携带的分区名。</para></param>
/// <param name="Offset">Start offset inside the partition. <para>分区内的起始偏移。</para></param>
/// <param name="Length">Byte count to read. <para>要读取的字节数。</para></param>
/// <param name="DestinationPath">File the read bytes are moved into. <para>读取字节最终移动到的文件。</para></param>
public sealed record UnisocPartitionReadRequest(string Name, long Offset, long Length, string DestinationPath);