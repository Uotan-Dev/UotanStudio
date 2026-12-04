namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// A long-lived byte channel a caller holds while it lasts; everything else is a command.
/// <para>调用方在其存续期间持有的长期字节通道；其余一切都是指令。</para>
/// </summary>
public enum DeviceStreamKind
{
    /// <summary>Interactive or one-shot shell channel. <para>交互式或一次性 shell 通道。</para></summary>
    Shell,

    /// <summary>Continuous log stream. <para>持续日志流。</para></summary>
    Logcat,

    /// <summary>File transfer channel. <para>文件传输通道。</para></summary>
    FileTransfer,

    /// <summary>Byte channel handed to the mirroring layer. <para>交给投屏层的字节通道。</para></summary>
    ScrcpyHandoff,
}