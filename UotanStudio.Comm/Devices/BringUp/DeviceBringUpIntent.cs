namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// What the caller wants bring-up to achieve, so one entry point serves first contact and re-attachment.
/// <para>调用方希望拉起达成的目标，使同一个入口既服务首次接触也服务重新挂接。</para>
/// </summary>
public enum DeviceBringUpIntent
{
    /// <summary>
    /// Fresh contact: run the protocol's own handshake from whatever stage the endpoint answers in.
    /// <para>首次接触：从端点应答的当前阶段开始执行协议自身的握手。</para>
    /// </summary>
    Automatic,

    /// <summary>
    /// Re-attach to a loader stage a previous process left running, without sending the first-contact handshake.
    /// <para>重新挂接上一个进程遗留仍在运行的加载阶段，不发送首次接触握手。</para>
    /// </summary>
    AttachExistingStage,
}