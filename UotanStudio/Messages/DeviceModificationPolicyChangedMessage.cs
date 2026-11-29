namespace UotanStudio.Messages;

/// <summary>
/// Notifies view models that the device-modification policy changed.
/// <para>通知视图模型设备修改策略已变更。</para>
/// </summary>
internal sealed record DeviceModificationPolicyChangedMessage(bool Allowed);